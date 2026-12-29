import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import test from 'node:test';
import { loadAdapter } from './node/arkts-adapter.mjs';
import { readLabRequest } from '../harmony/entry/src/main/ets/pages/LabBridgeProtocol.ts';
import { LAB_BLUETOOTH_SERVICE, LabBluetoothMetric, labBluetoothCharacteristic, labBluetoothMetric,
  labBluetoothSamples, labBluetoothValue } from '../harmony/entry/src/main/ets/pages/LabBluetoothSample.ts';
import { LabBluetoothSession } from '../harmony/entry/src/main/ets/pages/LabBluetoothSession.ts';

const fixture = JSON.parse(readFileSync(new URL('../shared/physics/ble-environment.json', import.meta.url), 'utf8'));
const bytes = hex => Uint8Array.from(Buffer.from(hex, 'hex')).buffer;
const temperature = LabBluetoothMetric.Temperature;

test('Harmony BLE uses the assigned environmental UUIDs and shared numeric validity vectors', () => {
  assert.equal(LAB_BLUETOOTH_SERVICE.slice(4, 8), fixture.service);
  for (const metric of fixture.metrics) {
    const normalized = labBluetoothMetric(metric.id);
    assert.equal(normalized, metric.id);
    assert.equal(labBluetoothCharacteristic(normalized).slice(4, 8), metric.characteristic);
    for (const sample of metric.samples) {
      assert.equal(labBluetoothValue(normalized, bytes(sample.hex)), sample.value, `${metric.id}/${sample.hex}`);
    }
  }
  assert.equal(labBluetoothValue(temperature, null), null);
  assert.equal(labBluetoothValue(temperature, new Uint8Array([0xca, 8])), null);
  assert.deepEqual(labBluetoothSamples(7, temperature, 1.5, 22.5),
    { type: 'samples', run: 7, source: 'bluetooth', bleMetric: 'temperature', rows: [[1.5, 22.5]] });
});

test('Harmony BLE bridge admits only a single fixed metric with the exact one-hertz request shape', () => {
  const start = { type: 'start', run: 7, sources: ['bluetooth'], rate: 1, bleMetric: 'temperature' };
  const parse = value => readLabRequest(JSON.stringify(value));
  for (const { id } of fixture.metrics) assert.deepEqual(parse({ ...start, bleMetric: id }), { ...start, bleMetric: id });
  for (const extra of [{ run: 0 }, { run: 3.5 }, { rate: 2 }, { sources: ['audio', 'bluetooth'] },
    { sources: ['bluetooth', 'bluetooth'] }, { bleMetric: '2a6e' }, { bleMetric: null }, { bleMetric: undefined },
    { type: 'stop' }, { sources: ['location'] }, { service: '181a' }, { address: 'test' },
    { characteristic: '2a6e' }, { uuid: '2a6e' }, { device: 'test' }, { action: 'connect' }]) {
    assert.equal(parse({ ...start, ...extra }), null);
  }
  assert.ok(parse({ type: 'start', run: 8, sources: ['location'], rate: 1 }));
});

class Clock {
  time = 0;
  next = 0;
  tasks = new Map();
  now() { return this.time; }
  after(cb, delay) {
    const id = ++this.next;
    this.tasks.set(id, { cb, at: this.time + delay });
    return id;
  }
  cancel(timer) { this.tasks.delete(timer); }
  async advance(target) {
    for (;;) {
      const next = [...this.tasks].sort(([, a], [, b]) => a.at - b.at)[0];
      if (!next || next[1].at > target) break;
      const [id, { at, cb }] = next;
      this.tasks.delete(id);
      this.time = at;
      cb();
      await settle();
    }
    this.time = target;
  }
}

const settle = () => new Promise(resolve => setImmediate(resolve));
const deferred = () => {
  let resolve;
  const promise = new Promise(done => { resolve = done; });
  return { promise, resolve };
};

