import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import test from 'node:test';
import { LabSampleBuffer, LabSensorClock } from '../harmony/platform/src/main/ets/device/LabSamples.ts';
import { labSatellitesUsed, matchLabGnssFix, readLabGnssFix } from '../harmony/platform/src/main/ets/device/LabGnss.ts';
import { labAudioRate, labTonePcm } from '../harmony/platform/src/main/ets/device/LabAudioSignal.ts';
import { decodeLabChartMetadata, encodeLabChartMetadata, labBase64Size, labExportName, labImportName, labJavaScriptValue,
  labUtf8Length, readLabRequest, validLabDataset, validLabFrame }
  from '../harmony/entry/src/main/ets/pages/LabBridgeProtocol.ts';
import { InkCastProjectedFrames, inkCastPresentationPacket, validPresentationJpeg }
  from '../harmony/entry/src/main/ets/pages/InkCastPresentationWire.ts';
import { inkCastGreeting, parseInkCastInvitation } from '../harmony/entry/src/main/ets/pages/InkCastWire.ts';
import { loadAdapter } from './node/arkts-adapter.mjs';

const frame = JSON.parse(readFileSync(new URL('../shared/presentation/v1.json', import.meta.url), 'utf8')).example;

test('Harmony admits .phyphox files through the local bridge and bundles every offline experiment script', () => {
  assert.equal(labImportName('oscillator.phyphox'), 'oscillator.phyphox');
  assert.equal(labExportName('oscillator.PHYPHOX'), 'oscillator.PHYPHOX');
  assert.equal(labImportName('oscillator.phyphox.exe'), '');
  assert.equal(labImportName('oscillator.xml'), 'oscillator.xml');
  assert.equal(labExportName('oscillator.xml'), '');
  const longName = labImportName('🧪'.repeat(100) + '.phyphox');
  assert.ok(longName.endsWith('.phyphox'));
  assert.ok(Buffer.byteLength(longName) < 255);
  const panel = readFileSync(new URL('../harmony/entry/src/main/ets/pages/PhysicsLabPanel.ets', import.meta.url), 'utf8');
  const index = new URL('../harmony/entry/src/main/resources/rawfile/physics/index.html', import.meta.url);
  const scripts = [...readFileSync(index, 'utf8').matchAll(/<script[^>]*src="([^"]+)"/g)].map(match => match[1]);
  assert.ok(scripts.includes('format.js') && scripts.includes('analysis.js'));
  for (const script of scripts) {
    assert.ok(panel.includes(`['${script}', 'application/javascript']`));
    assert.ok(readFileSync(new URL(script, index), 'utf8').length > 0);
  }
});

test('sensor batches preserve a common boot-clock origin, discard stale runs, and remain bounded', () => {
  const buffer = new LabSampleBuffer();
  const boot = 45e9;
  buffer.start(4, boot, ['acceleration', 'gyro']);
  buffer.append(3, 'acceleration', boot + 20e6, [1, 2, 3]);
  buffer.append(4, 'acceleration', boot - 1, [1, 2, 3]);
  buffer.append(4, 'acceleration', boot + 10e6, [1, NaN, 3]);
  buffer.append(4, 'gyro', boot + 12e6, [3, 2, 1]);
  for (let i = 1; i <= 520; i++) buffer.append(4, 'acceleration', boot + i * 5e6, [1, 2, 3]);
  const [acceleration, gyro] = buffer.take();
  assert.equal(acceleration.rows.length, 512);
  assert.deepEqual(acceleration.rows[0], [0.045, 1, 2, 3]);
  assert.deepEqual(gyro.rows, [[0.012, 3, 2, 1]]);
  buffer.append(4, 'gyro', boot + 12e6, [0, 0, 0]);
  assert.deepEqual(buffer.take(), []);
  buffer.clear();
  buffer.append(4, 'gyro', boot + 20e6, [0, 0, 0]);
  assert.deepEqual(buffer.take(), []);
});

