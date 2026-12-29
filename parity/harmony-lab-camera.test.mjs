import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import test from 'node:test';
import { labCameraRegion, measureLabCameraBgra, measureLabCameraYuv } from
  '../harmony/entry/src/main/ets/pages/LabCameraSample.ts';
import { readLabRequest } from '../harmony/entry/src/main/ets/pages/LabBridgeProtocol.ts';
import { loadAdapter } from './node/arkts-adapter.mjs';

function fixtureMethod(page, name) {
  const source = readFileSync(new URL(`../harmony/entry/src/main/ets/pages/${page}.ets`, import.meta.url), 'utf8');
  const method = source.match(new RegExp(`^  private (?:async )?${name}\\([^]*?^  }`, 'm'))?.[0];
  assert.ok(method, `Missing native method ${name}`);
  return method;
}

test('the camera experiment accepts only an exclusive camera run and publishes exactly eight scalar columns', () => {
  const start = { type: 'start', run: 17, rate: 10 };
  assert.equal(readLabRequest(JSON.stringify({ ...start, sources: ['camera', 'audio'] })), null);
  assert.deepEqual(readLabRequest(JSON.stringify({ ...start, sources: ['camera'] }))?.sources, ['camera']);
  const methods = ['opticalTime', 'sendCameraSample'].map(name => fixtureMethod('PhysicsLabPanel', name)).join('\n');
  const Host = new Function(`return ${stripTypeScriptTypes(`class Host { ${methods} }`)}`)();
  const sent = [];
  const host = Object.assign(new Host(), { visible: true, cameraOpen: true, cameraSource: 'camera', cameraStarted: 1000, cameraLast: -1, run: 17,
    send: json => sent.push(JSON.parse(json)) });
  const measurement = measureLabCameraBgra(1, 1, new Uint8Array([0, 0, 255, 255]));
  const exposure = { iso: 125, shutterSpeed: 1 / 60 };
  host.sendCameraSample(measurement, exposure, 1100);
  host.sendCameraSample(measurement, exposure, 1050);
  host.inBackground = true;
  host.sendCameraSample(measurement, exposure, 1400);
  assert.deepEqual(sent, [{ type: 'samples', run: 17, source: 'camera', rows: [[0.1, 0.2126, 1, 0, 0, 0, 1, 1]],
    details: [{ ...exposure, redLinearMean: 1, greenLinearMean: 0, blueLinearMean: 0 }] }]);
});

test('stopping or backgrounding a pending camera sends one run-scoped stop and clears native publication state', () => {
  const methods = ['stopRun', 'visibilityChanged'].map(name => fixtureMethod('PhysicsLabPanel', name)).join('\n');
  const Host = new Function(`return ${stripTypeScriptTypes(`class Host { ${methods} }`)}`)();
  const sent = [];
  const host = Object.assign(new Host(), { inBackground: true, cameraOpen: true, cameraSource: 'camera', cameraStarted: -1, run: 17,
    stopSharing() {}, motion: { stop() {} }, location: { stop() {} }, audio: { stopCapture() {}, stopTone() {} },
    send: json => sent.push(JSON.parse(json)) });
  host.visibilityChanged();
  host.stopRun();
  assert.equal(host.cameraOpen, false);
  assert.equal(host.cameraStarted, -1);
  assert.equal(host.run, 0);
  assert.deepEqual(sent, [{ type: 'stopped', source: 'camera', run: 17 }, { type: 'pause' }]);
});

test('camera HSV averages around red and linear RGB inverts gamma before averaging', () => {
  const split = measureLabCameraBgra(2, 1, Uint8Array.of(4, 0, 255, 255, 0, 4, 255, 255));
  assert.equal(split.values[1], 1);
  assert.ok(Math.min(split.values[4], 360 - split.values[4]) < 1e-6);
  assert.equal(split.values[5], 1);
  const ramps = measureLabCameraBgra(2, 1, Uint8Array.of(0, 0, 0, 255, 255, 255, 255, 255));
  assert.deepEqual(ramps.values, [0.5, 0.5, 0.5, 0.5, 0, 0, 0.5]);
  assert.equal(ramps.redLinearMean, 0.5);
  const uniform = measureLabCameraBgra(1, 1, Uint8Array.of(128, 128, 128, 255));
  assert.ok(Math.abs(uniform.redLinearMean - 0.21586) < 0.00001);
  assert.equal(uniform.values[4], 0);
});

test('the measurement uses only the central region and bounds padded YUV planes and BGRA layouts', () => {
  const w = 101, h = 81, lumaStride = 112, colorStride = 108;
  const box = labCameraRegion(w, h);
  assert.deepEqual(box, { x: 41, y: 33, width: 20, height: 16 });
  const y = new Uint8Array(lumaStride * h).fill(16);
  const u = new Uint8Array(colorStride * 41).fill(128);
  const v = new Uint8Array(colorStride * 41).fill(128);
  for (let py = box.y; py < box.y + box.height; py++) {
    for (let px = box.x; px < box.x + box.width; px++) y[py * lumaStride + px] = 235;
  }
  const component = (bytes, rowStride, pixelStride) => ({ bytes, rowStride, pixelStride });
  const stats = measureLabCameraYuv(w, h, component(y, lumaStride, 1), component(u, colorStride, 2), component(v, colorStride, 2));
  assert.deepEqual(stats.values.slice(1), [1, 1, 1, 0, 0, 1]);
  assert.equal(measureLabCameraYuv(w, h, component(y, 2, 1), component(u, colorStride, 2), component(v, colorStride, 2)), null);
  assert.equal(measureLabCameraBgra(2, 1, Uint8Array.of(0, 0, 0, 255)), null);
  const pixels = new Uint8Array(128 * 128 * 4);
  for (let y = 4; y < 128; y += 8) for (let x = 4; x < 128; x += 8) pixels[(y * 128 + x) * 4 + 2] = 255;
  assert.equal(measureLabCameraBgra(128, 128, pixels).values[1], 1);
});

