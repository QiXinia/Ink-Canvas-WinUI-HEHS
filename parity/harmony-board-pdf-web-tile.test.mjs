import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import test from 'node:test';
import { createContext, runInContext, runInNewContext } from 'node:vm';
import { VerifiedBoardPdf } from '@inkcanvas/core';
import { loadAdapter } from './node/arkts-adapter.mjs';

const pages = new URL('../harmony/entry/src/main/ets/pages/', import.meta.url);
const origin = 'https://board-pdf-tile.inkcanvas.invalid/';
const tile = { left: .125, top: .25, right: .875, bottom: .75, width: 720, height: 360 };
const chunk = 196608;

const state = { execute: undefined, decode: undefined, now: 0 };
globalThis.harmonyPdfWebTileFixture = state;
globalThis.$rawfile = name => name;
globalThis.WebResourceResponse = class {
  setResponseCode(code) { this.code = code; }
  setReasonMessage(reason) { this.reason = reason; }
  setResponseMimeType(mime) { this.type = mime; }
  setResponseEncoding(encoding) { this.encoding = encoding; }
  setResponseData(data) { this.data = data; }
  setResponseHeader(headers) { this.headers = headers; }
  setResponseIsReady(ready) { this.ready = ready; }
};

const { BoardPdfWebTiles, BOARD_PDF_TILE_URL } = await loadAdapter(new URL('BoardPdfWebTiles.ets', pages), {
  '@kit.ArkWeb': `export const webview = { WebviewController: class {
    constructor() { this.execute = globalThis.harmonyPdfWebTileFixture.execute; }
    runJavaScript(code) { return this.execute(code); }
  } };`,
  '@kit.CoreFileKit': 'export const fileIo = {};',
  '@kit.ImageKit': `const fixture = globalThis.harmonyPdfWebTileFixture;
    export const image = { createImageSource(buffer) { return fixture.decode(buffer); } };`,
  '@kit.BasicServicesKit': `export const systemDateTime = { TimeType: { ACTIVE: 0 },
    getUptime() { return globalThis.harmonyPdfWebTileFixture.now * 1000000; } };`,
  '@inkcanvas/platform': 'export const PdfOpenResult = {}; export class PdfPageSource {}'
});

async function pdf(color = 53) {
  const source = new Uint8Array(512 * 1024 + 60).fill(color);
  source.set(Buffer.from('%PDF-1.7'), 0);
  return VerifiedBoardPdf.verify(source, color.toString(16).repeat(32), async () => true);
}

function png(width, height) {
  const data = Buffer.alloc(chunk * 2 + 21, 106);
  data.set([137, 80, 78, 71, 13, 10, 26, 10]);
  data.writeUInt32BE(13, 8);
  data.write('IHDR', 12);
  data.writeUInt32BE(width, 16);
  data.writeUInt32BE(height, 20);
  return data;
}

function harness() {
  const calls = [];
  const chunks = [];
  const cleared = [];
  const mounts = [];
  const decoded = [];
  const settings = { intercept: undefined, dimension: undefined, reply: null, encoded: undefined, pendingDecode: null,
    sourceError: false };
  let serial = 0;
  let reply = null;
  let binary = null;
  const sandbox = createContext({ pdfBoardTile: {
    start(command, args) {
      calls.push({ command, args: JSON.parse(JSON.stringify(args)) });
      if (command === 'open') reply = { count: 1 };
      if (command === 'render') {
        binary = png(args.width, args.height);
        reply = settings.reply ?? { width: args.width, height: args.height, size: binary.length };
      }
      return ++serial;
    },
    status(handle) {
      if (handle !== serial || !reply) return 'error';
      return settings.sourceError && calls.at(-1).command === 'render' ? 'source-error' : 'ok';
    },
    take(handle) { return handle === serial && reply ? JSON.stringify(reply) : ''; },
    bytes(handle, offset, length) {
      chunks.push([offset, length]);
      const normal = handle === serial && binary ? binary.subarray(offset, offset + length).toString('base64') : '';
      return settings.encoded ? settings.encoded(normal, offset) : normal;
    },
    clear(handle) {
      cleared.push(handle);
      if (handle === serial) { binary = null; reply = null; }
    },
    close() { calls.push({ command: 'close' }); binary = null; reply = null; }
  } });
  sandbox.window = sandbox;
  state.now = 0;
  state.execute = async script => {
    const intercepted = settings.intercept?.(script);
    return intercepted === undefined ? JSON.stringify(runInContext(script, sandbox)) ?? 'null' : intercepted;
  };
  state.decode = buffer => {
    const header = Buffer.from(buffer);
    const size = settings.dimension ?? { width: header.readUInt32BE(16), height: header.readUInt32BE(20) };
    const pixels = { freed: 0, getImageInfoSync: () => ({ size }), async release() { this.freed++; } };
    const item = { pixels, freed: 0, async release() { this.freed++; },
      async createPixelMap() {
        if (settings.pendingDecode) {
          settings.pendingDecode.started.resolve();
          await settings.pendingDecode.late.promise;
        }
        return pixels;
      } };
    decoded.push(item);
    return item;
  };
  const renderer = new BoardPdfWebTiles();
  renderer.initialize(mounted => mounts.push(mounted));
  return { renderer, calls, chunks, cleared, mounts, decoded, settings };
}

