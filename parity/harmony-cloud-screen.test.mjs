import assert from 'node:assert/strict';
import test from 'node:test';
import { loadAdapter } from './node/arkts-adapter.mjs';
import { CloudScreenEnd, CloudScreenPhase, CloudScreenPublish } from
  '../harmony/entry/src/main/ets/pages/CloudScreenPublish.ts';
import { mobilePluginForCommand, PLUGIN_CLOUD } from '../harmony/entry/src/main/ets/pages/MobilePluginPreferences.ts';

const id = 'c'.repeat(32);
const tick = () => new Promise(resolve => setImmediate(resolve));
const jpeg = (marker = 0) => Uint8Array.of(255, 216, 255, 192, 0, 8, 8, 1, 224, 2, 128, 1, marker, 255, 217).buffer;

function model(t, overrides = {}) {
  t.mock.timers.enable({ apis: ['Date', 'setTimeout'], now: 50000 });
  const trace = [], states = [];
  let onFrame, onEnded;
  const connection = {
    async signIn(address) { trace.push(['sign-in', address]); },
    async create(title) { trace.push(['create', title]); return id; },
    async upload(session, seq, frame) { trace.push(['upload', session, seq, frame]); return seq; },
    async stop(session) { trace.push(['stop', session]); },
    cancel() { trace.push(['cancel']); },
    close() { trace.push(['close']); },
    failure(error) { return error.reason ?? CloudScreenEnd.Network; },
    ...overrides
  };
  const capture = {
    start(frame, stopped) { trace.push(['capture']); onFrame = frame; onEnded = stopped; return true; },
    stop() { trace.push(['release']); }
  };
  const publish = new CloudScreenPublish(connection, capture, (...state) => states.push(state));
  t.after(() => publish.stop());
  return { publish, trace, states, frame: value => onFrame?.(value), ended: () => onEnded?.(1) };
}

const login = publisher => publisher.signIn('https://self-hosted.invalid', 'local@example.test', 'fixture');

test('Harmony publishes only after separate sign-in, system selection and a valid first JPEG', async t => {
  const m = model(t);
  m.publish.choose('Screen');
  assert.deepEqual(m.trace, []);
  await login(m.publish);
  assert.deepEqual(m.trace, [['sign-in', 'https://self-hosted.invalid']]);
  m.publish.choose('Screen');
  m.frame(new ArrayBuffer(10));
  m.frame(jpeg().slice(0, -2));
  assert.deepEqual(m.trace.slice(1), [['capture']]);
  m.frame(jpeg(4));
  await tick();
  assert.deepEqual(m.trace.slice(2), [['create', 'Screen'], ['upload', id, 1, jpeg(4)]]);
  assert.deepEqual(m.states.map(([phase]) => phase),
    [CloudScreenPhase.SigningIn, CloudScreenPhase.Ready, CloudScreenPhase.Waiting, CloudScreenPhase.Live]);
  await m.publish.stop();
  assert.deepEqual(m.trace.slice(-4), [['release'], ['cancel'], ['stop', id], ['close']]);
  m.frame(jpeg(5));
  t.mock.timers.tick(100000);
  assert.equal(m.trace.filter(([event]) => event === 'upload').length, 1);
});

test('Harmony coalesces to the newest pending screen frame and sends below four per second', async t => {
  const first = Promise.withResolvers();
  const uploads = [];
  const m = model(t, { async upload(session, seq, frame) {
    assert.equal(session, id);
    uploads.push([seq, Date.now(), new Uint8Array(frame)[12]]);
    return seq === 1 ? first.promise : seq;
  } });
  await login(m.publish);
  m.publish.choose('Screen');
  m.frame(jpeg(1));
  await tick();
  m.frame(jpeg(2));
  t.mock.timers.tick(100);
  m.frame(jpeg(3));
  first.resolve(1);
  await tick();
  t.mock.timers.tick(269);
  assert.deepEqual(uploads, [[1, 50000, 1]]);
  m.frame(jpeg(4));
  t.mock.timers.tick(1);
  await tick();
  assert.deepEqual(uploads, [[1, 50000, 1], [2, 50370, 4]]);
});

test('Harmony stops local capture immediately and retires a late session ID without uploading', async t => {
  const delayed = Promise.withResolvers();
  const m = model(t, { create: () => delayed.promise });
  await login(m.publish);
  m.publish.choose('Screen');
  m.frame(jpeg());
  const closing = m.publish.stop();
  assert.equal(m.publish.stop(), closing);
  assert.deepEqual(m.trace.slice(1), [['capture'], ['release']]);
  delayed.resolve(id);
  await closing;
  assert.deepEqual(m.trace.slice(1), [['capture'], ['release'], ['stop', id], ['close']]);
  assert.deepEqual(m.states.at(-1), [CloudScreenPhase.Closed, CloudScreenEnd.None]);
});

