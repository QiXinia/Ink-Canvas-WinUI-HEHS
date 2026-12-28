import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { loadAdapter } from './node/arkts-adapter.mjs';

const frame = JSON.parse(readFileSync(new URL('../shared/presentation/v1.json', import.meta.url), 'utf8')).example;
const oldService = 'https://old-school.invalid';
const newService = 'https://new-school.invalid';
const publisherId = 'a'.repeat(32);
const newId = 'b'.repeat(32);
const peerId = 'c'.repeat(32);
const sessionsPath = '/v1/presentations';

function response(code, data) {
  return { responseCode: code, result: JSON.stringify(data) };
}

async function fixture(t, hold) {
  const cloud = await loadAdapter(new URL('../harmony/platform/src/main/ets/net/BoardCloud.ts', import.meta.url), {
    '@kit.NetworkKit': 'export const http = { RequestMethod: { POST: "POST" }, HttpDataType: { STRING: "string" }, ' +
      'createHttp: () => globalThis.harmonyRevocationHttp() };',
    '@kit.CryptoArchitectureKit': 'export const cryptoFramework = {};',
    '@kit.ArkTS': 'export const url = { URL: { parseURL: text => new URL(text) } };'
  });
  globalThis.harmonyRevocationCloud = cloud;
  t.after(() => {
    delete globalThis.harmonyRevocationCloud;
    delete globalThis.harmonyRevocationHttp;
  });
  const { CloudLabPresentation } = await loadAdapter(
    new URL('../harmony/entry/src/main/ets/pages/CloudLabPresentation.ets', import.meta.url), {
      '@inkcanvas/platform': 'export const { BoardCloud } = globalThis.harmonyRevocationCloud;'
    });
  const gate = Promise.withResolvers();
  const reached = Promise.withResolvers();
  const trace = [];
  const sessions = new Map([[peerId, 'peer-token']]);
  globalThis.harmonyRevocationHttp = () => {
    let fail;
    let active = false;
    return {
      async request(address, options) {
        const url = new URL(address);
        const authorized = options.header.Authorization;
        const body = JSON.parse(options.extraData);
        const token = url.origin === oldService ? 'old-token' : 'new-token';
        const id = url.origin === oldService ? publisherId : newId;
        trace.push({ service: url.origin, path: url.pathname, authorized, body });
        assert.equal(options.maxRedirects, 0);
        if (url.pathname === '/v1/auth/login') {
          assert.equal(authorized, undefined);
          return response(200, { access_token: token });
        }
        assert.equal(authorized, 'Bearer ' + token);
        async function maybeWait(stage) {
          if (token !== 'old-token' || hold !== stage) return;
          const aborted = new Promise((_, reject) => { fail = reject; });
          active = true;
          reached.resolve();
          try { await Promise.race([aborted, gate.promise]); }
          finally { active = false; }
        }
        if (url.pathname === sessionsPath) {
          sessions.set(id, token);
          await maybeWait('create');
          return response(200, { id, ...body, revision: 0 });
        }
        if (url.pathname === sessionsPath + '/' + id + '/frame') {
          assert.equal(sessions.get(id), token);
          await maybeWait('upload');
          return response(200, { revision: body.seq });
        }
        if (url.pathname === sessionsPath + '/' + id + '/stop') {
          assert.equal(sessions.get(id), token);
          await maybeWait('stop');
          sessions.delete(id);
          return response(200, { stopped: true });
        }
        assert.fail('Cleanup must address exactly the session created by the local publisher');
      },
      destroy() { if (active) fail(new Error('fixture request cancelled')); }
    };
  };
  return {
    create: () => new CloudLabPresentation(), cloud, gate, reached, sessions, trace,
    login: (publisher, server = oldService) => publisher.start(server, 'local@example.invalid', 'fixture-only', frame)
  };
}

test('switching a Harmony lab publisher retires a late old session ID on its original service and bearer only', async t => {
  const f = await fixture(t, 'create');
  const old = f.create();
  const starting = f.login(old);
  await f.reached.promise;
  assert.equal(f.sessions.get(publisherId), 'old-token');
  const closing = old.stop();
  assert.equal(old.stop(), closing);
  old.present({ ...frame, seq: frame.seq + 1 });

  const next = f.create();
  assert.equal(await f.login(next, newService), true);
  f.gate.resolve();
  assert.equal(await starting, false);
  await closing;
  assert.deepEqual([...f.sessions.keys()], [peerId, newId]);
  assert.deepEqual(f.trace.filter(entry => entry.service === oldService).map(entry => [entry.path, entry.authorized]), [
    ['/v1/auth/login', undefined], [sessionsPath, 'Bearer old-token'],
    [sessionsPath + '/' + publisherId + '/stop', 'Bearer old-token']
  ]);
  await next.stop();
  assert.deepEqual([...f.sessions.keys()], [peerId]);
});

test('disabling a Harmony lab publisher cancels the first in-flight upload and still stops the remote ID', async t => {
  const f = await fixture(t, 'upload');
  const old = f.create();
  const starting = f.login(old);
  await f.reached.promise;
  const stopping = old.stop();
  await stopping;
  assert.equal(await starting, false);
  assert.deepEqual([...f.sessions.keys()], [peerId]);
  assert.deepEqual(f.trace.map(entry => entry.path), [
    '/v1/auth/login', sessionsPath, sessionsPath + '/' + publisherId + '/frame',
    sessionsPath + '/' + publisherId + '/stop'
  ]);
  assert.equal(await f.login(old), false);
});

test('Harmony releases an outgoing publication lease when the retirement request exceeds its deadline', async t => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  const f = await fixture(t, 'stop');
  const client = new f.cloud.BoardCloud();
  await client.authenticate(oldService, 'local@example.invalid', 'fixture-only');
  const session = await client.createPresentation('lab', 'Synthetic');
  const retiring = client.stopPresentation(session.id);
  const expired = assert.rejects(retiring);
  await f.reached.promise;
  t.mock.timers.tick(3000);
  await expired;
  client.close();
  assert.deepEqual([...f.sessions.keys()], [peerId, publisherId]);
  await assert.rejects(client.stopPresentation(session.id));
});
