import assert from 'node:assert/strict';
import test from 'node:test';
import { runInNewContext } from 'node:vm';
import { loadAdapter } from './node/arkts-adapter.mjs';
import { InkCastForeground } from '../harmony/entry/src/main/ets/pages/InkCastPages.ts';
import { inkCastCertificatePem, inkCastGreeting, parseInkCastInvitation }
  from '../harmony/entry/src/main/ets/pages/InkCastWire.ts';
import { inkCastPresentationPacket } from '../harmony/entry/src/main/ets/pages/InkCastPresentationWire.ts';

// Exercise the production ArkTS transport. Substitute only the Kit interfaces.
// Certificate bytes and the ticket are synthetic and never reach a real socket.
const { InkCastTransport } = await loadAdapter(
  new URL('../harmony/entry/src/main/ets/pages/InkCastTransport.ets', import.meta.url), {
    '@kit.PerformanceAnalysisKit': 'export const hilog = { info: (...args) => globalThis.inkCastStageProbe?.push(args) };',
    'BuildProfile': 'export const DEBUG = true;',
    '@kit.NetworkKit': 'export const socket = { Protocol: { TLSv12: "TLSv1.2", TLSv13: "TLSv1.3" }, ' +
      'constructTLSSocketInstance: () => globalThis.inkCastTestSocket };',
    '@kit.ArkTS': 'import { types } from "node:util"; class Decoder { static create(...args) { return new Decoder(...args) } ' +
      'constructor(...args) { this.decoder = new TextDecoder(...args) } decodeToString(data) { return this.decoder.decode(data) } } ' +
      'export const util = { TextDecoder: Decoder, types: class { isUint8Array(value) { return types.isUint8Array(value) } }, ' +
      'Base64Helper: class { encodeToStringSync(bytes) { return Buffer.from(bytes).toString("base64") } } };'
  });
const check = '{"Version":2,"Type":"check","Number":"004567"}\n';
const ready = '{"Version":2,"Type":"ready"}\n';
const query = step => JSON.stringify({ Version: 2, Type: 'page', Step: step }) + '\n';
const state = '{"Version":2,"Type":"pages","Index":2,"Count":3,"Busy":false}\n';
const certificate = Uint8Array.from({ length: 192 }, (_, i) => i);
const encoded = Buffer.from(certificate).toString('base64url');

function peer(direction = 'pages') {
  return parseInkCastInvitation(['INKCAST2', direction, '192.168.1.9', '53100', String(Date.now() + 1250),
    'x'.repeat(32), encoded].join('|'));
}

function connection(invitation = peer(), outgoing = '') {
  const events = new Map();
  const writes = [], checks = [], updates = [], results = [];
  const socket = {
    closed: 0,
    bound: false,
    on(name, listener) { if (this.bound) events.set(name, listener); },
    off(name) { events.delete(name); },
    async bind() { this.bound = true; },
    async connect(options) { this.options = options; },
    async getRemoteCertificate() { return { encodingFormat: 0, data: certificate }; },
    async send(data) { writes.push(data); },
    async close() { this.closed++; },
    receive(value) { events.get('message')?.({ message: new TextEncoder().encode(value).buffer }); }
  };
  globalThis.inkCastTestSocket = socket;
  try {
    const client = new InkCastTransport(invitation, outgoing, n => checks.push(n),
      (ok, action) => results.push([ok, action]), (page, enabled) => updates.push([page, enabled]));
    return { client, invitation, socket, events, writes, checks, updates, results };
  } finally {
    delete globalThis.inkCastTestSocket;
  }
}

test('debug pairing logs contain only known stage names and numeric error codes', async t => {
  const records = [];
  globalThis.inkCastStageProbe = records;
  t.after(() => { delete globalThis.inkCastStageProbe; });
  const { client, events, socket } = connection();
  await client.connect();
  socket.receive(check + ready);
  events.get('error')({ code: 2300123, message: 'private fake connection details' });
  assert.deepEqual(records.map(entry => entry.slice(3)), [
    ['bind', 0], ['connect', 0], ['peer certificate', 0], ['greeting', 0], ['message received', 0], ['payload array buffer', 0],
    ['number', 0], ['ready', 0], ['ready', 2300123], ['closed', 2300123]
  ]);
  assert.ok(records.every(entry => entry.length === 5 && entry[2] === 'stage=%{public}s code=%{public}d'));
});

