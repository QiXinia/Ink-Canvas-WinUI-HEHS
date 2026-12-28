import assert from 'node:assert/strict';
import test from 'node:test';
import { cameraRotation, cameraSourcePoint, cameraViewPoint, cameraViewSize, fitCameraView }
  from '../harmony/entry/src/main/ets/pages/PaperCameraGeometry.ts';
import { previewCorners } from '../harmony/entry/src/main/ets/pages/PaperTracker.ts';
import { loadAdapter } from './node/arkts-adapter.mjs';

test('camera fixtures agree across focus, tracked corners, and upright ink', () => {
  const corners = [0.13, 0.17, 0.76, 0.21, 0.83, 0.72, 0.18, 0.81];
  for (const rotation of [0, 90, 180, 270]) {
    for (const mirror of [false, true]) {
      const tracked = previewCorners(corners, [], rotation, mirror);
      assert.equal(tracked.length, 8);
      for (let index = 0; index < 8; index += 2) {
        const x = corners[index];
        const y = corners[index + 1];
        const view = cameraViewPoint(x, y, rotation, mirror);
        const expected = [0, 2, 4, 6].some(offset =>
          Math.hypot(tracked[offset] - view.x, tracked[offset + 1] - view.y) < 1e-10);
        assert.ok(expected);
        const source = cameraSourcePoint(view.x, view.y, rotation, mirror);
        assert.ok(Math.hypot(source.x - x, source.y - y) < 1e-10);
      }
    }
  }
});

test('applying consecutive turns preserves the frame aspect in compact and wide viewports', () => {
  assert.equal(cameraRotation(-90), 270);
  assert.equal(cameraRotation(450), 90);
  const portrait = cameraViewSize(1280, 720, 90);
  assert.deepEqual(portrait, { width: 720, height: 1280 });
  assert.deepEqual(fitCameraView(portrait.width, portrait.height, 360, 450), { width: 253.125, height: 450 });
  const landscape = cameraViewSize(1280, 720, 180);
  assert.deepEqual(fitCameraView(landscape.width, landscape.height, 800, 288), { width: 512, height: 288 });
});

test('an RGBA-only virtual camera starts a one-stream preview and exposes JPEG for capture and live sharing', async () => {
  const preview = { format: 3, size: { width: 1280, height: 720 } };
  const advertisedYuv = { format: 1003, size: { width: 1280, height: 720 } };
  const photo = { format: 2000, size: { width: 1280, height: 720 } };
  const device = { cameraPosition: 1, connectionType: 0 };
  const calls = [];
  let photoAvailable;
  globalThis.visualizerVirtualCamera = {
    CameraPosition: { CAMERA_POSITION_BACK: 1, CAMERA_POSITION_FRONT: 2 },
    CameraFormat: { CAMERA_FORMAT_RGBA_8888: 3, CAMERA_FORMAT_YUV_420_SP: 1003, CAMERA_FORMAT_JPEG: 2000 },
    ConnectionType: { CAMERA_CONNECTION_REMOTE: 2 }, SceneMode: { NORMAL_PHOTO: 1 },
    ImageRotation: { ROTATION_0: 0 }, QualityLevel: { QUALITY_LEVEL_LOW: 0, QUALITY_LEVEL_HIGH: 2 },
    getCameraManager: () => ({
      getSupportedCameras: () => [device], getSupportedSceneModes: () => [1],
      getSupportedOutputCapability: (_, mode) => ({
        previewProfiles: mode === undefined ? [preview] : [advertisedYuv, preview], photoProfiles: [photo]
      }),
      createCameraInput: () => ({ on() {}, async open() {}, async close() {} }),
      createPreviewOutput(profile, surface) {
        calls.push(['preview', profile, surface]);
        return { getPreviewRotation: () => 0, setPreviewRotation() {}, async release() {} };
      },
      createPhotoOutput(profile) {
        calls.push(['photo', profile]);
        return {
          getPhotoRotation: () => 0, on(_, callback) { photoAvailable = callback; }, off() {},
          async capture(settings) { calls.push(['capture', settings]); }, async release() {}
        };
      },
      createSession: () => ({
        on() {}, beginConfig() {}, addInput() {}, addOutput() {}, async commitConfig() {},
        async start() {}, async stop() {}, async release() {},
        getZoomRatioRange() { return undefined; }, getExposureBiasRange() { return undefined; }
      })
    })
  };
  const { LivePaperCamera } = await loadAdapter(
    new URL('../harmony/entry/src/main/ets/pages/LivePaperCamera.ets', import.meta.url), {
      '@kit.CameraKit': 'export const camera = globalThis.visualizerVirtualCamera;',
      '@kit.ImageKit': 'export const image = { ComponentType: { JPEG: 4 }, createImageReceiver() { throw new Error("unexpected analysis"); } };'
    });
  const live = new LivePaperCamera();
  let info;
  let controls;
  let captured;
  const stages = [];
  live.onLiveFrame = () => assert.fail('an RGBA-only camera has no YUV analysis frames');
  live.onReady = value => { info = value; };
  live.onControls = value => { controls = value; };
  live.onPhoto = value => { captured = value; };
  live.onStage = (name, format, width, height, code) => { stages.push([name, format, width, height, code]); };
  await live.open({}, 'virtual-screen', -1);
  assert.equal(info.tracking, false);
  assert.equal(controls.capture, true);
  assert.deepEqual([info.minZoom, info.maxZoom, info.minExposure, info.maxExposure], [1, 1, 0, 0]);
  assert.deepEqual(calls, [['preview', preview, 'virtual-screen'], ['photo', photo]]);
  assert.ok(stages.some(stage => stage[0] === 'Session.start' && stage[4] === 0));
  assert.equal(await live.snapshot(), null);
  await live.capture(true);
  assert.deepEqual(calls.at(-1), ['capture', { quality: 0, rotation: 0 }]);
  const buffer = Uint8Array.of(255, 216, 255, 217);
  photoAvailable(undefined, { main: { getComponent: async () => ({ byteBuffer: buffer.buffer }) },
    async release() { buffer.fill(0); } });
  await new Promise(resolve => setImmediate(resolve));
  assert.deepEqual(captured, Uint8Array.of(255, 216, 255, 217));
  await live.stop();
});
