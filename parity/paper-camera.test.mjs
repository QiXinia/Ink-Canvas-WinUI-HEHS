import assert from 'node:assert/strict';
import test from 'node:test';
import { loadAdapter } from './node/arkts-adapter.mjs';
import { trackPaper, previewCorners } from '../harmony/entry/src/main/ets/pages/PaperTracker.ts';

function sheet(x, y, w = 80, h = 64, stride = 288) {
  const data = new Uint8Array(stride * 100).fill(29);
  for (let row = y; row < y + h; row++) {
    for (let col = x; col < x + w; col++) data[row * stride + col * 2] = 215;
  }
  return data;
}

test('paper outline follows a moving sheet through padded frames and clears on loss', () => {
  const first = trackPaper(sheet(15, 9), 128, 100, 288, 2);
  assert.equal(first.length, 8);
  assert.ok(Math.abs(first[0] - 15 / 127) < 0.001 && Math.abs(first[5] - 72 / 99) < 0.001);
  const next = trackPaper(sheet(18, 10), 128, 100, 288, 2);
  const smooth = previewCorners(next, first, 0, false);
  assert.ok(first[0] < smooth[0] && smooth[0] < next[0]);
  const moved = trackPaper(sheet(40, 30), 128, 100, 288, 2);
  assert.deepEqual(previewCorners(moved, smooth, 0, false), moved);
  assert.deepEqual(trackPaper(new Uint8Array(10000).fill(82), 100, 100, 100, 1), []);
  assert.deepEqual(trackPaper(sheet(13, 9, 4, 4), 128, 100, 288, 2), []);
  assert.deepEqual(trackPaper(sheet(14, 8).slice(0, 200), 128, 100, 288, 2), []);
  assert.deepEqual(previewCorners([], first, 90, true), []);
});

test('rotation and front camera mirroring preserve clockwise handles', () => {
  const sheet = [0.1, 0.05, 0.8, 0.05, 0.8, 0.7, 0.1, 0.7];
  const rotated = previewCorners(sheet, [], 90, true);
  assert.deepEqual(rotated.map(x => Number(x.toFixed(3))), [0.05, 0.1, 0.7, 0.1, 0.7, 0.8, 0.05, 0.8]);
});

let trace, events, block, unsupported, failCommit, failOpen, imageRelease;
const manager = {
  getSupportedCameras: () => [
    { cameraPosition: 1, connectionType: 2 }, // remote, excluded
    { cameraPosition: 2, connectionType: 0 },
    { cameraPosition: 1, connectionType: 1 }
  ],
  getSupportedSceneModes: () => [1],
  getSupportedOutputCapability: () => ({
    previewProfiles: [480, 1280].map(width => ({ format: 1003, size: { width, height: width * 3 / 4 } })),
    photoProfiles: [{ format: 2000, size: { width: 1920, height: 1440 } }]
  }),
  createCameraInput(device) {
    assert.notEqual(device.connectionType, 2);
    return {
      on(name, camera, cb) { events.inputError = cb; },
      async open() { trace.push('open'); if (failOpen) throw new Error('busy'); await block; },
      async close() { trace.push('close-input'); }
    };
  },
  createPreviewOutput(profile, surface) {
    return {
      getPreviewRotation: () => 0,
      setPreviewRotation: () => {},
      async release() { trace.push('close-' + surface); }
    };
  },
  createPhotoOutput() {
    return {
      on(event, cb) { events.photo = cb; },
      off() { trace.push('off-photo'); },
      async capture() { trace.push('shoot'); },
      getPhotoRotation: () => 0,
      async release() { trace.push('close-photo'); }
    };
  },
  createSession() {
    return {
      on(event, cb) { events.sessionError = cb; },
      beginConfig() {}, addInput() {}, addOutput() {}, canAddOutput() { return !unsupported; },
      async commitConfig() { if (failCommit) { failCommit = false; throw new Error('three outputs'); } },
      async start() { trace.push('start'); }, async stop() { trace.push('stop'); },
      async release() { trace.push('release-session'); },
      isFocusModeSupported: () => true,
      setFocusMode() { trace.push('focus'); },
      getZoomRatioRange: () => [1, 4], getExposureBiasRange: () => [-1, 2],
      setZoomRatio(x) { trace.push('zoom' + x); }, setExposureBias(x) { trace.push('exposure' + x); }
    };
  }
};