test('TLS subscribes after binding and assembles a fragmented verification code before the original deadline', async t => {
  t.mock.timers.enable({ apis: ['setTimeout', 'Date'], now: 10_000 });
  const { client, checks, socket } = connection(peer('lab'));
  await client.connect();
  socket.receive(check.slice(0, 13));
  assert.deepEqual(checks, []);
  socket.receive(check.slice(13));
  assert.deepEqual(checks, ['004567']);
  client.close();
});

test('diagnostics distinguish a missing TLS message from a received malformed verification frame', async t => {
  t.mock.timers.enable({ apis: ['setTimeout', 'Date'], now: 20_000 });
  const records = [];
  globalThis.inkCastStageProbe = records;
  t.after(() => { delete globalThis.inkCastStageProbe; });
  const { client } = connection(peer('lab'));
  await client.connect();
  t.mock.timers.tick(1300);
  assert.deepEqual(records.map(entry => entry[3]), ['bind', 'connect', 'peer certificate', 'greeting', 'timeout', 'closed']);
  records.length = 0;
  const next = connection(peer('lab'));
  await next.client.connect();
  next.socket.receive(check.replace('\n', '\r\n'));
  assert.deepEqual(next.checks, []);
  assert.deepEqual(records.map(entry => entry[3]), [
    'bind', 'connect', 'peer certificate', 'greeting', 'message received', 'payload array buffer',
    'frame parse error', 'control ASCII rejected', 'closed'
  ]);
});

test('native-realm buffers work and malformed or oversized message shapes are rejected before decoding', async t => {
  const records = [];
  globalThis.inkCastStageProbe = records;
  t.after(() => { delete globalThis.inkCastStageProbe; });
  const remote = runInNewContext('new Uint8Array(input).buffer', { input: [...new TextEncoder().encode(check)] });
  assert.equal(remote instanceof ArrayBuffer, false);
  const { client, checks, events } = connection(peer('lab'));
  await client.connect();
  events.get('message')({ message: remote });
  assert.deepEqual(checks, ['004567']);
  client.close();

  for (const [message, stage] of [[undefined, 'callback payload missing'], [{ byteLength: 52 }, 'message buffer rejected'],
    [{ byteLength: 257 }, 'message size rejected'], [new ArrayBuffer(257), 'message size rejected'],
    [new TextEncoder().encode('{"Version":2,"Type":"wrong"}\n').buffer, 'protocol frame rejected']]) {
    records.length = 0;
    const invalid = connection(peer('lab'));
    await invalid.client.connect();
    invalid.events.get('message')({ message });
    assert.deepEqual(invalid.checks, []);
    assert.deepEqual(records.map(record => record[3]).slice(-3), ['frame parse error', stage, 'closed']);
  }
});

test('NetStack Uint8Array messages retain their offset and only the reported bytes reach the control parser', async t => {
  const records = [];
  globalThis.inkCastStageProbe = records;
  t.after(() => { delete globalThis.inkCastStageProbe; });
  const payload = new TextEncoder().encode(check);
  const view = runInNewContext(`
    const storage = new Uint8Array(input.length + 780).fill(255);
    storage.set(input, 600);
    storage.subarray(600, 600 + input.length)
  `, { input: [...payload] });
  assert.equal(view instanceof Uint8Array, false);
  const legit = connection(peer('lab'));
  await legit.client.connect();
  legit.events.get('message')({ message: view, remoteInfo: { size: view.byteLength } });
  assert.deepEqual(legit.checks, ['004567']);
  assert.ok(records.some(record => record[3] === 'payload byte view'));
  legit.client.close();

  for (const [event, stage] of [[view, 'callback payload missing'],
    [{ message: new Uint16Array(40) }, 'message buffer rejected'],
    [{ message: new DataView(payload.buffer) }, 'message buffer rejected'],
    [{ message: view, remoteInfo: { size: view.length - 1 } }, 'remote size rejected'],
    [{ message: view, remoteInfo: { size: view.length + 1 } }, 'remote size rejected'],
    [{ message: view, remoteInfo: { size: String(view.length) } }, 'remote size rejected']]) {
    records.length = 0;
    const bad = connection(peer('lab'));
    await bad.client.connect();
    bad.events.get('message')(event);
    assert.deepEqual(bad.checks, []);
    assert.deepEqual(records.map(record => record[3]).slice(-3), ['frame parse error', stage, 'closed']);
  }
});

