import assert from 'node:assert/strict';
import test from 'node:test';
import { loadAdapter } from './node/arkts-adapter.mjs';
import { INKCAST_FRAME_ACK, INKCAST_SCREEN_BYTES, inkCastPresentationPacket } from
  '../harmony/entry/src/main/ets/pages/InkCastPresentationWire.ts';
import { parseInkCastInvitation } from '../harmony/entry/src/main/ets/pages/InkCastWire.ts';

const { PresentationScreen } = await loadAdapter(
  new URL('../harmony/entry/src/main/ets/pages/PresentationScreen.ets', import.meta.url), {
    '@kit.ArkUI': 'export const display = { getDefaultDisplaySync: () => ({ width: 1080, height: 1920 }) };',
    '@kit.ImageKit': 'export const image = { PixelMapFormat: { RGBA_8888: 3 }, ' +
      'createPixelMap: (...args) => globalThis.captureTest.createPixelMap(...args), ' +
      'createImagePacker: () => globalThis.captureTest.createImagePacker() };',
    '@kit.PerformanceAnalysisKit': 'export const hilog = {};',
    'BuildProfile': 'export const DEBUG = false;',
    'libinkcanvas_presentation.so': 'export default { start: (...a) => globalThis.captureTest.start(...a), ' +
      'stop: () => globalThis.captureTest.stop(), poll: () => globalThis.captureTest.poll(), status: () => globalThis.captureTest.code };'
  });
const { InkCastTransport } = await loadAdapter(
  new URL('../harmony/entry/src/main/ets/pages/InkCastTransport.ets', import.meta.url), {
    '@kit.PerformanceAnalysisKit': 'export const hilog = {};',
    'BuildProfile': 'export const DEBUG = false;',
    '@kit.NetworkKit': 'export const socket = { Protocol: { TLSv12: "TLSv1.2", TLSv13: "TLSv1.3" }, ' +
      'constructTLSSocketInstance: () => globalThis.projectionTestSocket };',
    '@kit.ArkTS': 'export const util = { TextDecoder: { create: () => ({ decodeToString: data => new TextDecoder().decode(data) }) }, ' +
      'Base64Helper: class { encodeToStringSync(bytes) { return Buffer.from(bytes).toString("base64"); } } };'
  });

const jpeg = Uint8Array.of(255, 216, 255, 192, 0, 8, 8, 1, 224, 2, 128, 1, 255, 217);
const packet = inkCastPresentationPacket(5, jpeg.buffer);
const tick = () => new Promise(resolve => setImmediate(resolve));
const approval = '{"Version":2,"Type":"check","Number":"004567"}\n{"Version":2,"Type":"ready"}\n';

function capture(t, encode) {
  t.mock.timers.enable({ apis: ['Date', 'setInterval'], now: 100_000 });
  const calls = [];
  globalThis.canIUse = () => true;
  globalThis.captureTest = {
    code: 0,
    start(width, height) { calls.push(['start', width, height]); return 0; },
    stop() { calls.push(['stop']); },
    poll() { return { width: 2, height: 2, rgba: new ArrayBuffer(16) }; },
    async createPixelMap(rgba, options) {
      assert.equal(rgba.byteLength, 16);
      assert.deepEqual(options.size, { width: 2, height: 2 });
      return { release() { calls.push(['release-pixels']); } };
    },
    createImagePacker() {
      return { packToData(_, options) { calls.push(['encode', options.quality]); return encode(options.quality); },
        release() { calls.push(['release-packer']); } };
    }
  };
  const screen = new PresentationScreen();
  t.after(() => { screen.stop(); delete globalThis.captureTest; delete globalThis.canIUse; });
  return { screen, calls };
}

