import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { loadAdapter } from './node/arkts-adapter.mjs';
import { chartFocus, containPresentationZoom, presentationChartRange } from
  '../harmony/entry/src/main/ets/pages/CloudPresentationViewport.ts';
import { mobilePluginForCommand, PLUGIN_CLOUD } from '../harmony/entry/src/main/ets/pages/MobilePluginPreferences.ts';

const { CloudPresentationWatch, CloudWatchEnd } = await loadAdapter(
  new URL('../harmony/entry/src/main/ets/pages/CloudPresentationWatch.ets', import.meta.url), {});
const { BoardCloud, BoardCloudHttpError } = await loadAdapter(
  new URL('../harmony/platform/src/main/ets/net/BoardCloud.ts', import.meta.url), {
    '@kit.NetworkKit': 'export const http = { RequestMethod: { GET: "GET", POST: "POST" }, ' +
      'HttpDataType: { STRING: "string" }, createHttp: () => globalThis.harmonyCloudHttp.create() };',
    '@kit.CryptoArchitectureKit': 'export const cryptoFramework = {};',
    '@kit.ArkTS': 'export const url = { URL: { parseURL: text => new URL(text) } };'
  });

const contract = JSON.parse(readFileSync(new URL('../shared/presentation/v1.json', import.meta.url), 'utf8'));
const lab = { id: 'a'.repeat(32), title: 'Offline physics', kind: 'lab', revision: 0 };
const screen = { id: 'b'.repeat(32), title: 'Selected window', kind: 'screen', revision: 0 };
const jpeg = Uint8Array.of(255, 216, 255, 192, 0, 8, 8, 1, 224, 2, 128, 1, 255, 217);
const tick = () => new Promise(resolve => setImmediate(resolve));

function watcher(t, read, classify = () => CloudWatchEnd.Connection) {
  const requests = [], received = [], stopped = [];
  let cancels = 0;
  const watch = new CloudPresentationWatch((id, after) => {
    requests.push([id, after]);
    return read(id, after);
  }, () => { cancels++; }, classify);
  t.after(() => watch.stop());
  return { requests, received, stopped, watch, get cancels() { return cancels; },
    start(entry, present = async frame => { received.push(frame); }) {
      watch.start(entry, present, reason => stopped.push(reason));
    } };
}

test('Harmony waits for an explicitly chosen lab session and polls at most one frame until the viewer accepts it', async t => {
  t.mock.timers.enable({ apis: ['setTimeout', 'Date'], now: 100000 });
  const display = Promise.withResolvers();
  const latest = watcher(t, async (_, after) => after === 0 ? { revision: 2, data: contract.example } : { revision: 2, data: null });
  assert.deepEqual(latest.requests, []);
  latest.start(lab, async data => { latest.received.push(data.lab); await display.promise; });
  await tick();
  assert.deepEqual(latest.requests, [[lab.id, 0]]);
  assert.deepEqual(latest.received, [contract.example]);
  t.mock.timers.tick(10000);
  assert.equal(latest.requests.length, 1);
  display.resolve();
  await tick();
  t.mock.timers.tick(419);
  assert.equal(latest.requests.length, 1);
  t.mock.timers.tick(1);
  await tick();
  assert.deepEqual(latest.requests, [[lab.id, 0], [lab.id, 2]]);
  assert.deepEqual(latest.received, [contract.example]);
});

test('Harmony cancels delayed cloud replies when the user switches sessions or leaves the viewer', async t => {
  t.mock.timers.enable({ apis: ['setTimeout', 'Date'], now: 100000 });
  const stale = Promise.withResolvers();
  const image = Promise.withResolvers();
  const latest = watcher(t, id => id === lab.id ? stale.promise : image.promise);
  latest.start(lab);
  latest.start(screen);
  assert.equal(latest.cancels, 1);
  stale.resolve({ revision: 1, data: contract.example });
  await tick();
  assert.deepEqual(latest.received, []);
  image.resolve({ revision: 1, data: Buffer.from(jpeg).toString('base64') });
  await tick();
  assert.deepEqual(new Uint8Array(latest.received[0].jpeg), jpeg);
  latest.watch.stop();
  t.mock.timers.tick(90000);
  assert.deepEqual(latest.requests, [[lab.id, 0], [screen.id, 0]]);
  assert.deepEqual(latest.stopped, []);
});

