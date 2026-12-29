import test from 'node:test';
import assert from 'node:assert/strict';
import { InkStroke, StrokeAttributes } from '@inkcanvas/core';
import { Invalidation, InkScene } from '@inkcanvas/ink';
import { DrawingObject, sortDrawingObjects } from '../harmony/ink/src/main/ets/DrawingObject.ts';
import { planBoardPaint } from '../harmony/features/src/main/ets/board/BoardPaintOrder.ts';
import { InkReplaySession } from '../harmony/core/src/main/ets/replay/InkReplaySession.ts';
import { loadAdapter } from './node/arkts-adapter.mjs';

const { CanvasInkRenderer } = await loadAdapter(
  new URL('../harmony/platform/src/main/ets/rendering/CanvasInkRenderer.ets', import.meta.url), {});

function ink(id, order, layer = 0) {
  const stroke = new InkStroke(new StrokeAttributes());
  stroke.Id = id;
  stroke.LayerOrder = order;
  stroke.InkLayerIndex = layer;
  stroke.addPoint(0, 0);
  stroke.addPoint(10, 10, .5, 10);
  stroke.complete();
  return stroke;
}

function media(name, order, type = 'image/png') {
  return { Id: name, ContentType: type, LayerOrder: order };
}

function item(asset) {
  return new DrawingObject(null, { id: () => asset.Id, layerOrder: () => asset.LayerOrder,
    isImageElement: () => asset.ContentType.startsWith('image/') });
}

test('Harmony plans still pictures between ink strokes by explicit layer order, with legacy photos underneath', () => {
  const first = ink('back', 10), second = ink('front', 30);
  const legacy = media('old-photo', null), chart = media('chart', 20), front = media('new-photo', 40);
  const ordered = sortDrawingObjects([new DrawingObject(second, null), item(chart), item(front),
    new DrawingObject(first, null), item(legacy)]);
  const plan = planBoardPaint(ordered, [chart, front, legacy], []);
  assert.deepEqual(plan.strokes, [first, second]);
  assert.deepEqual(plan.raster, [{ asset: legacy, before: 0 }, { asset: chart, before: 1 }, { asset: front, before: 2 }]);
  assert.deepEqual(plan.native, []);
});

test('Harmony retains interactive video and the images assigned behind it in the native plane', () => {
  const old = media('behind-video', 2), video = media('video', 5, 'video/mp4'), chart = media('chart', 20);
  const first = ink('back', 9), second = ink('front', 30);
  const ordered = sortDrawingObjects([item(chart), new DrawingObject(first, null), item(video), item(old),
    new DrawingObject(second, null)]);
  const plan = planBoardPaint(ordered, [old, chart], [video]);
  assert.deepEqual(plan.native, [old, video]);
  assert.deepEqual(plan.raster, [{ asset: chart, before: 1 }]);
});

test('Harmony keeps a marked slide background below interactive media and ink even when it is absent from selection', () => {
  const ordinary = media('full-page-picture', 1);
  const video = media('video', 5, 'video/mp4');
  const paper = { ...media('page-background', 0), IsPageBackground: true };
  const note = ink('note', 2);
  const ordered = sortDrawingObjects([new DrawingObject(note, null), item(video), item(ordinary)]);
  const plan = planBoardPaint(ordered, [ordinary, paper], [video]);
  assert.deepEqual(plan.native, [paper, ordinary, video]);
  assert.deepEqual(plan.strokes, [note]);
  assert.deepEqual(plan.raster, []);
});

function canvas() {
  const calls = [];
  const context = new Proxy({ fillStyle: '', globalAlpha: 1,
    clearRect() { calls.push('clear'); }, fill() { calls.push(['ink', this.fillStyle]); },
    transform(...args) { calls.push(['transform', ...args]); },
    drawImage(pixels, ...args) { calls.push(['image', pixels.name, this.globalAlpha, ...args]); }
  }, { get(target, key) { return target[key] ?? (() => {}); } });
  return { calls, context };
}

function command(color) {
  return { Color: color, Contours: [[0, 0, 10, 10, 10, 0]] };
}

test('Harmony compositor draws interleaved bitmaps and rebuilding after undo or redo leaves no stale frame', () => {
  const committed = canvas();
  const renderer = new CanvasInkRenderer(committed.context, canvas().context);
  renderer.resize(360, 600);
  const scene = new InkScene();
  const red = command(0xFFFF0000), blue = command(0xFF0000FF);
  scene.Committed = [red, blue];
  const layers = [{ Before: 1, Pixels: { name: 'experiment' }, Left: 5, Top: 20, Width: 300, Height: 200,
    Alpha: .7, Transform: [0, 1, -1, 0, 20, 50] }];
  const paint = raster => {
    committed.calls.length = 0;
    renderer.render(scene, Invalidation.full(), raster);
    return [...committed.calls];
  };
  const initial = paint(layers);
  assert.deepEqual(initial.map(call => Array.isArray(call) ? call[0] : call), ['clear', 'ink', 'transform', 'image', 'ink']);
  assert.deepEqual(initial[2], ['transform', 0, 1, -1, 0, 20, 50]);
  assert.deepEqual(initial[3], ['image', 'experiment', .7, 5, 20, 300, 200]);
  assert.deepEqual(paint(layers), []);
  scene.Committed = [red, blue, command(0xFF22CC00)];
  assert.deepEqual(paint(layers).map(call => call[0]), ['ink']);
  scene.Committed = [red, blue];
  assert.deepEqual(paint([]), ['clear', initial[1], initial[4]]);
  assert.deepEqual(paint(layers), initial);
});

test('Harmony keeps the partial replay stroke in its original layer when images are interleaved', () => {
  const first = ink('pre-existing', 3, 1);
  const replay = new InkReplaySession([first], 10);
  const visible = [];
  replay.writeVisibleAt(1, visible);
  assert.equal(visible.length, 1);
  assert.equal(visible[0].Count, 1);
  assert.deepEqual([visible[0].Id, visible[0].InkLayerIndex, visible[0].LayerOrder], ['pre-existing', 1, 3]);
});