class Link {
  constructor(clock, value = bytes('ca08')) { this.clock = clock; this.value = value; }
  granted = true;
  supported = true;
  closes = 0;
  connections = 0;
  reads = [];
  getMetrics = [];
  allowed() { return this.granted; }
  connect(ready, disconnected) {
    this.ready = ready;
    this.disconnected = disconnected;
    this.connections++;
  }
  async prepare(metric) { this.getMetrics.push(metric); return this.supported; }
  async read() { this.reads.push(this.clock.now()); return this.value; }
  close() { this.closes++; }
}

test('Harmony BLE sends at most one read per second and drops late replies from an older run', async () => {
  const clock = new Clock();
  const session = new LabBluetoothSession(clock);
  const slow = deferred();
  const first = new Link(clock, slow.promise);
  const received = [];
  let stopped = 0;
  const sample = (time, value) => received.push([time, value]);
  const stop = () => stopped++;
  session.start(first, temperature, sample, stop);
  assert.deepEqual(first.reads, []);
  first.ready();
  first.ready();
  await settle();
  await clock.advance(3500);
  assert.deepEqual(first.getMetrics, [temperature]);
  assert.deepEqual(first.reads, [0]);
  const second = new Link(clock);
  session.start(second, temperature, sample, stop);
  assert.equal(first.closes, 1);
  second.ready();
  session.stopLink(first);
  first.disconnected();
  slow.resolve(bytes('0100'));
  await settle();
  assert.deepEqual(received, [[0, 22.5]]);
  await clock.advance(6600);
  assert.deepEqual(second.reads, [3500, 4500, 5500, 6500]);
  assert.deepEqual(received, [[0, 22.5], [1, 22.5], [2, 22.5], [3, 22.5]]);
  second.disconnected();
  assert.equal(stopped, 1);
  assert.equal(second.closes, 1);
  assert.equal(clock.tasks.size, 0);
});

test('Harmony BLE closes on connection, discovery and invalid-sample timeouts and permission loss', async () => {
  const clock = new Clock();
  const session = new LabBluetoothSession(clock);
  const sample = () => assert.fail('invalid or revoked sample delivered');
  let stopped = 0;
  const stop = () => stopped++;
  const ungranted = new Link(clock);
  ungranted.granted = false;
  session.start(ungranted, temperature, sample, stop);
  assert.equal(ungranted.connections, 0);
  assert.equal(stopped, 1);
  const opening = new Link(clock);
  session.start(opening, temperature, sample, stop);
  await clock.advance(12000);
  opening.ready();
  assert.equal(opening.closes, 1);
  assert.equal(stopped, 2);
  const unsupported = new Link(clock);
  unsupported.supported = false;
  session.start(unsupported, temperature, sample, stop);
  unsupported.ready();
  await settle();
  assert.equal(unsupported.closes, 1);
  assert.deepEqual(unsupported.reads, []);
  const invalid = new Link(clock, bytes('0080'));
  session.start(invalid, temperature, sample, stop);
  invalid.ready();
  await settle();
  await clock.advance(24000);
  assert.equal(invalid.closes, 1);
  assert.equal(invalid.reads.length, 12);
  const reply = deferred();
  const revoked = new Link(clock, reply.promise);
  session.start(revoked, temperature, sample, stop);
  revoked.ready();
  await settle();
  revoked.granted = false;
  reply.resolve(bytes('ca08'));
  await settle();
  assert.equal(revoked.closes, 1);
  assert.equal(stopped, 5);
  assert.equal(clock.tasks.size, 0);
});