globalThis.testCamera = {
  getCameraManager: () => manager,
  ConnectionType: { CAMERA_CONNECTION_REMOTE: 2 },
  SceneMode: { NORMAL_PHOTO: 1 },
  CameraPosition: { CAMERA_POSITION_FRONT: 2, CAMERA_POSITION_BACK: 1 },
  CameraFormat: { CAMERA_FORMAT_YUV_420_SP: 1003, CAMERA_FORMAT_JPEG: 2000 },
  FocusMode: { FOCUS_MODE_CONTINUOUS_AUTO: 1 },
  ImageRotation: { ROTATION_0: 0 }, QualityLevel: { QUALITY_LEVEL_HIGH: 0 }
};
globalThis.testImage = {
  ComponentType: { JPEG: 4 },
  createImageReceiver() {
    return {
      getReceivingSurfaceId: async () => 'analysis',
      on(event, cb) { events.frame = cb; }, off() { trace.push('off-analysis'); },
      async readLatestImage() {
        return {
          size: { width: 128, height: 100 },
          getBufferData() { return { byteBuffer: sheet(10, 18).buffer, rowStride: [288], pixelStride: [2] }; },
          async release() { imageRelease++; }
        };
      },
      async release() { trace.push('release-receiver'); }
    };
  }
};
const { LivePaperCamera } = await loadAdapter(
  new URL('../harmony/entry/src/main/ets/pages/LivePaperCamera.ets', import.meta.url), {
    '@kit.CameraKit': 'export const camera = globalThis.testCamera;',
    '@kit.ImageKit': 'export const image = globalThis.testImage;'
  });
test.beforeEach(() => {
  events = {};
  trace = [];
  imageRelease = 0;
  unsupported = failCommit = failOpen = false;
  block = Promise.resolve();
});

test('preview only analyzes luminance and copies a shot before releasing its buffer', async () => {
  const live = new LivePaperCamera();
  let ready, outline, result;
  live.onReady = info => { ready = info; };
  live.onPhoto = bytes => { result = bytes; };
  live.onPaper = points => { outline = points; };
  await live.open({}, 'display', -1);
  assert.deepEqual(ready, { width: 1280, height: 960, count: 2, index: 1, minZoom: 1, maxZoom: 4,
    minExposure: -1, maxExposure: 2, tracking: true });
  events.frame();
  await new Promise(resolve => setImmediate(resolve));
  assert.equal(outline.length, 8);
  assert.equal(imageRelease, 1);
  assert.equal(trace.includes('shoot'), false);
  live.zoom(2); live.exposure(0.5);
  assert.ok(trace.includes('zoom2') && trace.includes('exposure0.5'));
  await live.capture();
  const bytes = Uint8Array.of(255, 216, 255, 217);
  events.photo(undefined, {
    main: { async getComponent() { return { byteBuffer: bytes.buffer }; } },
    async release() { bytes.fill(0); trace.push('release-jpeg'); }
  });
  await new Promise(resolve => setImmediate(resolve));
  assert.deepEqual([...result], [255, 216, 255, 217]);
  assert.ok(trace.includes('release-jpeg'));
  const stopped = live.stop();
  assert.equal(stopped, live.stop());
  await stopped;
  assert.ok(trace.includes('stop') && trace.includes('release-session') && trace.includes('close-display'));
  assert.ok(trace.includes('close-input') && trace.includes('close-analysis') && trace.includes('close-photo'));
  assert.equal(trace.filter(x => x === 'release-receiver').length, 1);
  await assert.rejects(live.capture());
});

test('preview retains still capture if dual preview is unsupported or rejected on commit', async () => {
  for (const rejectLate of [false, true]) {
    unsupported = !rejectLate; failCommit = rejectLate; trace = [];
    const live = new LivePaperCamera();
    let ready;
    live.onReady = info => { ready = info; };
    await live.open({}, 'display', 0);
    assert.equal(ready.tracking, false);
    await live.capture();
    await live.stop();
    assert.equal(trace.filter(x => x === 'release-receiver').length, 1);
    assert.equal(trace.filter(x => x === 'close-input').length, rejectLate ? 2 : 1);
    assert.equal(trace.filter(x => x === 'shoot').length, 1);
  }
});

test('hide while opening, camera failure and late callbacks cannot resurrect a closed session', async () => {
  let unblock;
  block = new Promise(resolve => { unblock = resolve; });
  const live = new LivePaperCamera();
  const opening = live.open({}, 'display', -1);
  const stopping = live.stop();
  unblock();
  await Promise.all([opening, stopping]);
  assert.deepEqual(trace, ['open', 'close-input']);
  events.inputError({ code: 1 });
  const failed = new LivePaperCamera();
  failOpen = true;
  await assert.rejects(failed.open({}, 'display', -1), /busy/);
  assert.deepEqual(trace, ['open', 'close-input', 'open', 'close-input']);
});