function connection(t, mode, onFrame) {
  const events = new Map();
  const writes = [];
  const certificate = new Uint8Array(192);
  globalThis.projectionTestSocket = {
    on(name, handler) { events.set(name, handler); }, off(name) { events.delete(name); },
    async bind() {}, async connect() {}, async close() {},
    async getRemoteCertificate() { return { encodingFormat: 0, data: certificate }; },
    async send(value) { writes.push(value); }
  };
  const peer = parseInkCastInvitation(['INKCAST2', mode, '192.168.1.9', '53100', String(Date.now() + 120_000),
    'x'.repeat(32), Buffer.from(certificate).toString('base64url')].join('|'));
  const client = new InkCastTransport(peer, '', () => {}, () => {}, () => {}, () => {}, onFrame);
  t.after(() => { client.close(); delete globalThis.projectionTestSocket; });
  return { client, writes, receive(value) {
    const data = typeof value === 'string' ? new TextEncoder().encode(value).buffer : value;
    events.get('message')?.({ message: data });
  } };
}

test('Harmony releases and isolates screen capture when approval is paused, resumed, or revoked', async t => {
  const stalled = Promise.withResolvers();
  let first = true;
  const { screen, calls } = capture(t, () => first ? (first = false, stalled.promise) : Promise.resolve(jpeg.buffer));
  const sent = [], stops = [];
  assert.equal(screen.start(value => sent.push(value), code => stops.push(code)), true);
  assert.deepEqual(calls[0], ['start', 540, 960]);
  t.mock.timers.tick(265);
  await tick();
  assert.deepEqual(calls.at(-1), ['encode', 65]);
  screen.setPaused(true);
  screen.setPaused(false);
  stalled.resolve(jpeg.buffer);
  await tick();
  assert.equal(sent.length, 0);
  t.mock.timers.tick(265);
  await tick();
  assert.deepEqual(sent, [jpeg.buffer]);
  screen.setPaused(true);
  t.mock.timers.tick(4000);
  assert.deepEqual(sent, [jpeg.buffer, jpeg.buffer]);
  screen.setPaused(false);
  globalThis.captureTest.code = 15;
  t.mock.timers.tick(265);
  assert.deepEqual(stops, [15]);
  assert.deepEqual(calls.at(-1), ['stop']);
});

test('Harmony compresses an oversized screen JPEG before publishing and releases both native encoders', async t => {
  const { screen, calls } = capture(t, async quality => quality === 65 ? new ArrayBuffer(INKCAST_SCREEN_BYTES + 1) : jpeg.buffer);
  const sent = [];
  screen.start(frame => sent.push(frame), () => assert.fail('Capture ended'));
  t.mock.timers.tick(265);
  await tick();
  assert.deepEqual(sent, [jpeg.buffer]);
  assert.deepEqual(calls.slice(1), [['encode', 65], ['encode', 45], ['release-pixels'], ['release-packer']]);
});

test('Harmony projection waits for Windows consent and acknowledges each frame after the decoder completes', async t => {
  const decoded = Promise.withResolvers();
  const frames = [];
  const { client, writes, receive } = connection(t, 'project', async bytes => { frames.push(bytes); await decoded.promise; });
  await client.connect();
  receive(approval);
  receive(packet.header);
  receive(packet.bytes);
  assert.deepEqual(new Uint8Array(frames[0]), jpeg);
  assert.equal(writes.includes(INKCAST_FRAME_ACK), false);
  decoded.resolve();
  await tick();
  assert.equal(writes.at(-1), INKCAST_FRAME_ACK);
});

test('Harmony screen publishing sends one frame at a time after Windows consents and discards stale queued frames', async t => {
  const { client, writes, receive } = connection(t, 'screen');
  await client.connect();
  await client.present(packet);
  assert.equal(writes.length, 1);
  receive(approval);
  await client.present(packet);
  await client.present(packet);
  assert.equal(writes.length, 3);
  assert.equal(new DataView(writes[1]).getUint8(0), 5);
  assert.deepEqual(new Uint8Array(writes[2]), jpeg);
  receive(INKCAST_FRAME_ACK);
  await client.present(packet);
  assert.equal(writes.length, 5);
  client.close();
  await client.present(packet);
  assert.equal(writes.length, 5);
});