test('sensor clocks include active uptime and use monotonic receipt time for virtual devices with no timestamp', () => {
  const clock = new LabSensorClock();
  assert.equal(clock.convert(10.02e9, 100.021e9, 10.021e9, 100e9), 100.02e9);
  assert.equal(clock.convert(10.04e9, 100.041e9, 10.041e9, 100e9), 100.04e9);
  const microseconds = new LabSensorClock();
  assert.equal(microseconds.convert(100020000, 100.021e9, 10.021e9, 100e9), 100.02e9);
  const missing = new LabSensorClock();
  assert.equal(missing.convert(0, 100.021e9, 10.021e9, 100e9), 100.021e9);
  assert.equal(missing.convert(undefined, 100.041e9, 10.041e9, 100e9), 100.041e9);
});

test('magnetometer details stay aligned with accepted rows after overflow and do not leak across runs', () => {
  const buffer = new LabSampleBuffer();
  const boot = 45e9;
  buffer.start(4, boot, ['magnetic', 'gyro']);
  for (let i = 1; i <= 516; i++) {
    buffer.append(4, 'magnetic', boot + i * 1e7, [i, 2, 3], i % 2 === 0 ? { accuracy: 3 } : undefined);
  }
  buffer.append(3, 'magnetic', boot + 6e9, [1, 2, 3], { accuracy: 0 });
  buffer.append(4, 'magnetic', boot + 6e9, [1, NaN, 3], { accuracy: -1 });
  buffer.append(4, 'gyro', boot + 6e9, [1, 2, 3]);
  const [magnetic, gyro] = buffer.take();
  assert.equal(magnetic.rows.length, 512);
  assert.equal(magnetic.details.length, 512);
  assert.equal(magnetic.rows[0][1], 5);
  magnetic.rows.forEach((row, i) => assert.deepEqual(magnetic.details[i], row[1] % 2 === 0 ? { accuracy: 3 } : {}));
  assert.equal(gyro.details, undefined);
  buffer.start(5, boot, ['magnetic']);
  buffer.append(5, 'magnetic', boot + 1e7, [1, 2, 3]);
  assert.equal(buffer.take()[0].details, undefined);
});

function labGga(payload) {
  return '$' + payload + '*' + [...payload].reduce((checksum, char) => checksum ^ char.charCodeAt(0), 0)
    .toString(16).padStart(2, '0');
}

const ggaFix = 'GNGGA,120000.25,1220.7000,N,04540.2000,W,1,8,1.2,405.00,M,-24.25,M,,';
const fixTime = Date.UTC(2030, 0, 1, 12, 0, 0, 250);

test('GGA supplements a matching valid fix with distinct known altitude datums and an actual satellite count', () => {
  const fix = readLabGnssFix(labGga(ggaFix));
  assert.deepEqual(fix.details, { z: 405, zwgs84: 380.75, satellites: 8 });
  assert.equal(matchLabGnssFix(fix, fixTime, 12.345, -45.67), true);
  assert.equal(matchLabGnssFix(fix, fixTime + 700, 12.345, -45.67), false);
  assert.equal(matchLabGnssFix(fix, fixTime, 12.345, 45.67), false);
  assert.equal(readLabGnssFix(labGga(ggaFix).replace('405.00', '405.01')), null);
  assert.equal(readLabGnssFix(labGga(ggaFix.replace(',W,1,8,', ',W,0,8,'))), null);
  assert.equal(readLabGnssFix(labGga(ggaFix.replace('1220.7000', '1260.0000'))), null);
  const missingSeparation = readLabGnssFix(labGga(ggaFix.replace('-24.25,M', ',')));
  assert.deepEqual(missingSeparation.details, { z: 405, satellites: 8 });
  assert.equal(labSatellitesUsed(3, [4, 5, 2], 4), 2);
  assert.equal(labSatellitesUsed(3, [4, 2], 4), undefined);
  assert.equal(labSatellitesUsed(2, [4, -1], 4), undefined);
});

