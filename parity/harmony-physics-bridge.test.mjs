import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { LabSampleBuffer, LabSensorClock } from '../harmony/platform/src/main/ets/device/LabSamples.ts';
import { labAudioRate, labTonePcm } from '../harmony/platform/src/main/ets/device/LabAudioSignal.ts';
import { decodeLabChartMetadata, encodeLabChartMetadata, labBase64Size, labExportName, labImportName, labJavaScriptValue,
  labUtf8Length, readLabRequest, validLabDataset, validLabFrame }
  from '../harmony/entry/src/main/ets/pages/LabBridgeProtocol.ts';
import { InkCastProjectedFrames, inkCastPresentationPacket, validPresentationJpeg }
  from '../harmony/entry/src/main/ets/pages/InkCastPresentationWire.ts';
import { inkCastGreeting, parseInkCastInvitation } from '../harmony/entry/src/main/ets/pages/InkCastWire.ts';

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