test('Harmony tile Web isolates assets, issues one bounded memory lease, and releases it when idle', async t => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  const { renderer, calls, chunks, cleared, mounts, decoded } = harness();
  assert.equal(BOARD_PDF_TILE_URL, origin + 'pdf-tile.html');
  const root = renderer.resource(BOARD_PDF_TILE_URL, 'GET', true);
  assert.equal(root.data, 'pdf-fallback/pdf-tile.html');
  assert.equal(root.type, 'text/html');
  for (const script of ['pdf-tile.js', 'range-source.js', 'limits.js', 'pdfjs/pdf.min.mjs', 'pdfjs/pdf.worker.min.mjs',
    'pdfjs/iccs/example.icc', 'pdfjs/wasm/qcms_bg.wasm', 'pdfjs/standard_fonts/Foxit-Italic.pfb']) {
    assert.equal(renderer.resource(origin + script, 'GET', false).data, 'pdf-fallback/' + script);
    assert.equal(renderer.resource(origin + script, 'GET', true).code, 404);
    assert.equal(renderer.resource(origin + script, 'POST', false).code, 404);
  }
  for (const name of ['pdf-tile.html', 'pdf-tile.js?x=2', 'reader.html', 'reader.js', 'secure-ink.js', 'board.html',
    'pdf-lib.min.js', 'pdf-editable-ink.js', '%70df-tile.js', '../pdf-tile.js', 'pdfjs/../pdf-tile.js']) {
    assert.equal(renderer.resource(origin + name, 'GET', false).code, 404, name);
  }
  assert.equal(renderer.resource('https://board-pdf.inkcanvas.invalid/pdf-tile.html', 'GET', true).code, 404);

  const source = await pdf();
  const pixels = await renderer.render(source, tile);
  assert.equal(pixels, decoded[0].pixels);
  assert.equal(decoded[0].freed, 1);
  assert.deepEqual(chunks, [[0, chunk], [chunk, chunk], [2 * chunk, 21]]);
  assert.equal(cleared.length, 1);
  assert.deepEqual(mounts, [true]);
  const first = calls[0].args;
  const route = origin + 'source/' + first.id + '/';
  assert.equal(first.length, source.Bytes.length);
  assert.deepEqual([...new Uint8Array(renderer.resource(route + '0/8', 'GET', false).data)], [...source.Bytes.subarray(0, 8)]);
  assert.equal(renderer.resource(route + '0/524288', 'GET', false).data.byteLength, 524288);
  for (const [part, code] of [['0/524289', 416], [`${source.Bytes.length}/1`, 416], ['00/3', 404], ['0/3?x=1', 404]]) {
    assert.equal(renderer.resource(route + part, 'GET', false).code, code, part);
  }
  assert.equal(renderer.resource(route + '0/8', 'POST', false).code, 404);
  assert.equal(renderer.resource(route + '0/8', 'GET', true).code, 404);
  assert.equal(renderer.resource(route.replace(origin, 'https://pdf.inkcanvas.invalid/') + '0/8', 'GET', false).code, 404);
  const further = await renderer.render(source, { ...tile, height: 560 });
  assert.ok(further);
  assert.deepEqual(calls.map(call => call.command), ['open', 'render', 'render']);
  const other = await pdf(37);
  assert.ok(await renderer.render(other, tile));
  assert.equal(renderer.resource(route + '0/8', 'GET', false).code, 404);
  const second = calls.findLast(call => call.command === 'open').args.id;
  assert.notEqual(second, first.id);
  const active = origin + `source/${second}/8/4`;
  assert.equal(renderer.resource(active, 'GET', false).code, 200);
  t.mock.timers.tick(10000);
  assert.equal(renderer.resource(active, 'GET', false).code, 404);
  assert.deepEqual(mounts, [true, false]);
  assert.equal(calls.at(-1).command, 'close');
});

