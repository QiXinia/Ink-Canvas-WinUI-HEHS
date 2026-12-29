import assert from 'node:assert/strict';
import test from 'node:test';
import { Invalidation, InkScene } from '../harmony/ink/src/main/ets/Renderer.ts';
import { loadAdapter } from './node/arkts-adapter.mjs';

const { CanvasInkRenderer } = await loadAdapter(
  new URL('../harmony/platform/src/main/ets/rendering/CanvasInkRenderer.ets', import.meta.url), {});

function canvas() {
  const operations = [];
  const context = new Proxy({ fillStyle: '',
    clearRect(...args) { operations.push(['clear', ...args]); },
    rect(...args) { operations.push(['clip', ...args]); },
    fill() { operations.push(['ink', this.fillStyle]); },
    drawImage(pixels) { operations.push(['image', pixels.name]); }
  }, { get(target, key) { return target[key] ?? (() => {}); } });
  return { operations, context };
}

function ink(x, y, color) {
  return { Color: color, Contours: [[x, y, x + 10, y + 5, x + 20, y + 8, x + 19, y + 13, x + 8, y + 12, x + 1, y + 5]] };
}

function image(name, before, x, y, transform = null) {
  return { Before: before, Pixels: { name }, Left: x, Top: y, Width: 44, Height: 32, Alpha: .75, Transform: transform };
}

test('Harmony locally starts, advances and finishes a morph on a 3,000-stroke board with interleaved transformed images', () => {
  const committed = canvas();
  const renderer = new CanvasInkRenderer(committed.context, canvas().context);
  renderer.resize(1024, 680);
  const scene = new InkScene();
  // Imported brush geometry can contain far more outline vertices than pen samples.
  const distantContour = Array.from({ length: 960 }, (_, i) => i % 2 === 0 ? 700 + Math.sin(i * 0.3) * 40 : 470 + Math.cos(i * 0.3) * 20);
  const distant = { Color: 0xFF0000FF, Contours: [distantContour], Bounds: [660, 450, 740, 490] };
  const distractors = Array.from({ length: 2997 }, () => ({ ...distant }));
  const red = ink(70, 54, 0xFFFF0000);
  const green = ink(74, 54, 0xFF00FF00);
  const blue = ink(83, 60, 0xFFAA44CC);
  const before = [...distractors.slice(0, 349), red, green, blue, ...distractors.slice(349)];
  const slot = 350;
  scene.Committed = before;
  const rasters = [image('back', slot, 68, 46), image('rotated', slot + 1, 200, 200, [0, 1, -1, 0, 293, -152]),
    image('same-slot follows rotated', slot + 1, 78, 54), image('far', slot + 2, 884, 520),
    image('another far', slot + 3, 540, 410)];
  renderer.render(scene, Invalidation.full(), rasters);
  committed.operations.length = 0;
  scene.Committed = before.slice();
  scene.Committed[slot] = ink(92, 54, 0xFF00FF00);
  for (let phase = 0; phase < 3; phase++) {
    const poses = new Map([[slot, ink(74 + phase * 6, 54, 0xFF00FF00)]]);
    assert.equal(renderer.prepareLocalMorph(scene.Committed, rasters, scene.View, poses), true);
    renderer.render(scene, Invalidation.full(), rasters, poses);
    assert.equal(committed.operations.length, 8);
    assert.equal(committed.operations[0][0], 'clear');
    assert.ok(committed.operations[0][3] * committed.operations[0][4] < 5000);
    assert.deepEqual(committed.operations.slice(2).map(entry => entry[0] === 'image' ? entry[1] : entry[0]),
      ['ink', 'back', 'ink', 'rotated', 'same-slot follows rotated', 'ink']);
    committed.operations.length = 0;
  }
  renderer.render(scene, Invalidation.full(), rasters);
  assert.ok(committed.operations[0][3] * committed.operations[0][4] < 5000);
  assert.equal(committed.operations.filter(entry => entry[0] === 'image').length, 3);
  committed.operations.length = 0;
  renderer.render(scene, Invalidation.full(), rasters);
  assert.deepEqual(committed.operations, []);
});

test('Harmony refuses crowded ink, many intersecting bitmaps and large coverage before painting any intermediate frame', () => {
  const committed = canvas();
  const renderer = new CanvasInkRenderer(committed.context, canvas().context);
  renderer.resize(420, 320);
  const scene = new InkScene();
  scene.Committed = Array.from({ length: 2200 }, (_, i) => ink(110 + i % 5, 40, 0xFF224488));
  assert.equal(renderer.prepareLocalMorph(scene.Committed, [], scene.View, new Map([[0, ink(114, 40, 0xFF224488)]])), false);
  scene.Committed = [ink(110, 40, 0xFF224488)];
  const many = Array.from({ length: 7 }, (_, i) => image(String(i), i % 2, 105, 32));
  assert.equal(renderer.prepareLocalMorph(scene.Committed, many, scene.View, new Map([[0, ink(116, 40, 0xFF224488)]])), false);
  assert.equal(renderer.prepareLocalMorph(scene.Committed, [], scene.View, new Map([[0, ink(355, 284, 0xFF224488)]])), false);
  assert.deepEqual(committed.operations, []);
});

test('Harmony settles using the cached local plan when a pose exceeds it and clears on viewport changes', () => {
  const committed = canvas();
  const active = canvas();
  const renderer = new CanvasInkRenderer(committed.context, active.context);
  renderer.resize(680, 420);
  const scene = new InkScene();
  scene.Committed = [ink(80, 60, 0xFF0080FF)];
  const rasters = [];
  const selection = (x) => ({ ScreenSpace: true, Bounds: [x, 60, x + 44, 100], RotationRadians: 0, Handles: [
    { X: x, Y: 60 }, { X: x + 44, Y: 60 }, { X: x + 44, Y: 100 }, { X: x, Y: 100 }, { X: x + 22, Y: 42 }
  ] });
  scene.Selection = selection(80);
  renderer.render(scene, Invalidation.full(), rasters);
  committed.operations.length = active.operations.length = 0;
  const poses = new Map([[0, ink(65, 60, 0xFF0080FF)]]);
  assert.equal(renderer.prepareLocalMorph(scene.Committed, rasters, scene.View, poses), true);
  scene.Selection = selection(65);
  renderer.render(scene, Invalidation.full(), rasters, poses);
  assert.ok(active.operations[0][3] * active.operations[0][4] < 10000);
  committed.operations.length = 0;
  assert.equal(renderer.prepareLocalMorph(scene.Committed, rasters, scene.View,
    new Map([[0, ink(120, 60, 0xFF0080FF)]])), false);
  renderer.render(scene, Invalidation.full(), rasters);
  assert.ok(committed.operations[0][3] * committed.operations[0][4] < 5000);
  committed.operations.length = 0;
  scene.View = [2, 0, 0, 2, 0, 0];
  renderer.render(scene, Invalidation.full(), rasters);
  assert.deepEqual(committed.operations[0], ['clear', 0, 0, 680, 420]);
});