test('Harmony GPS subscribes to native detail streams only with precise permission and drops pending samples on stop', async () => {
  const events = new Map();
  const preciseFix = { latitude: 12.345, longitude: -45.67, altitude: 512, speed: 3, accuracy: 5,
    altitudeAccuracy: 9, direction: 360, timeStamp: fixTime, sourceType: 1 };
  const boot = 45e9;
  let arrival = boot + 1e9;
  globalThis.inkLabLocationFake = {
    dateTime: { TimeType: { STARTUP: 1 }, getUptime: () => arrival },
    manager: { LocationRequestScenario: { TRAJECTORY_TRACKING: 1 }, LocationSourceType: { GNSS: 1, RTK: 4 },
      SatelliteAdditionalInfo: { SATELLITES_ADDITIONAL_INFO_USED_IN_FIX: 4 },
      on(name, ...args) { events.set(name, args.at(-1)); },
      off(name, callback) { assert.equal(events.get(name), callback); events.delete(name); } }
  };
  const { LabLocation } = await loadAdapter(new URL('../harmony/platform/src/main/ets/device/LabLocation.ets', import.meta.url), {
    '@kit.BasicServicesKit': 'export const systemDateTime = globalThis.inkLabLocationFake.dateTime;',
    '@kit.LocationKit': 'export const geoLocationManager = globalThis.inkLabLocationFake.manager;'
  });
  const receiver = new LabLocation();
  const sent = [];
  const publish = batch => sent.push(batch);
  receiver.start(1, boot, publish, () => assert.fail('unexpected error'), false);
  assert.deepEqual([...events.keys()], ['locationChange', 'locationError']);
  events.get('locationChange')(preciseFix);
  assert.deepEqual(sent[0].details, [{ status: 1 }]);
  receiver.stop();
  assert.equal(events.size, 0);

  receiver.start(2, boot, publish, () => assert.fail('unexpected error'), true);
  events.get('satelliteStatusChange')({ satellitesNumber: 3, satelliteAdditionalInfo: [4, 5, 1] });
  events.get('locationChange')(preciseFix);
  assert.equal(sent.length, 1);
  events.get('nmeaMessage')(labGga(ggaFix));
  await new Promise(resolve => setTimeout(resolve, 270));
  assert.deepEqual(sent[1].rows, [[1, preciseFix.latitude, preciseFix.longitude, 512, 3, 5]]);
  assert.deepEqual(sent[1].details, [{ status: 1, z: 405, zwgs84: 380.75, satellites: 8, dir: 0, zAccuracy: 9 }]);
  const delayed = events.get('locationChange');
  arrival += 1e9;
  delayed({ ...preciseFix, timeStamp: fixTime + 1000 });
  receiver.stop();
  delayed({ ...preciseFix, timeStamp: fixTime + 1000 });
  await new Promise(resolve => setTimeout(resolve, 270));
  assert.equal(sent.length, 2);
  assert.equal(events.size, 0);
});