test('Harmony tile Web rejects bad geometry, oversized and broken PNGs before decode', async () => {
  const { renderer, settings, decoded, calls } = harness();
  const source = await pdf();
  assert.equal(await renderer.render(source, { ...tile, width: 3073 }), null);
  assert.equal(await renderer.render(source, { ...tile, top: .95, bottom: .9 }), null);
  assert.equal(await renderer.render({ Sha256: 'invalid', Bytes: source.Bytes }, tile), null);
  assert.equal(calls.length, 0);
  const invalid = [null, 'x', 0, 23, 1.5, 18 * 1024 * 1024 + 1];
  for (const size of invalid) {
    settings.reply = { width: tile.width, height: tile.height, size };
    assert.equal(await renderer.render(source, tile), null);
  }
  settings.reply = { width: tile.width + 1, height: tile.height, size: 300 };
  assert.equal(await renderer.render(source, tile), null);
  settings.reply = null;
  settings.encoded = () => '--bad--';
  assert.equal(await renderer.render(source, tile), null);
  settings.encoded = (value, offset) => offset > 0 ? value : 'A' + value.slice(1);
  assert.equal(await renderer.render(source, tile), null);
  assert.equal(decoded.length, 0);
  settings.encoded = undefined;
  settings.dimension = { width: tile.width * 2, height: tile.height };
  assert.equal(await renderer.render(source, tile), null);
  assert.equal(decoded[0].pixels.freed, 1);
  assert.equal(decoded[0].freed, 1);
});

test('Harmony retains the preview for a rejected PDF source without retrying it at every zoom', async () => {
  const { renderer, settings, calls, chunks, mounts } = harness();
  const unsafe = await pdf();
  assert.equal(renderer.canRender(unsafe), true);
  settings.sourceError = true;
  assert.equal(await renderer.render(unsafe, tile), null);
  assert.equal(renderer.canRender(unsafe), false);
  settings.sourceError = false;
  renderer.reset();
  assert.equal(await renderer.render(unsafe, { ...tile, width: 1000 }), null);
  assert.deepEqual(calls.map(call => call.command), ['open', 'render', 'close']);
  assert.deepEqual(chunks, []);
  assert.deepEqual(mounts, [true, false]);
  const other = await pdf(77);
  assert.ok(await renderer.render(other, tile));
  renderer.reset();
});

test('Harmony tile Web revokes its source and frees a late decode when the viewport changes', async t => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  const { renderer, calls, settings, mounts, decoded } = harness();
  const source = await pdf();
  const blocked = Promise.withResolvers();
  const seen = Promise.withResolvers();
  settings.intercept = script => {
    if (!script.startsWith('pdfBoardTile.bytes')) return undefined;
    seen.resolve();
    return blocked.promise;
  };
  const first = renderer.render(source, tile);
  await seen.promise;
  const id = calls[0].args.id;
  const old = origin + `source/${id}/0/1`;
  assert.equal(renderer.resource(old, 'GET', false).code, 200);
  renderer.reset();
  assert.equal(renderer.resource(old, 'GET', false).code, 404);
  assert.equal(await first, null);
  blocked.resolve('"AAAA"');
  settings.intercept = undefined;
  settings.pendingDecode = { started: Promise.withResolvers(), late: Promise.withResolvers() };
  const second = renderer.render(source, tile);
  await settings.pendingDecode.started.promise;
  assert.equal(await renderer.render(source, tile), null);
  t.mock.timers.tick(3000);
  assert.equal(await second, null);
  assert.equal(await renderer.render(source, tile), null, 'expired native image decode stays bounded to one');
  settings.pendingDecode.late.resolve();
  for (let i = 0; i < 12; i++) await Promise.resolve();
  assert.equal(decoded[0].pixels.freed, 1);
  assert.equal(decoded[0].freed, 1);
  settings.pendingDecode = null;
  assert.ok(await renderer.render(source, tile));
  renderer.reset();
  assert.deepEqual(mounts, [true, false, true, false, true, false]);
});