test('Harmony BLE stops sharing and the native link when leaving a pending or running experiment', async () => {
  const panel = readFileSync(new URL('../harmony/entry/src/main/ets/pages/PhysicsLabPanel.ets', import.meta.url), 'utf8');
  const methods = ['visibilityChanged', 'stopRun', 'back', 'endBluetooth', 'sendBluetoothSample'].map(name => {
    const start = panel.indexOf(`  private ${name}(`);
    const end = panel.indexOf('\n  }', start) + 4;
    return panel.slice(start, end);
  }).join('\n');
  const Host = new Function('labBluetoothSamples', `${stripTypeScriptTypes(`class Host {\n${methods}\n}`)}\nreturn Host`)(labBluetoothSamples);
  const messages = [];
  const closed = [];
  const host = Object.assign(new Host(), {
    bluetoothOpen: true, visible: true, inBackground: false, bluetoothMetric: temperature,
    generation: 9, run: 7, toneVersion: 0, captureSources: ['bluetooth'], shareGrant: { sources: ['bluetooth'] },
    bluetoothSession: { stop: () => closed.push('BLE') }, motion: { stop() {} }, location: { stop() {} },
    audio: { stopCapture() {}, stopTone() {} }, send: text => messages.push(JSON.parse(text)),
    stopSharing() { if (this.shareGrant) closed.push('LAN'); this.shareGrant = null; }
  });
  host.back();
  host.sendBluetoothSample(9, 0, 22.5);
  assert.deepEqual(closed, ['BLE', 'LAN']);
  assert.deepEqual(messages, [{ type: 'stopped', source: 'bluetooth', run: 7 }]);
  Object.assign(host, { bluetoothOpen: true, inBackground: true, run: 8, shareGrant: { sources: ['bluetooth'] } });
  host.visibilityChanged();
  host.visibilityChanged();
  assert.deepEqual(closed, ['BLE', 'LAN', 'LAN', 'BLE']);
  assert.deepEqual(messages.filter(message => message.type === 'stopped'),
    [{ type: 'stopped', source: 'bluetooth', run: 7 }, { type: 'stopped', source: 'bluetooth', run: 8 }]);
});