test('strict ASCII acknowledgments leave a UTF-8 lab presentation payload unchanged', async () => {
  const { client, socket, writes } = connection(peer('lab'));
  await client.connect();
  socket.receive(check + ready);
  const text = '{"title":"实验曲线","unit":"米/秒"}';
  const bytes = new TextEncoder().encode(text);
  await client.present(inkCastPresentationPacket(6, bytes.buffer));
  assert.equal(writes.length, 3);
  assert.equal(new DataView(writes[1]).getUint8(0), 6);
  assert.equal(new TextDecoder('utf-8', { fatal: true }).decode(writes[2]), text);
  client.close();
});

test('ArkTS transport checks the selected certificate before greeting and never opens a mixed-mode page session', async () => {
  assert.throws(() => connection(peer(), 'not ink'));
  assert.throws(() => connection({ ...peer(), sends: true }, 'ink'));
  for (const format of [0, 1, 2]) {
    const { client, socket, writes, results, events, invitation } = connection();
    const pem = inkCastCertificatePem(invitation);
    socket.getRemoteCertificate = async () => ({ encodingFormat: format, data: format === 0 ?
      certificate.slice(1) : new TextEncoder().encode(format === 1 ? pem.replace('AAEC', 'ABEC') : pem) });
    await client.connect();
    assert.deepEqual(socket.options.address, { address: invitation.address, port: invitation.port });
    assert.deepEqual(socket.options.secureOptions, { ca: pem, protocols: ['TLSv1.2', 'TLSv1.3'] });
    assert.equal(writes.length, 0);
    assert.deepEqual(results, [[false, null]]);
    assert.equal(events.size, 0);
    assert.equal(socket.closed, 1);
  }
});

test('A premature handshake, shutdown during validation and cancellation before approval disclose no page action', async () => {
  for (const stage of ['early', 'cancel', 'checking']) {
    const { client, socket, writes, results, events } = connection();
    socket.getRemoteCertificate = async () => {
      if (stage === 'early') socket.receive(check + ready);
      if (stage === 'cancel') client.close();
      return { encodingFormat: 0, data: certificate };
    };
    await client.connect();
    if (stage === 'checking') socket.receive(check);
    client.move(1);
    client.close();
    socket.receive(ready);
    await client.connect();
    assert.equal(writes.length, stage === 'checking' ? 1 : 0);
    assert.equal(events.size, 0);
    assert.deepEqual(results, [[false, null]]);
  }
});

test('A failed initial status write cannot revive the verification panel or leave a timeout behind', async t => {
  t.mock.timers.enable({ apis: ['setTimeout', 'Date'], now: 10_000 });
  const { client, socket, checks, writes, results, updates } = connection();
  await client.connect();
  socket.send = () => { throw new Error('Disconnected during ready'); };
  socket.receive(check + ready);
  t.mock.timers.tick(1800000);
  assert.deepEqual(results, [[false, null]]);
  assert.equal(socket.closed, 1);
  assert.equal(checks.length, 0);
  assert.equal(writes.length, 1);
  assert.equal(updates.length, 0);
});