test('Harmony replaces the preview within the same ArkUI raster slot and keeps alpha and the page pose', () => {
  const path = new URL('Index.ets', pages);
  const source = readFileSync(path, 'utf8').replaceAll('\r', '');
  const start = source.indexOf('  private boardPdfRaster(');
  const handler = source.slice(start, source.indexOf('\n  }', start) + 4);
  const context = { DEBUG: false, identityMatrix: () => [], matrixFromArray: value => value, boardPdfTile: () => tile };
  const Board = runInNewContext(stripTypeScriptTypes('class Board {\n' + handler + '\n}\nBoard', { mode: 'transform' }), context);
  const board = new Board();
  const preview = { getImageInfoSync: () => ({ size: { width: 320, height: 240 } }) };
  const refined = { label: 'refined' };
  const transform = [0, 1, -1, 0, 200, 0];
  const pdf = { Id: 'page', Metadata: 'attached', PdfSource: { Metadata: 'attached' } };
  const existing = { Before: 1, Pixels: preview, Left: 40, Top: 80, Width: 400, Height: 500, Alpha: .56, Transform: transform };
  const ordinary = { Before: 3, Pixels: 'ordinary' };
  const frame = { pdfAssets: new Map([[0, pdf]]), raster: [existing, ordinary], lastRaster: null };
  Object.assign(board, { boardPdfTiles: { begin() {}, end() {}, tile: () => ({ tile, pixels: refined }) },
    reportBoardPdfPlan() {}, controller: { ViewTransform: [1, 0, 0, 1, 0, 0] }, getUIContext: () => ({ vp2px: () => 2 }) });
  const layers = board.boardPdfRaster(frame);
  assert.equal(layers.length, 2, 'the old preview is not painted twice under the refined crop');
  assert.equal(layers[1], ordinary);
  assert.equal(layers[0].Pixels, refined);
  assert.equal(layers[0].Before, 1, 'editable translucent foreground ink remains above the PDF');
  assert.equal(layers[0].Alpha, .56);
  assert.equal(layers[0].Transform, transform);
  assert.deepEqual([layers[0].Left, layers[0].Top, layers[0].Width, layers[0].Height], [90, 205, 300, 250]);
  assert.equal(frame.raster[0], existing);
});

test('Harmony can exercise the Web backend on debug devices and restore PDFKit without a stale tile', () => {
  const source = readFileSync(new URL('Index.ets', pages), 'utf8').replaceAll('\r', '');
  const handlers = ['boardPdfNativeTilesAvailable', 'boardPdfBackendChanged'].map(name => {
    const start = source.indexOf('  private ' + name + '(');
    return source.slice(start, source.indexOf('\n  }', start) + 4);
  });
  const code = stripTypeScriptTypes('class Board {\n' + handlers.join('\n') + '\n}\nnew Board()', { mode: 'transform' });
  for (const debug of [true, false]) {
    let capability = true;
    let discarded = 0;
    let refreshes = 0;
    const board = runInNewContext(code, { DEBUG: debug, canIUse(name) {
      assert.equal(name, 'SystemCapability.OfficeService.PDFService.Core');
      return capability;
    } });
    Object.assign(board, { forceBoardPdfWebTiles: false, boardOpen: true, scanBackground: false,
      boardPdfTiles: { reset: () => discarded++ }, refreshScene: () => refreshes++ });
    assert.equal(board.boardPdfNativeTilesAvailable(), true);
    board.forceBoardPdfWebTiles = true;
    board.boardPdfBackendChanged();
    assert.equal(board.boardPdfNativeTilesAvailable(), !debug);
    board.forceBoardPdfWebTiles = false;
    board.boardPdfBackendChanged();
    assert.equal(board.boardPdfNativeTilesAvailable(), true);
    capability = false;
    assert.equal(board.boardPdfNativeTilesAvailable(), false);
    assert.equal(discarded, debug ? 2 : 0);
    assert.equal(refreshes, discarded);
  }
});
