import assert from 'node:assert/strict';
import { deflateSync, inflateSync } from 'node:zlib';
import test from 'node:test';
import { encodePdfInk, encodePdfInkCooperatively, InkPoint, InkStroke, StrokeAttributes } from '@inkcanvas/core';
import { restorePdfInk } from '../harmony/entry/src/main/ets/pages/PdfEditableInk.ts';
import { OfficePdfWriter } from '../harmony/entry/src/main/ets/pages/OfficePdf.ts';
import { readCompressedBoardStamp, writeCompressedBoardStamp } from '../harmony/entry/src/main/ets/pages/BoardPdfStampPayload.ts';
import { loadAdapter } from './node/arkts-adapter.mjs';

test('Harmony PDF worker packets preserve the compressed bytes and reject invalid lengths before making views', () => {
  const result = { data: Uint8Array.of(1, 2), layers: Uint8Array.of(3), contours: new Uint8Array(),
    appearance: Uint8Array.of(4, 5), alphas: [64, 255] };
  const buffer = writeCompressedBoardStamp(result);
  const decoded = readCompressedBoardStamp(buffer);
  assert.deepEqual(decoded, result);
  assert.equal(decoded.appearance.buffer, buffer);
  assert.equal(readCompressedBoardStamp(buffer.slice(0, -1)), undefined);
  const wrongSize = buffer.slice();
  new DataView(wrongSize).setUint32(12, 32 * 1024 * 1024 + 1, true);
  assert.equal(readCompressedBoardStamp(wrongSize), undefined);
  assert.throws(() => writeCompressedBoardStamp({ ...result, layers: new Uint8Array(4097) }), /length/i);
});

const core = new URL('./node/core-shim.ts', import.meta.url).href;
const arkts = new URL('./node/arkts-shim.mjs', import.meta.url).href;
const worker = new URL('../harmony/entry/src/main/ets/pages/BoardPdfStampTask.ets', import.meta.url);

test('Harmony cooperative PDF snapshots yield and keep the exact ink encoding', async () => {
  const stroke = new InkStroke(new StrokeAttributes());
  stroke.restorePoints(Array.from({ length: 3000 }, (_, index) => new InkPoint(index * .25, 4, .5, 2, index)));
  stroke.complete();
  let active = true;
  const cancelled = encodePdfInkCooperatively([stroke], () => active);
  active = false;
  assert.equal(await cancelled, null);

  let ticked = false;
  const timer = setTimeout(() => { ticked = true; }, 0);
  const packet = await encodePdfInkCooperatively([stroke], () => true);
  clearTimeout(timer);
  assert.ok(ticked);
  assert.deepEqual(packet, encodePdfInk([stroke]));
});

test('Harmony PDF tasks transfer owned buffers, keep pen data and cancel or discard late replies', async () => {
  const prior = globalThis.HarmonyPdfTaskFixture;
  const state = { transfers: [], cancellations: 0, late: false, deflateSync };
  globalThis.HarmonyPdfTaskFixture = state;
  try {
    const { prepareBoardPdfInk } = await loadAdapter(worker, {
      '@inkcanvas/core': `export * from '${core}'; export const t = key => key;`,
      '@kit.ArkTS': `export { util } from '${arkts}';
        const s = globalThis.HarmonyPdfTaskFixture;
        class Task {
          static isCanceled() { return s.current?.cancelled === true; }
          constructor(fn, ...args) { this.fn = fn; this.args = args; }
          setTransferList(parts) { this.parts = parts; }
        }
        export const taskpool = { Task, Priority: { MEDIUM: 0 },
          cancel(task) { s.cancellations++; if (!s.ignoreCancel) task.cancelled = true; },
          async execute(task) {
            s.transfers.push(task.parts.length);
            const args = structuredClone(task.args, { transfer: task.parts });
            if (s.late) await new Promise(resolve => setTimeout(resolve, 65));
            s.current = task;
            try { return await task.fn(...args); } finally { s.current = null; }
          }
        };`,
      '@kit.BasicServicesKit': `const s = globalThis.HarmonyPdfTaskFixture;
        export const zlib = { ReturnStatus: { OK: 0 }, createZip: async () => ({ compressBound: n => n * 2 + 64,
          compress: (out, input) => { const result = s.deflateSync(Buffer.from(input));
            new Uint8Array(out).set(result); return { status: 0, destLen: result.length }; } }) };`
    });
    const stroke = new InkStroke(new StrokeAttributes());
    stroke.restorePoints([new InkPoint(-28, 14, .25, 3, 0, 2, 1, true), new InkPoint(0, 15, .75, 9, 22, 4, 3, true)]);
    stroke.LayerOrder = 11;
    stroke.complete();
    const snapshot = () => ({ data: encodePdfInk([stroke]), layers: Uint8Array.of(4), contours: new Uint8Array() });
    const bounds = [-40, 0, 80, 80];
    const paper = { width: 90, height: 60 };
    const owned = snapshot();
    const result = await prepareBoardPdfInk(owned, bounds, paper, true, () => true);
    assert.equal(owned.data.byteLength, 0);
    assert.deepEqual(state.transfers, [3]);
    assert.ok(inflateSync(result.appearance).includes(Buffer.from('0 0 -0.75')));
    const [read] = restorePdfInk(inflateSync(result.data), result.layers, new Uint8Array());
    assert.equal(read.LayerOrder, 11);
    assert.equal(read.InkLayerIndex, 4);
    assert.deepEqual(read.Points.map(p => [p.X, p.Y, p.Width, p.Pressure, p.TimeMs, p.TiltX, p.HasPressure]),
      [[12, 14, 3, .25, 0, 2, true], [40, 15, 9, .75, 22, 4, true]]);
    const parts = [];
    const writer = new OfficePdfWriter(1, bytes => parts.push(Buffer.from(bytes)), async () => {
      assert.fail('a compressed worker stamp should not be compressed twice');
    });
    await writer.addBoardPage({ data: Uint8Array.of(255, 216, 255, 217), width: 1, height: 1 }, paper, result, true);
    writer.finish();
    const pdf = Buffer.concat(parts).toString('latin1');
    assert.match(pdf, /\/InkCanvasData \d+ 0 R \/InkCanvasLayers \d+ 0 R/);
    assert.match(pdf, /\/BBox \[0 0 90 60\][^\n]*\/Filter \/FlateDecode/);
    state.late = true;
    let active = true;
    const delayed = prepareBoardPdfInk(snapshot(), bounds, paper, true, () => active);
    active = false;
    assert.equal(await delayed, undefined);
    assert.equal(state.cancellations, 1);
    state.ignoreCancel = true;
    active = true;
    const stale = prepareBoardPdfInk(snapshot(), bounds, paper, true, () => active);
    active = false;
    assert.equal(await stale, undefined);
    assert.equal(state.cancellations, 2);
  } finally { globalThis.HarmonyPdfTaskFixture = prior; }
});