test('Page cadence begins at ready and survives ticket expiry only while the ArkTS panel stays visible', async t => {
  t.mock.timers.enable({ apis: ['setTimeout', 'Date'], now: 10_000 });
  for (const encoding of [0, 1]) {
    const { client, socket, writes, checks, results, updates, events, invitation } = connection();
    const host = new InkCastForeground();
    host.setVisible(false); // ScanKit can hide the board before transfer.
    host.setVisible(true);
    host.bind(() => client.close());
    if (encoding === 1) socket.getRemoteCertificate = async () => ({ encodingFormat: 1,
      data: new TextEncoder().encode(inkCastCertificatePem(invitation)) });
    await client.connect();
    assert.deepEqual(writes, [inkCastGreeting(invitation)]);
    socket.receive(check);
    assert.deepEqual(checks, ['004567']);
    client.move(1);
    assert.equal(writes.length, 1);
    socket.receive(ready);
    assert.equal(writes.at(-1), query(0));
    socket.receive(state);
    t.mock.timers.tick(1500);
    assert.deepEqual(updates.at(-1), [{ index: 2, count: 3, busy: false }, true]);
    client.move(1);
    assert.equal(writes.at(-1), query(1));
    socket.receive(state);
    t.mock.timers.tick(12000);
    assert.equal(writes.at(-1), query(0));
    host.setVisible(false);
    host.setVisible(true);
    socket.receive(state);
    t.mock.timers.tick(1800000);
    assert.deepEqual(results, [[false, null]]);
    assert.equal(writes.length, 4);
    assert.equal(events.size, 0);
    assert.equal(socket.closed, 1);
  }
});

test('Outstanding page writes terminate on malformed replies, timeouts or socket failure without retries', async t => {
  t.mock.timers.enable({ apis: ['setTimeout', 'Date'], now: 10_000 });
  for (const failure of ['expired', 'nonAscii', 'bad', 'closed', 'async', 'sync', 'timeout']) {
    const { client, socket, writes, results, events } = connection();
    await client.connect();
    socket.receive(check);
    if (failure === 'expired') t.mock.timers.tick(1251);
    socket.receive(ready);
    if (failure === 'nonAscii') socket.receive('\uFEFF' + state);
    if (failure === 'bad') socket.receive('x'.repeat(257));
    if (failure === 'closed') events.get('close')();
    if (failure === 'async' || failure === 'sync') {
      socket.receive(state);
      t.mock.timers.tick(250);
      socket.send = () => {
        if (failure === 'sync') throw new Error('Disconnected');
        return Promise.reject(new Error('Disconnected'));
      };
      client.move(1);
      await Promise.resolve();
    }
    if (failure === 'timeout') t.mock.timers.tick(8000);
    assert.equal(socket.closed, 1, failure);
    t.mock.timers.tick(1800000);
    assert.equal(events.size, 0, failure);
    assert.deepEqual(results, [[false, null]], failure);
    assert.equal(writes.length, failure === 'expired' ? 1 : 2, failure);
  }
});

test('Ordinary ArkTS push and pull still use ink receipts and ignore page requests', async () => {
  const ink = '{"Version":1,"Action":"ink.insert","Strokes":[{"Color":4278190080,"Width":3,"Points":[[0,0,0.5,3,0]]}]}';
  const ack = '{"Version":2,"Type":"received"}\n';
  for (const mode of ['push', 'pull']) {
    const { client, socket, writes, results, updates } = connection(peer(mode), mode === 'push' ? ink : '');
    await client.connect();
    socket.receive(check);
    client.move(1);
    assert.equal(writes.length, 1);
    socket.receive(ready);
    await Promise.resolve();
    client.move(-1);
    socket.receive(mode === 'push' ? ack : ink + '\n');
    await Promise.resolve();
    assert.equal(writes.at(-1), mode === 'push' ? ink + '\n' : ack);
    assert.equal(writes.length, 2);
    assert.equal(results.length, 1);
    assert.equal(results[0][0], true);
    assert.equal(results[0][1]?.Action, mode === 'push' ? undefined : 'ink.insert');
    assert.equal(updates.length, 0);
  }
});