test('Harmony applies source-specific sensor intervals and preserves calibrated and raw magnetic accuracy', async () => {
  const ids = { ACCELEROMETER: 1, GYROSCOPE: 2, MAGNETIC_FIELD: 5, MAGNETIC_FIELD_UNCALIBRATED: 261 };
  const timestamps = { STARTUP: 1, ACTIVE: 2 };
  let available = [ids.MAGNETIC_FIELD];
  let time = 45e9;
  const subscriptions = new Map();
  globalThis.inkLabMotionFake = {
    dateTime: { TimeType: timestamps, getUptime: () => time },
    sensor: {
      SensorId: ids, SensorAccuracy: { ACCURACY_UNRELIABLE: 0, ACCURACY_LOW: 1, ACCURACY_MEDIUM: 2, ACCURACY_HIGH: 3 },
      getSensorListSync: () => available.map(sensorId => ({ sensorId })),
      on(id, callback, options) {
        if (!available.includes(id)) throw new Error('Unavailable');
        subscriptions.set(id, { callback, options });
      },
      off(id, callback) {
        assert.equal(callback, subscriptions.get(id).callback);
        subscriptions.delete(id);
      }
    }
  };
  const { LabMotion } = await loadAdapter(new URL('../harmony/platform/src/main/ets/device/LabMotion.ets', import.meta.url), {
    '@kit.BasicServicesKit': 'export const systemDateTime = globalThis.inkLabMotionFake.dateTime;',
    '@kit.SensorServiceKit': 'export const sensor = globalThis.inkLabMotionFake.sensor;'
  });
  const sensor = new LabMotion();
  const sample = accuracy => {
    time += 1e7;
    subscriptions.get(available[0]).callback({ timestamp: time, x: 1, y: 2, z: 3, accuracy, biasX: 4 });
  };
  try {
    for (const [run, id, accuracies, expected] of [
      [1, ids.MAGNETIC_FIELD, [0, 1, 2, 3, undefined], [{ accuracy: -1 }, { accuracy: 1 }, { accuracy: 2 }, { accuracy: 3 }, {}]],
      [2, ids.MAGNETIC_FIELD_UNCALIBRATED, [3], [{ accuracy: 0 }]]
    ]) {
      available = [id];
      assert.deepEqual(sensor.available(), ['magnetic']);
      const batch = new Promise(resolve => sensor.start(run, ['magnetic'], 50, resolve, time));
      for (const accuracy of accuracies) sample(accuracy);
      const result = await batch;
      assert.equal(result.run, run);
      assert.deepEqual(result.details, expected);
      result.rows.forEach(row => assert.deepEqual(row.slice(1), [1, 2, 3]));
      sensor.stop();
    }
    available = [ids.ACCELEROMETER, ids.GYROSCOPE];
    const requested = ['gyro', 'acceleration'];
    sensor.start(3, requested, 200, () => {}, time, [1, 200]);
    assert.equal(subscriptions.get(ids.GYROSCOPE).options.interval, 1_000_000_000);
    assert.equal(subscriptions.get(ids.ACCELEROMETER).options.interval, 5_000_000);
    sensor.stop();
    assert.equal(subscriptions.size, 0);
    sensor.start(4, requested, 25, () => {}, time);
    assert.equal(subscriptions.get(ids.GYROSCOPE).options.interval, 40_000_000);
    assert.equal(subscriptions.get(ids.ACCELEROMETER).options.interval, 40_000_000);
  } finally { sensor.stop(); }
  assert.equal(subscriptions.size, 0);
});

test('Harmony start requests validate positional rates and exclude specialized capture sources', () => {
  const start = { type: 'start', run: 3, sources: ['gyro', 'acceleration'], rate: 200 };
  const parse = value => readLabRequest(JSON.stringify(value));
  assert.deepEqual(parse(start), start);
  assert.deepEqual(parse({ ...start, sourceRates: [200, 1] })?.sourceRates, [200, 1]);
  for (const rates of [null, false, '200', { 0: 200, 1: 1, length: 2 }, [], [200], [200, 1, 1],
    [null, 200], [true, 200], ['1', 200], [1.5, 200], [0, 200], [-1, 200], [201, 200], [1, 199]]) {
    assert.equal(parse({ ...start, sourceRates: rates }), null);
  }
  for (const source of ['audio', 'camera', 'depth', 'spectroscopy', 'bluetooth', 'location', 'unknown']) {
    const event = { type: 'start', run: 3, sources: [source], rate: 1, sourceRates: [1] };
    if (source === 'bluetooth') event.bleMetric = 'temperature';
    assert.equal(parse(event), null, source);
  }
  assert.equal(parse({ type: 'stop', run: 3, sourceRates: [1] }), null);
  assert.equal(parse({ ...start, sources: ['gyro', 'location'], sourceRates: [200, 25] }), null);
  assert.deepEqual(parse({ type: 'start', run: 3, sources: ['steps'], rate: 1, sourceRates: [1] })?.sourceRates, [1]);
});

