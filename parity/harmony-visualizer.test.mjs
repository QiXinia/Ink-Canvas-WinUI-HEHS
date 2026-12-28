import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import test from 'node:test';
import { cameraComparisonIsHorizontal, cameraRotation, cameraShutterRowHeight, cameraSideControls, cameraSourcePoint,
  cameraUsesCompactControls, cameraViewportPoint, cameraViewPoint, cameraViewSize, containCameraViewport, defaultCameraViewport,
  fitCameraView,
  panCameraViewport, zoomCameraViewport }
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

test('short camera windows keep the annotation colors and sliders alongside a wider usable stage', () => {
  assert.equal(cameraSideControls(320, 660), 0);
  assert.equal(cameraSideControls(360, 380), 0);
  assert.equal(cameraSideControls(1024, 780), 0);
  for (const [width, height] of [[500, 320], [700, 360], [1100, 500]]) {
    const controls = cameraSideControls(width, height);
    assert.ok(controls >= 2 * 44 + 8 && controls >= 130);
    assert.ok(controls <= 164);
    assert.ok(width - controls - 28 >= 340);
  }
  assert.equal(cameraUsesCompactControls(320), true);
  assert.equal(cameraShutterRowHeight(320, false), 64);
  assert.equal(cameraShutterRowHeight(320, true), 54);
  assert.equal(cameraShutterRowHeight(660, true), 84);
});

test('camera comparison stacks on the phone and keeps independent view focus through zoom, pan and orientation', () => {
  assert.equal(cameraComparisonIsHorizontal(320, 660), false);
  assert.equal(cameraComparisonIsHorizontal(500, 320), true);
  assert.equal(cameraComparisonIsHorizontal(880, 1050), true);
  const reference = zoomCameraViewport(defaultCameraViewport(), 2.4, .41, .58, .46, .48);
  const current = panCameraViewport(3, -.42, .2);
  assert.notDeepEqual(reference, current);
  const focus = cameraViewportPoint(reference, .46, .48);
  assert.ok(Math.hypot(focus.x - .41, focus.y - .58) < 1e-10);
  assert.deepEqual(zoomCameraViewport(reference, .05), defaultCameraViewport());
  assert.equal(zoomCameraViewport(current, 20).zoom, 6);
  assert.deepEqual(containCameraViewport({ zoom: 2, x: .75, y: -.75 }, .3, 1), { zoom: 2, x: 0, y: -.5 });
  for (const rotation of [0, 90, 180, 270]) {
    for (const mirror of [false, true]) {
      const view = cameraViewPoint(.4, .62, rotation, mirror);
      const visible = { x: .5 + current.x + (view.x - .5) * current.zoom, y: .5 + current.y + (view.y - .5) * current.zoom };
      const source = cameraViewportPoint(current, visible.x, visible.y);
      const point = cameraSourcePoint(source.x, source.y, rotation, mirror);
      assert.ok(Math.hypot(point.x - .4, point.y - .62) < 1e-10);
    }
  }
});

test('camera reference protects the first bitmap and its annotation history while replacing and closing the current photo', () => {
  const source = readFileSync(new URL('../harmony/entry/src/main/ets/pages/LivePaperPreview.ets', import.meta.url), 'utf8');
  const methods = ['clearStill', 'pinComparison', 'closeComparison', 'leaveComparison'].map(name => {
    const body = source.match(new RegExp(`^  private ${name}\\([^]*?^  }`, 'm'))?.[0];
    assert.ok(body, `Missing comparison handler ${name}`);
    return body;
  }).join('\n');
  const factory = new Function('defaultCameraViewport', `return ${stripTypeScriptTypes(`class CameraComparison { ${methods} }`)}`);
  const CameraComparison = factory(defaultCameraViewport);
  const changes = [];
  const a = { bitmap: { async release() { changes.push('A'); } } }, b = { bitmap: { async release() { changes.push('B'); } } };
  const camera = new CameraComparison();
  Object.assign(camera, { still: a, turns: 1, mirror: true, ink: ['first'], reference: null, pending: '', active: null,
    frameRevision: 0, shareTimer: -1, cancelInkFrame() {} });
  camera.pinComparison();
  assert.equal(camera.reference.still, a);
  assert.equal(camera.reference.rotation, 90);
  camera.ink.push('second');
  assert.deepEqual(camera.reference.ink, ['first']);
  camera.clearStill();
  assert.deepEqual(changes, []);
  camera.still = b;
  assert.equal(camera.leaveComparison(), true);
  assert.deepEqual(changes, ['A']);
  assert.equal(camera.leaveComparison(), false);
  assert.equal(camera.still, b);
  camera.pinComparison();
  camera.closeComparison();
  assert.deepEqual(changes, ['A']);
  camera.clearStill();
  assert.deepEqual(changes, ['A', 'B']);
});

test('system Back returns from the comparison to the current image before leaving the visualizer', () => {
  const source = readFileSync(new URL('../harmony/entry/src/main/ets/pages/PaperScanPanel.ets', import.meta.url), 'utf8');
  const goBack = source.match(/^  private goBack\([^]*?^  }/m)?.[0];
  assert.ok(goBack);
  const Panel = new Function(`return ${stripTypeScriptTypes(`class PaperNavigation { ${goBack} }`)}`)();
  const panel = new Panel();
  let comparing = true, closed = 0;
  Object.assign(panel, { live: true, cameraEntry: true, liveNavigation: { back() {
    const consumed = comparing; comparing = false; return consumed;
  } }, onClose() { closed++; } });
  panel.goBack();
  assert.equal(comparing, false);
  assert.equal(panel.live, true);
  assert.equal(closed, 0);
  panel.goBack();
  assert.equal(panel.live, false);
  assert.equal(closed, 1);
});

test('camera annotation appends the current stroke with the same upright geometry as full composition', async () => {
  const { drawPaperInk } = await loadAdapter(
    new URL('../harmony/entry/src/main/ets/pages/PaperCameraStill.ets', import.meta.url), {
      '@kit.ImageKit': 'export const image = {};',
      '@kit.ArkUI': 'export const LengthMetricsUnit = {};',
      '@inkcanvas/platform': 'export const uprightPhoto = () => {};'
    });
  function canvas() {
    const marks = [];
    return { marks, beginPath() {}, fill() { marks.push([this.fillStyle, 'fill']); },
      stroke() { marks.push([this.strokeStyle, this.lineWidth, 'stroke']); },
      arc(...args) { marks.push(['arc', ...args]); }, moveTo(...args) { marks.push(['move', ...args]); },
      lineTo(...args) { marks.push(['line', ...args]); }, quadraticCurveTo(...args) { marks.push(['curve', ...args]); } };
  }
  const previous = [{ color: '#F93844', width: 0.008, points: [{ x: .15, y: .8 }] }];
  const next = { color: '#FFFFFF', width: 0.01, points: [{ x: .12, y: .31 }, { x: .2, y: .4 }, { x: .3, y: .7 }] };
  for (const transform of [[0, false], [90, true], [180, true], [270, false]]) {
    const incremental = canvas(), draft = canvas(), flattened = canvas();
    drawPaperInk(incremental, previous, 300, 380, ...transform);
    const finishedMarks = incremental.marks.length;
    drawPaperInk(draft, [next], 300, 380, ...transform);
    assert.equal(incremental.marks.length, finishedMarks);
    drawPaperInk(incremental, [next], 300, 380, ...transform);
    drawPaperInk(flattened, [...previous, next], 300, 380, ...transform);
    assert.deepEqual(incremental.marks.slice(finishedMarks), draft.marks);
    assert.deepEqual(incremental.marks, flattened.marks);
  }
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