test('Harmony expires absent or idle presentations and ends the view on invalid frame data', async t => {
  t.mock.timers.enable({ apis: ['setTimeout', 'Date'], now: 100000 });
  const waiting = watcher(t, () => Promise.withResolvers().promise);
  waiting.start(lab);
  t.mock.timers.tick(20000);
  assert.deepEqual(waiting.stopped, [CloudWatchEnd.Timeout]);
  assert.equal(waiting.cancels, 1);
  const idle = watcher(t, async (_, after) => after === 0 ? { revision: 1, data: contract.example } : { revision: 1, data: null });
  idle.start(lab);
  await tick();
  t.mock.timers.tick(45000);
  await tick();
  assert.deepEqual(idle.stopped, [CloudWatchEnd.Timeout]);
  const invalid = watcher(t, async () => ({ revision: 1, data: 'data:image/jpeg;base64,' + Buffer.from(jpeg).toString('base64') }));
  invalid.start(screen);
  await tick();
  assert.deepEqual(invalid.stopped, [CloudWatchEnd.Invalid]);
});

test('Harmony treats HTTP session removal and revoked access as terminal with no retry', async t => {
  t.mock.timers.enable({ apis: ['setTimeout', 'Date'], now: 100000 });
  for (const reason of [CloudWatchEnd.Ended, CloudWatchEnd.Unauthorized]) {
    const latest = watcher(t, async () => { throw new Error('Remote ended the subscription'); }, () => reason);
    latest.start(lab);
    await tick();
    t.mock.timers.tick(60000);
    assert.deepEqual(latest.requests, [[lab.id, 0]]);
    assert.deepEqual(latest.stopped, [reason]);
  }
});

test('Harmony only sends credentials to the explicitly chosen HTTPS service and rejects redirected or duplicate session results', async t => {
  const calls = [];
  const responses = [
    { responseCode: 307, result: '{}' },
    { responseCode: 200, result: '{"access_token":"authorized-fixture"}' },
    { responseCode: 200, result: JSON.stringify({ items: [lab, lab] }) },
    { responseCode: 200, result: JSON.stringify({ items: [lab, screen] }) },
    { responseCode: 404, result: '{}' }
  ];
  globalThis.harmonyCloudHttp = { create: () => ({
    async request(address, options) { calls.push({ address, options }); return responses.shift(); }, destroy() {}
  }) };
  t.after(() => { delete globalThis.harmonyCloudHttp; });
  const client = new BoardCloud();
  await assert.rejects(client.authenticate('http://cloud.example', 'me@example.test', 'fixture-secret'), /HTTPS/);
  assert.deepEqual(calls, []);
  await assert.rejects(client.authenticate('https://cloud.example', 'me@example.test', 'fixture-secret'),
    failure => failure instanceof BoardCloudHttpError && failure.status === 307);
  await client.authenticate('https://cloud.example', 'me@example.test', 'fixture-secret');
  await assert.rejects(client.listPresentations(), /Invalid cloud presentation list/);
  assert.deepEqual(await client.listPresentations(), [lab, screen]);
  await assert.rejects(client.pullPresentationFrame(lab.id, 12), failure => failure.status === 404);
  assert.equal(calls.at(-1).address, 'https://cloud.example/v1/presentations/' + lab.id + '/frame?after=12');
  assert.ok(calls.every(call => call.options.maxRedirects === 0 && call.options.usingCache === false));
  assert.ok(calls.slice(2).every(call => call.options.header.Authorization === 'Bearer authorized-fixture'));
  assert.equal(mobilePluginForCommand('watchCloudPresentation'), PLUGIN_CLOUD);
  client.close();
  await assert.rejects(client.listPresentations(), /not signed in/);
});

test('Harmony confines zoomed screen and experimental data to portrait, short landscape and rotated viewports', () => {
  assert.deepEqual(containPresentationZoom(1600, 900, 320, 660, { scale: 6, x: 900, y: 900 }),
    { scale: 6, x: 800, y: 210 });
  assert.deepEqual(containPresentationZoom(900, 1600, 700, 300, { scale: 2, x: 400, y: -400 }),
    { scale: 2, x: 0, y: -150 });
  assert.deepEqual(containPresentationZoom(900, 1600, 700, 300, { scale: 1, x: 400, y: -400 }),
    { scale: 1, x: 0, y: 0 });
  assert.equal(chartFocus(2, -1), .25);
  assert.equal(chartFocus(2, 1.2), .75);
  const source = { ...contract.example, x: [0, 1, 2, 3], channels: [{ name: 'X', unit: 'm', values: [0, 2, 3, 4] },
    { name: 'Y', unit: 'm', values: [2, 1, 0, 1] }, { name: 'V', unit: 'm/s', values: [-60, 30, 55, 10] }] };
  const range = presentationChartRange(source, 0, 2, .75);
  assert.deepEqual([range.left, range.right, range.channels], [1.5, 3, [0, 1]]);
  const other = presentationChartRange(source, 2, 1, .5);
  assert.deepEqual(other.channels, [2]);
  assert.ok(other.bottom < -60 && other.top > 55);
});