test('Harmony rejects invalid source rates before requesting a sensor permission', async () => {
  const code = readFileSync(new URL('../harmony/entry/src/main/ets/pages/PhysicsLabPanel.ets', import.meta.url), 'utf8');
  const methods = ['handle', 'startRun'].map(name => {
    const start = code.indexOf('  private async ' + name + '(');
    return code.slice(start, code.indexOf('\n  }', start) + 4);
  });
  const calls = [];
  const deps = { readLabRequest, labBluetoothMetric: () => null, t: key => key,
    abilityAccessCtrl: { createAtManager: () => ({ requestPermissionsFromUser: async (_context, permissions) => {
      calls.push(['permission', ...permissions]); return { authResults: [0] };
    } }) }, systemDateTime: { TimeType: { STARTUP: 1 }, getUptime: () => 51000 } };
  const body = stripTypeScriptTypes('class Panel {\n' + methods.join('\n') + '\n}', { mode: 'transform' });
  const Panel = new Function(...Object.keys(deps), body + '\nreturn Panel;')(...Object.values(deps));
  const panel = Object.assign(new Panel(), { ready: true, visible: true, inBackground: false, generation: 1, run: 0,
    shareGrant: null, sources: ['steps', 'gyro'], getUIContext: () => ({ getHostContext: () => ({}) }),
    error: key => calls.push(['error', key]), stopRun() { this.run = 0; this.generation++; },
    motion: { start(run, sources, rate, _publish, boot, rates) { calls.push(['capture', run, sources, rate, boot, rates]); } } });
  const event = { type: 'start', run: 4, sources: ['steps', 'gyro'], rate: 20 };
  await panel.handle(JSON.stringify({ ...event, sourceRates: [true, 20] }));
  assert.deepEqual(calls.splice(0), [['error', 'app.presentation.invalid']]);
  await panel.handle(JSON.stringify({ ...event, sourceRates: [1, 20] }));
  assert.deepEqual(calls, [['permission', 'ohos.permission.ACTIVITY_MOTION'],
    ['capture', 4, ['steps', 'gyro'], 20, 51000, [1, 20]]]);
});

test('lab contracts reject unexpected frame fields, malformed image payloads, and invalid destinations', () => {
  assert.equal(validLabFrame(frame), true);
  assert.equal(validLabFrame({ ...frame, destination: 'other-device' }), false);
  assert.equal(validLabFrame({ ...frame, xName: 'Time\u202e' }), false);
  assert.equal(validLabFrame({ ...frame, x: [0] }), false);
  assert.equal(validLabFrame({ ...frame, channels: [...frame.channels, { name: 'Z', unit: '', values: [0, 1, 2, Infinity] }] }), false);
  assert.equal(readLabRequest(JSON.stringify({ type: 'share', enabled: true, target: 'screen', frame })), null);
  assert.equal(readLabRequest(JSON.stringify({ type: 'insert', png: 'data:image/png;base64,iVBORw0KGgo=', frame })), null);
  assert.equal(readLabRequest(JSON.stringify({ type: 'start', run: 3, sources: ['gyro', 'gyro'], rate: 50 })), null);
  assert.equal(readLabRequest(JSON.stringify({ type: 'start', run: 3, sources: ['gyro'], rate: 50 }))?.run, 3);
  assert.equal(labBase64Size('ZA=='), 1);
  assert.equal(labBase64Size('Z===') === -1, true);
  assert.equal(labExportName('../../demo.csv'), '');
  assert.equal(labExportName('trial:1.csv'), 'trial_1.csv');
  const value = { name: '</script>\u2028next' };
  assert.match(labJavaScriptValue(value), /\\u003c\/script>\\u2028/);
  assert.deepEqual(JSON.parse(labJavaScriptValue(value)), value);
});

test('a physics chart round-trips the full local dataset independently of the shared preview', () => {
  const points = Array.from({ length: 801 }, (_value, index) => index / 100);
  const dataset = { ...frame, title: '加速度 🧪', x: points, channels: frame.channels.map(channel => ({
    ...channel, values: points.map(Math.sin)
  })) };
  const request = { type: 'insert', frame, dataset, png: 'iVBORw0KGgo=' };
  assert.equal(validLabFrame(dataset), false);
  assert.equal(validLabDataset(dataset), true);
  assert.equal(labUtf8Length(JSON.stringify(dataset)), Buffer.byteLength(JSON.stringify(dataset)));
  assert.deepEqual(readLabRequest(JSON.stringify(request))?.dataset, dataset);
  assert.equal(readLabRequest(JSON.stringify({ type: 'share', enabled: true, target: 'lab', frame, dataset })), null);
  assert.equal(readLabRequest(JSON.stringify({ type: 'frame', frame, dataset })), null);
  assert.deepEqual(decodeLabChartMetadata(encodeLabChartMetadata(frame)), { frame });
  assert.deepEqual(decodeLabChartMetadata(encodeLabChartMetadata(frame, dataset)), { frame, dataset });
  assert.equal(readLabRequest(JSON.stringify({ ...request, dataset: { ...dataset, x: [1] } })), null);
});