test('the native confirmation starts an authorization request only in the foreground and unregisters on close', async () => {
  const methods = ['requestPermission', 'release'].map(name => fixtureMethod('LabCameraPreview', name)).join('\n');
  const requested = Promise.withResolvers();
  const calls = [];
  const access = { createAtManager: () => ({
    requestPermissionsFromUser(_context, permissions) { calls.push(['authorize', permissions]); return requested.promise; },
    on(event, permissions, cb) { calls.push(['on', event, permissions, cb]); },
    off(event, permissions, cb) { calls.push(['off', event, permissions, cb]); }
  }) };
  const panel = new Function('abilityAccessCtrl', 'LAB_CAMERA_PERMISSIONS', 't',
    `return ${stripTypeScriptTypes(`class Camera { ${methods} }`)}`)(access, ['ohos.permission.CAMERA'], key => key);
  const preview = Object.assign(new panel(), { visible: true, inBackground: true, permissions: null, current: null,
    permissionChanged() {}, getUIContext: () => ({ getHostContext: () => ({}) }) });
  await preview.requestPermission();
  assert.deepEqual(calls, []);
  preview.inBackground = false;
  const finishing = preview.requestPermission();
  assert.equal(preview.authorized, undefined);
  assert.deepEqual(calls, [['authorize', ['ohos.permission.CAMERA']]]);
  requested.resolve({ authResults: [0] });
  await finishing;
  assert.equal(preview.authorized, true);
  preview.release();
  assert.deepEqual(calls.at(-1), ['off', 'selfPermissionStateChange', ['ohos.permission.CAMERA'], preview.permissionChanged]);
  assert.equal(preview.closed, true);

  const cancelled = Object.assign(new panel(), { visible: true, inBackground: false, permissions: null, current: null,
    getUIContext: () => ({ getHostContext: () => ({}) }) });
  const pending = cancelled.requestPermission();
  cancelled.release();
  await pending;
  assert.equal(cancelled.authorized, undefined);
});

test('a laboratory camera cannot contend with a visualizer lease and never configures a photo output', async t => {
  const preview = { format: 3, size: { width: 640, height: 480 } };
  const cameras = [{ cameraPosition: 1, connectionType: 0 }];
  const open = Promise.withResolvers();
  let blocked = true, photoOutputs = 0;
  const manager = {
    getSupportedCameras: () => cameras,
    getSupportedSceneModes: () => [1],
    getSupportedOutputCapability: () => ({ previewProfiles: [preview], photoProfiles: [{ ...preview, format: 2000 }] }),
    createCameraInput: () => ({ on() {}, async open() { if (blocked) await open.promise; }, async close() {} }),
    isCameraMuted: () => false,
    createPreviewOutput: () => ({ on() {}, off() {}, getPreviewRotation: () => 0, setPreviewRotation() {}, async release() {} }),
    createPhotoOutput() { photoOutputs++; return { on() {}, off() {}, async release() {} }; },
    createSession: () => ({ on() {}, beginConfig() {}, addInput() {}, addOutput() {}, async commitConfig() {}, async start() {},
      async stop() {}, async release() {}, getZoomRatioRange: () => [], getExposureBiasRange: () => [] })
  };
  globalThis.inkLabCameraFake = { getCameraManager: () => manager,
    CameraPosition: { CAMERA_POSITION_BACK: 1, CAMERA_POSITION_FRONT: 2 }, ConnectionType: { CAMERA_CONNECTION_REMOTE: 2 },
    CameraFormat: { CAMERA_FORMAT_RGBA_8888: 3, CAMERA_FORMAT_YUV_420_SP: 1003, CAMERA_FORMAT_JPEG: 2000 },
    SceneMode: { NORMAL_PHOTO: 1 }, PreconfigType: { PRECONFIG_720P: 0 }, PreconfigRatio: { PRECONFIG_RATIO_16_9: 0 } };
  t.after(() => { delete globalThis.inkLabCameraFake; });
  const { LivePaperCamera } = await loadAdapter(new URL('../harmony/entry/src/main/ets/pages/LivePaperCamera.ets', import.meta.url), {
    '@kit.CameraKit': 'export const camera = globalThis.inkLabCameraFake;',
    '@kit.ImageKit': 'export const image = {};'
  });
  const visualizer = new LivePaperCamera();
  const lab = new LivePaperCamera(true);
  const opening = visualizer.open({}, 'visible-visualizer', -1);
  const closing = visualizer.stop();
  await assert.rejects(lab.open({}, 'lab', -1));
  blocked = false;
  open.resolve();
  await opening;
  await closing;
  const before = photoOutputs;
  let capture;
  lab.onControls = state => { capture = state.capture; };
  await lab.open({}, 'lab', -1);
  assert.equal(capture, false);
  assert.equal(photoOutputs, before);
  await lab.stop();

  // An ordinary preview without a readable sensor stream must not claim native spectrum coordinates.
  const spectrometer = new LivePaperCamera(true, true);
  await assert.rejects(spectrometer.open({}, 'spectrometer', -1));
  assert.equal(photoOutputs, before);
});