test('Harmony BLE waiting controls disappear at the first reading while the native lifecycle stays active', () => {
  const view = readFileSync(new URL('../harmony/entry/src/main/ets/pages/LabBluetoothPreview.ets', import.meta.url), 'utf8');
  assert.match(view, /this\.receiving = true;\s*this\.onSample\(seconds, value\)/);
  assert.match(view, /else if \(!this\.receiving\) \{\s*Stack\(\{ alignContent: Alignment\.BottomEnd \}\)/);
  const appear = view.slice(view.indexOf('  aboutToAppear('), view.indexOf('  aboutToDisappear('));
  assert.doesNotMatch(appear, /chooseDevices\(|select\(|requestPermissionsFromUser\(|labPairedSensors\(/);
});

test('Harmony BLE ignores discovery and read replies after GATT connection state notification is lost', async () => {
  const clock = new Clock();
  const session = new LabBluetoothSession(clock);
  const sample = () => assert.fail('expired GATT request delivered');
  let stopped = 0;
  const stop = () => stopped++;
  const discovery = deferred();
  const pending = new Link(clock);
  pending.prepare = () => discovery.promise;
  session.start(pending, temperature, sample, stop);
  pending.ready();
  await clock.advance(12000);
  discovery.resolve(true);
  await settle();
  assert.deepEqual(pending.reads, []);
  assert.equal(pending.closes, 1);
  const reply = deferred();
  const reading = new Link(clock, reply.promise);
  session.start(reading, temperature, sample, stop);
  reading.ready();
  await settle();
  await clock.advance(24000);
  reply.resolve(bytes('ca08'));
  await settle();
  assert.deepEqual(reading.reads, [12000]);
  assert.equal(reading.closes, 1);
  assert.equal(stopped, 2);
});

test('Harmony BLE adapter uses a paired-list-only chooser and reads only the selected environmental characteristic', async () => {
  const priorCanIUse = globalThis.canIUse;
  const priorMocks = globalThis.harmonyBluetoothFixtures;
  const context = { applicationInfo: { accessTokenId: 1 } };
  const address = '02:00:00:00:00:01';
  const target = { serviceUuid: '181A', characteristicUuid: '2A6E', properties: { read: true } };
  const humidity = { ...target, characteristicUuid: '2A6F' };
  const otherService = { ...target, serviceUuid: '1234' };
  const state = { granted: true, bonded: true, enabled: true, actions: [], listeners: new Map(), services: [] };
  globalThis.canIUse = () => true;
  globalThis.harmonyBluetoothFixtures = state;
  try {
    const native = await loadAdapter(new URL('../harmony/entry/src/main/ets/pages/LabBluetoothNative.ets', import.meta.url), {
      '@kit.AbilityKit': `const s = globalThis.harmonyBluetoothFixtures;
        export const abilityAccessCtrl = { GrantStatus: { PERMISSION_GRANTED: 0 },
          createAtManager: () => ({ checkAccessTokenSync: () => s.granted ? 0 : -1 }) };
        export const common = {}, Permissions = {};`,
      '@kit.ConnectivityKit': `const s = globalThis.harmonyBluetoothFixtures;
        const on = (type, callback) => s.listeners.set(type, callback);
        const off = (type, callback) => { if (s.listeners.get(type) === callback) s.listeners.delete(type); };
        export const constant = { ProfileConnectionState: { STATE_CONNECTED: 2, STATE_DISCONNECTED: 0, STATE_DISCONNECTING: 3 } };
        export const access = { BluetoothState: { STATE_ON: 2 }, getState: () => s.enabled ? 2 : 0, on, off };
        export const connection = { BondState: { BOND_STATE_BONDED: 2 }, BluetoothTransport: { TRANSPORT_LE: 1, TRANSPORT_DUAL: 2 }, on, off,
          getPairedDevices: () => { s.actions.push('list'); return ['${address}', '${address}', '02:00:00:00:00:02', 'unpaired']; },
          getRemoteDeviceTransport: id => id === '${address}' ? 1 : 0,
          getPairState: () => s.bonded ? 2 : 0, getRemoteDeviceName: () => '\\u0001Sensor\\u202e' };
        export const ble = { createGattClientDevice: address => {
          s.actions.push(['client', address]);
          return { on, off, connect: () => s.actions.push('connect'), disconnect: () => s.actions.push('disconnect'),
            close: () => s.actions.push('close'), getServices: async () => s.services,
            readCharacteristicValue: async request => { s.actions.push(['read', request]); return s.reply; } };
        } };`
    });
    assert.ok(native.labBluetoothAvailable());
    assert.deepEqual(state.actions, []);
    state.granted = false;
    assert.ok(native.labBluetoothAvailable());
    assert.deepEqual(native.labPairedSensors(context), []);
    assert.deepEqual(state.actions, []);
    state.granted = true;
    assert.deepEqual(native.labPairedSensors(context), [{ address, label: 'Sensor' }]);
    const link = new native.LabNativeBluetoothLink(address, context);
    const classic = new native.LabNativeBluetoothLink('02:00:00:00:00:02', context);
    assert.throws(() => classic.connect(() => {}, () => {}));
    assert.deepEqual(state.actions, ['list']);
    let connected = 0;
    let ended = 0;
    link.connect(() => connected++, () => ended++);
    const notify = state.listeners.get('BLEConnectionStateChange');
    notify({ deviceId: '02:00:00:00:00:03', state: 2 });
    notify({ deviceId: address, state: 2 });
    assert.equal(connected, 1);
    state.services = [{ serviceUuid: '1234', characteristics: [otherService] },
      { serviceUuid: '181A', characteristics: [humidity, { ...target, properties: { read: false } }] }];
    assert.equal(await link.prepare(temperature), false);
    assert.equal(await link.read(), null);
    state.services[1].characteristics = [target, target];
    assert.equal(await link.prepare(temperature), false);
    state.services[1].characteristics = [target, humidity];
    assert.equal(await link.prepare(temperature), true);
    state.reply = { ...humidity, characteristicValue: bytes('ca08') };
    assert.equal(await link.read(), null);
    state.reply = { ...target, characteristicValue: bytes('ca08') };
    assert.equal(labBluetoothValue(temperature, await link.read()), 22.5);
    state.listeners.get('bondStateChange')({ deviceId: address, state: 0 });
    assert.equal(ended, 1);
    link.close();
    assert.equal(state.listeners.size, 0);
    assert.deepEqual(state.actions, ['list', ['client', address], 'connect', ['read', target], ['read', target], 'disconnect', 'close']);
    state.enabled = false;
    assert.equal(native.labBluetoothAvailable(), false);
    assert.deepEqual(native.labPairedSensors(context), []);
  } finally {
    globalThis.canIUse = priorCanIUse;
    globalThis.harmonyBluetoothFixtures = priorMocks;
  }
});