test('the local dataset enforces both the count and UTF-8 size without relaxing the wire format', () => {
  const dataset = { ...frame, x: new Array(65536).fill(0), channels: [{ name: 'a', unit: '', values: new Array(65536).fill(0) }] };
  assert.equal(validLabDataset(dataset), true);
  const tooMany = { ...dataset, x: dataset.x.concat([0]), channels: [
    { ...dataset.channels[0], values: dataset.channels[0].values.concat([0]) }
  ] };
  assert.equal(validLabDataset(tooMany), false);
  const precise = new Array(65536).fill(3.33757624398635e-7);
  const tooLarge = { ...dataset, x: precise, channels: Array.from({ length: 6 }, (_value, i) => ({
    name: `channel ${i}`, unit: '', values: precise
  })) };
  assert.equal(validLabDataset(tooLarge), false);
  assert.equal(encodeLabChartMetadata(frame, tooLarge), '');
  assert.equal(decodeLabChartMetadata('inkcanvas.physics.v2:' + JSON.stringify({ frame, dataset: tooMany })), null);
});

test('acoustic calibration signal enforces sample rate, duration, amplitude, and faded boundaries', () => {
  assert.equal(labAudioRate(16500), 16000);
  const wave = new Int16Array(labTonePcm(440, 880, 0.1, 0.1));
  assert.equal(wave.length, 4800);
  assert.equal(wave[0], 0);
  assert.equal(wave.at(-1), 0);
  assert.ok(wave.some(value => Math.abs(value) >= 2000));
  assert.ok(wave.every(value => Math.abs(value) <= 3277));
  assert.equal(labTonePcm(440, 880, 9, 0.1).byteLength, 0);
  assert.equal(labTonePcm(440, 880, 1, 1).byteLength, 0);
});

test('new InkCast invitation modes remain explicit in the authenticated greeting', () => {
  const now = 499000;
  for (const mode of ['screen', 'project', 'lab']) {
    const invitation = parseInkCastInvitation(`INKCAST2|${mode}|192.168.1.10|2048|${now + 120000}|${'a'.repeat(32)}|${'b'.repeat(256)}`, now);
    assert.equal(invitation.presentation, mode);
    assert.equal(JSON.parse(inkCastGreeting(invitation)).Mode, mode);
    assert.equal(invitation.sends, false);
  }
});

test('projected screen frames accept fragmented TLS reads and reject unacknowledged or oversized frames', () => {
  const hello = Buffer.from('{"Version":2,"Type":"check","Number":"123456"}\n{"Version":2,"Type":"ready"}\n');
  const jpeg = Uint8Array.of(255, 216, 255, 192, 0, 8, 8, 1, 224, 2, 128, 1, 255, 217);
  assert.equal(validPresentationJpeg(jpeg), true);
  const tooWide = jpeg.slice(); tooWide[9] = 0x20;
  assert.equal(validPresentationJpeg(tooWide), false);
  assert.throws(() => inkCastPresentationPacket(5, tooWide.buffer));
  const { header, bytes } = inkCastPresentationPacket(5, jpeg.buffer);
  const body = Buffer.concat([Buffer.from(header), Buffer.from(bytes)]);
  const wire = Buffer.concat([hello, body]);
  const reader = new InkCastProjectedFrames();
  let received;
  for (let offset = 0; offset < wire.length; offset += 3) {
    const value = reader.accept(wire.subarray(offset, offset + 3));
    if (value !== null) received = new Uint8Array(value);
  }
  assert.equal(reader.number, '123456');
  assert.equal(reader.ready, true);
  assert.deepEqual(received, jpeg);
  assert.throws(() => reader.accept(body));
  reader.acknowledge();
  assert.deepEqual(new Uint8Array(reader.accept(body)), jpeg);
});
