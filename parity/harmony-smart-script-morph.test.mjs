import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { InkDocument, InkPoint, InkStroke, SmartScriptMode, StrokeAttributes } from '@inkcanvas/core';
import { InkController, SmartScriptMorphEvent } from '../harmony/ink/src/main/ets/InkController.ts';
import { InkTool, PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';
import { Invalidation, InkScene } from '../harmony/ink/src/main/ets/Renderer.ts';
import { morphEase, ONLINE_MORPH_MS, SELECTION_MORPH_MS, StrokeMorphs, StrokeMorphStart } from '../harmony/ink/src/main/ets/StrokeMorphAnimation.ts';
import { SmartScriptFrameDiagnostics } from '../harmony/entry/src/main/ets/pages/SmartScriptFrameDiagnostics.ts';
import { loadAdapter } from './node/arkts-adapter.mjs';

const vector = JSON.parse(readFileSync(new URL('../shared/mobile/ink-morph.json', import.meta.url), 'utf8'));

function stroke(xy, offset = 0) {
  const ink = new InkStroke(new StrokeAttributes());
  ink.restorePoints(Array.from({ length: xy.length / 2 }, (_, i) =>
    new InkPoint(xy[i * 2] + offset, xy[i * 2 + 1], vector.pressure[i % 4], vector.width[i % 4], vector.timeMs[i % 4], 15, -5, true)));
  ink.complete();
  return ink;
}

function points(ink) {
  return ink.Points.flatMap(point => [point.X, point.Y]);
}

test('Harmony morph uses shared timing and restarts from the pose already painted', () => {
  assert.equal(ONLINE_MORPH_MS, vector.onlineMs);
  assert.equal(SELECTION_MORPH_MS, vector.selectionMs);
  assert.deepEqual(vector.progress.map(morphEase), vector.easeOut);
  const from = stroke(vector.from);
  const target = stroke(vector.target);
  const redirected = stroke(vector.retarget);
  const morph = new StrokeMorphs();
  assert.equal(morph.retarget(new Map([[from, target]]), 10, true), StrokeMorphStart.Started);
  assert.deepEqual(points(morph.get(target)), vector.from);
  assert.equal(morph.advance(105), true);
  assert.equal(morph.advance(105), false);
  assert.deepEqual(points(morph.get(target)), vector.onlineHalf);
  assert.equal(morph.retarget(new Map([[target, redirected]]), 115, false), StrokeMorphStart.Retargeted);
  assert.equal(morph.get(target), undefined);
  assert.deepEqual(points(morph.get(redirected)), vector.onlineHalf);
  morph.advance(225);
  const preview = morph.get(redirected);
  assert.deepEqual(points(preview), vector.selectionHalf);
  for (const [i, p] of preview.Points.entries()) {
    assert.deepEqual(p.toArray().slice(2), [vector.pressure[i], vector.width[i], vector.timeMs[i], 15, -5, 1]);
  }
  assert.deepEqual(points(from), vector.from);
  assert.deepEqual(points(target), vector.target);
  assert.deepEqual(points(redirected), vector.retarget);
  morph.advance(335);
  assert.equal(morph.active, false);
});

test('Harmony frame diagnostics measures repaint-to-repaint time, transitions and terminal states', () => {
  const output = [];
  const trace = new SmartScriptFrameDiagnostics((...fields) => output.push(fields));
  const stages = SmartScriptMorphEvent;
  trace.event(stages.Armed, 100);
  trace.event(stages.SystemMotion, 150);
  trace.paint(152, false, false, stages.Interrupted);
  trace.event(stages.Online, 170);
  trace.paint(172, true, true, null);
  trace.paint(172, true, false, null);
  trace.paint(219, true, true, null);
  trace.event(stages.SelectionRetarget, 241);
  trace.paint(244, true, true, null);
  trace.paint(460, false, false, stages.Finished);
  trace.paint(461, false, false, stages.Interrupted);
  assert.deepEqual(output, [
    ['armed', 0, 0, false], ['system-motion-reduced', 0, 0, false], ['online-started', 0, 0, false],
    ['retargeted', 3, 69, true], ['selection-retargeted', 0, 0, false], ['finished', 2, 216, false]
  ]);
});

test('Harmony morph resamples arc length, invalidates edited strokes and bounds dense edits', () => {
  const morph = new StrokeMorphs();
  const target = stroke(vector.target);
  morph.retarget(new Map([[stroke([0, 0, 10, 0, 10, 20]), target]]), 100, true);
  assert.deepEqual(points(morph.get(target)), [0, 0, 10, 0, 10, 10, 10, 20]);
  target.restorePoints(target.Points);
  morph.advance(120);
  assert.equal(morph.active, false);
  const requests = new Map(Array.from({ length: 65 }, (_, i) => [stroke(vector.from, i), stroke(vector.target, i)]));
  morph.retarget(requests, 120, false);
  assert.equal(morph.active, false);
  const long = Array.from({ length: 512 }, (_, i) => i);
  const manyPoints = new Map(Array.from({ length: 17 }, (_, i) => [stroke(long), stroke(long, i + 1)]));
  morph.retarget(manyPoints, 130, false);
  assert.equal([...manyPoints.values()].filter(ink => morph.get(ink) !== undefined).length, 16);
  morph.clear();
  assert.equal(morph.active, false);
});

test('Harmony online ink commits canonical geometry and history before starting a visual transition', () => {
  const fixtures = JSON.parse(readFileSync(new URL('../shared/mobile/ink-reference.json', import.meta.url), 'utf8'));
  const input = fixtures.smartScript.cases.find(item => item.id === 'mixed-strong').strokes;
  const controller = new InkController();
  controller.RecognizeShapes = false;
  controller.SmartScriptMode = SmartScriptMode.Strong;
  controller.SmartScriptMorphTime = () => 400;
  for (let i = 0; i < input.length; i++) {
    const packet = ([x, y, p, , time, hardware, tiltX, tiltY]) => new PointerSample(
      1, x, y, p, 0, 0, PointerKind.Pen, i * 200 + time, false, false, tiltX, tiltY, hardware);
    const samples = input[i].points;
    controller.onPointerDown(packet(samples[0]));
    for (const sample of samples.slice(1)) controller.onPointerMove(packet(sample));
    controller.onPointerUp(packet(samples.at(-1)));
  }
  const committed = controller.Document.Strokes.slice();
  assert.ok(committed.some(ink => controller.SmartScriptMorphs.get(ink) !== undefined));
  assert.equal(controller.History.UndoCount, committed.length);
  controller.Undo();
  assert.equal(controller.SmartScriptMorphs.active, false);
  controller.Redo();
  assert.deepEqual(controller.Document.Strokes, committed);
  assert.equal(controller.SmartScriptMorphs.active, false);
});

test('Harmony selection publishes morphs before repaint, with immediate fallback and cancellation on page or tool changes', () => {
  const controller = new InkController();
  const letters = Array.from({ length: 3 }, (_, i) => stroke(vector.target, i * 100));
  controller.Document.addRange(letters);
  controller.Tool = InkTool.Select;
  controller.SelectAll();
  controller.SmartScriptMorphTime = () => 100;
  let atRepaint = false;
  controller.SelectionChanged = () => {
    atRepaint = controller.Selection.some(ink => controller.SmartScriptMorphs.get(ink) !== undefined);
  };
  assert.equal(controller.AdjustSelectionSpacing(1.4), true);
  assert.equal(atRepaint, true);
  assert.equal(controller.History.UndoCount, 1);
  controller.Tool = InkTool.Eraser;
  assert.equal(controller.SmartScriptMorphs.active, false);
  controller.Undo();
  controller.Tool = InkTool.Select;
  controller.SelectAll();
  assert.equal(controller.AdjustSelectionSpacing(1.4), true);
  assert.equal(controller.SmartScriptMorphs.active, true);
  controller.BindDocument(new InkDocument());
  assert.equal(controller.SmartScriptMorphs.active, false);
  controller.Document.addRange(letters);
  controller.SelectAll();
  controller.SmartScriptMorphTime = () => null;
  assert.equal(controller.AdjustSelectionSpacing(1.4), true);
  assert.equal(controller.SmartScriptMorphs.active, false);
});

test('Harmony morph ticks redraw just dirty coverage and keep strokes and rasters in original layer order', async () => {
  const { CanvasInkRenderer } = await loadAdapter(
    new URL('../harmony/platform/src/main/ets/rendering/CanvasInkRenderer.ets', import.meta.url), {});
  const calls = [];
  const noop = new Proxy({}, { get: (target, name) => target[name] ?? (() => {}) });
  const context = new Proxy({ fillStyle: '',
    clearRect(...args) { calls.push(['clear', ...args]); },
    fill() { calls.push(['ink', this.fillStyle]); },
    rect(...args) { calls.push(['clip', ...args]); },
    drawImage() { calls.push(['photo']); }
  }, { get: (target, name) => target[name] ?? (() => {}) });
  const renderer = new CanvasInkRenderer(context, noop);
  renderer.resize(320, 660);
  const triangle = (x, color) => ({ Color: color, Contours: [[x, 20, x + 12, 38, x + 12, 20]] });
  const scene = new InkScene();
  const background = triangle(15, 0xFFFF0000), initial = triangle(20, 0xFF00FF00), distant = triangle(210, 0xFF0000FF);
  const bitmap = { Before: 1, Pixels: {}, Left: 15, Top: 16, Width: 60, Height: 55, Alpha: 1, Transform: null };
  const rasters = [bitmap];
  scene.Committed = [background, triangle(26, 0xFF00FF00), distant];
  renderer.render(scene, Invalidation.full(), rasters);
  calls.length = 0;
  const poses = new Map([[1, initial]]);
  assert.equal(renderer.prepareLocalMorph(scene.Committed, rasters, scene.View, poses), true);
  renderer.render(scene, Invalidation.full(), rasters, poses);
  assert.deepEqual(calls.map(call => call[0]), ['clear', 'clip', 'ink', 'photo', 'ink']);
  assert.deepEqual(calls[0], ['clear', 15, 15, 28, 28]);
  assert.deepEqual(calls[1].slice(1), calls[0].slice(1));
  calls.length = 0;
  renderer.render(scene, Invalidation.full(), rasters);
  assert.deepEqual(calls.map(call => call[0]), ['clear', 'clip', 'ink', 'photo', 'ink']);
  calls.length = 0;
  scene.View = [1, 0, 0, 1, 2, 0];
  renderer.render(scene, Invalidation.full(), rasters);
  assert.deepEqual(calls.map(call => call[0]), ['clear', 'ink', 'photo', 'ink', 'ink']);
  assert.deepEqual(calls[0], ['clear', 0, 0, 320, 660]);
});