test('Harmony cancels pending login, permission loss and failed uploads without leaving capture active', async t => {
  const auth = Promise.withResolvers();
  const pending = model(t, { signIn: () => auth.promise });
  const logged = login(pending.publish);
  await pending.publish.stop();
  auth.resolve();
  await logged;
  pending.publish.choose('Screen');
  assert.deepEqual(pending.trace, [['cancel'], ['close']]);
  assert.deepEqual(pending.states.map(([phase]) => phase), [CloudScreenPhase.SigningIn, CloudScreenPhase.Closed]);

  const permission = modelAfterClock(t);
  await login(permission.publish);
  permission.publish.choose('Screen');
  permission.ended();
  await tick();
  assert.deepEqual(permission.states.at(-1), [CloudScreenPhase.Closed, CloudScreenEnd.Capture]);
  assert.deepEqual(permission.trace.slice(1), [['capture'], ['release'], ['cancel'], ['close']]);

  const failing = modelAfterClock(t, { async upload() { throw { reason: CloudScreenEnd.Unauthorized }; } });
  await login(failing.publish);
  failing.publish.choose('Screen');
  failing.frame(jpeg());
  await tick();
  assert.deepEqual(failing.states.at(-1), [CloudScreenPhase.Closed, CloudScreenEnd.Unauthorized]);
  assert.deepEqual(failing.trace.slice(-4), [['release'], ['cancel'], ['stop', id], ['close']]);
});

function modelAfterClock(t, overrides) {
  t.mock.timers.reset();
  return model(t, overrides);
}

test('Harmony bounds time without a delivered screen frame and cancels an outstanding upload', async t => {
  const upload = Promise.withResolvers();
  const m = model(t, { upload: () => upload.promise });
  await login(m.publish);
  m.publish.choose('Screen');
  m.frame(jpeg());
  await tick();
  t.mock.timers.tick(45000);
  await tick();
  assert.deepEqual(m.states.at(-1), [CloudScreenPhase.Closed, CloudScreenEnd.Timeout]);
  assert.deepEqual(m.trace.slice(-4), [['release'], ['cancel'], ['stop', id], ['close']]);
  upload.resolve(1);
  await tick();
  assert.ok(m.states.every(([phase]) => phase !== CloudScreenPhase.Live));
});

test('Harmony uploads standard Base64 to the authenticated screen session using the real cloud connector', async t => {
  const boardCloud = await loadAdapter(new URL('../harmony/platform/src/main/ets/net/BoardCloud.ts', import.meta.url), {
    '@kit.NetworkKit': 'export const http = { RequestMethod: { POST: "POST" }, HttpDataType: { STRING: "string" }, ' +
      'createHttp: () => globalThis.harmonyScreenHttp() };',
    '@kit.CryptoArchitectureKit': 'export const cryptoFramework = {};',
    '@kit.ArkTS': 'export const url = { URL: { parseURL: text => new URL(text) } };'
  });
  globalThis.harmonyScreenPlatform = boardCloud;
  t.after(() => { delete globalThis.harmonyScreenPlatform; delete globalThis.harmonyScreenHttp; });
  const { cloudScreenConnection } = await loadAdapter(
    new URL('../harmony/entry/src/main/ets/pages/CloudScreenConnection.ets', import.meta.url), {
      '@inkcanvas/platform': 'export const { BoardCloud, BoardCloudHttpError } = globalThis.harmonyScreenPlatform;',
      '@kit.ArkTS': 'export const util = { Base64Helper: class { encodeToStringSync(data) { return Buffer.from(data).toString("base64"); } } };'
    });
  const trace = [];
  const toResponse = [{ access_token: 'local-test-token' }, { id, kind: 'screen', title: 'Synthetic', revision: 0 },
    { revision: 1 }, { stopped: true }];
  globalThis.harmonyScreenHttp = () => ({ async request(address, options) {
    trace.push({ address: new URL(address).pathname, body: JSON.parse(options.extraData), options });
    return { responseCode: 200, result: JSON.stringify(toResponse.shift()) };
  }, destroy() {} });
  const m = model(t, cloudScreenConnection());
  await login(m.publish);
  m.publish.choose('Synthetic');
  m.frame(jpeg());
  await tick();
  await m.publish.stop();
  const path = '/v1/presentations';
  assert.deepEqual(trace.map(item => [item.address, item.body]), [
    ['/v1/auth/login', { email: 'local@example.test', password: 'fixture' }],
    [path, { kind: 'screen', title: 'Synthetic' }],
    [`${path}/${id}/frame`, { seq: 1, data: Buffer.from(jpeg()).toString('base64') }],
    [`${path}/${id}/stop`, {}]
  ]);
  assert.ok(trace.every(item => item.options.maxRedirects === 0 && item.options.usingCache === false));
  assert.ok(trace.slice(1).every(item => item.options.header.Authorization === 'Bearer local-test-token'));
  assert.equal(mobilePluginForCommand('publishCloudScreen'), PLUGIN_CLOUD);
});
