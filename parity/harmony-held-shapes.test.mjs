import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { InkController, InkTool, PointerKind, PointerSample } from '@inkcanvas/ink';
import { TaperKind, matrixFromArray, InkColor } from '@inkcanvas/core';
import { createDefaultSettings } from '../harmony/core/src/main/ets/settings/AppSettings.ts';
import { parseSettings, stringifySettings } from '../harmony/core/src/main/ets/persistence/SettingsCodec.ts';
import { RecognizedShape, recognizeHeld, adjustHeldRecognition } from '../harmony/core/src/main/ets/recognition/ShapeRecognizer.ts';

const fixture = JSON.parse(readFileSync(new URL('../shared/mobile/held-shapes.json', import.meta.url), 'utf8'));
const source = id => fixture.cases.find(example => example.id === id).strokes;
const points = strokes => strokes.map(stroke => stroke.map(([X, Y]) => ({ X, Y })));

test('Harmony held geometry matches all Windows positives and negatives, including dense stationary points', () => {
  assert.equal(fixture.cases.length, 20);
  for (const item of fixture.cases) {
    const shape = recognizeHeld(points(item.strokes));
    assert.equal(shape.kind, item.kind, item.id);
    assert.ok([shape.centerX, shape.centerY, shape.radiusX, shape.radiusY,
      ...shape.corners.flatMap(point => [point.X, point.Y])].every(Number.isFinite), item.id);
  }
  const invalid = [[{ X: 0, Y: Infinity }, { X: 120, Y: 100 }]];
  assert.equal(recognizeHeld(invalid).kind, RecognizedShape.None);
  assert.equal(recognizeHeld([Array(8193).fill({ X: 50, Y: 60 })]).kind, RecognizedShape.None);
});

test('Harmony drag uses stable anchors for fitted lines, round shapes, quadrilaterals and axes', () => {
  const start = recognizeHeld(points(source('sparse-line')));
  const [begin, end] = start.corners;
  const extended = adjustHeldRecognition(start, end, { X: end.X + 30, Y: end.Y - 20 });
  assert.deepEqual(extended.corners[0], begin);
  assert.deepEqual(extended.corners[1], { X: end.X + 30, Y: end.Y - 20 });
  assert.deepEqual(adjustHeldRecognition(start, end, end).corners, start.corners);

  const circle = recognizeHeld(points(source('loop-circle')));
  const anchor = { X: circle.centerX + circle.radiusX, Y: circle.centerY };
  const scaled = adjustHeldRecognition(circle, anchor, { X: circle.centerX + 2 * circle.radiusX, Y: circle.centerY });
  assert.ok(Math.abs(scaled.radiusX - circle.radiusX * 2) < 1e-9);
  assert.equal(scaled.centerX, circle.centerX);
  assert.equal(scaled.centerY, circle.centerY);

  for (const id of ['rotated-rectangle', 'parallelogram']) {
    const quad = recognizeHeld(points(source(id)));
    const [active, , fixed] = quad.corners;
    const changed = adjustHeldRecognition(quad, active,
      { X: fixed.X + (active.X - fixed.X) * 1.5, Y: fixed.Y + (active.Y - fixed.Y) * 1.5 });
    assert.deepEqual(changed.corners[2], fixed, id);
    assert.ok(Math.abs(changed.corners[0].X - fixed.X) > Math.abs(active.X - fixed.X), id);
    assert.equal(changed.kind, quad.kind, id);
  }
  for (const id of ['crossing-axes', 'complete-wireframe']) {
    const geometry = recognizeHeld(points(source(id)));
    const end = geometry.corners[0];
    const moved = adjustHeldRecognition(geometry, end, { X: end.X - 40, Y: end.Y - 40 });
    assert.equal(moved.corners.length, geometry.corners.length);
    assert.notDeepEqual(moved.corners, geometry.corners);
  }
});

function board() {
  let now = 0;
  const ink = new InkController();
  const config = createDefaultSettings().inkToShape;
  ink.ConfigureShapeRecognition(config);
  ink.BoardHoldRecognition = true;
  let due = Infinity;
  let fit = null;
  ink.ShapeHoldChanged = () => {
    fit = ink.PendingShapeHoldCallback();
    due = fit === null ? Infinity : now + ink.RecognitionHoldMs;
  };
  const p = (x, y, id = 1, pressure = .6) => new PointerSample(id, x, y, pressure, 0, 0, PointerKind.Pen,
    now, false, false, 8, 13, true);
  const draw = (line, finish = true) => {
    let last;
    for (const [i, [x, y]] of line.entries()) {
      now += 15;
      last = p(x, y);
      if (!i) ink.onPointerDown(last);
      else ink.onPointerMove(last);
    }
    if (finish) ink.onPointerUp(last);
    return last;
  };
  const advance = ms => {
    now += ms;
    if (now >= due) fit?.();
  };
  return { ink, config, p, draw, advance };
}

test('a whiteboard hold previews without writing, drags the endpoint, and undoes to the pressure stroke', () => {
  const { ink, draw, advance, p } = board();
  const first = draw(source('sparse-line')[0], false);
  assert.equal(ink.RecognitionHoldMs, 450);
  assert.ok(ink.PendingShapeHoldCallback());
  advance(449);
  assert.equal(ink.ShapePreview.length, 0);
  advance(1);
  assert.equal(ink.Document.Count, 0);
  assert.equal(ink.History.UndoCount, 0);
  assert.equal(ink.ShapePreview.length, 1);
  assert.equal(ink.HasHeldShapePreview, true);
  assert.equal(ink.PendingShapeHoldCallback(), null);
  const original = ink.ActiveStroke;
  const oldEnd = ink.ShapePreview[0].Points.at(-1);
  const moved = p(first.X + 128, first.Y - 50);
  ink.onPointerMove(moved);
  const newEnd = ink.ShapePreview[0].Points.at(-1);
  assert.ok(Math.abs(newEnd.X - oldEnd.X - 128) < 1e-6);
  assert.ok(Math.abs(newEnd.Y - oldEnd.Y + 50) < 1e-6);
  assert.equal(original.Count, 2);
  ink.onPointerUp(moved);
  assert.equal(ink.HasHeldShapePreview, false);
  assert.equal(ink.Document.Count, 1);
  const shape = ink.Document.Strokes[0];
  assert.equal(shape.IsRecognizedShape, true);
  assert.notEqual(shape.ShapeSource, null);
  assert.ok(Math.abs(shape.Points.at(-1).X - newEnd.X) < 1e-6);
  ink.Undo();
  assert.equal(ink.Document.Strokes[0], original);
  assert.ok(original.Points.every(point => point.HasPressure && point.Pressure === .6 && point.TiltX === 8));
  ink.Redo();
  assert.equal(ink.Document.Strokes[0], shape);
});

test('brief lifts, settings, view changes, and canceled input keep the original stroke', () => {
  for (const action of ['brief', 'disabled', 'view', 'canceled', 'wash', 'highlighter']) {
    const { ink, config, draw, advance, p } = board();
    if (action === 'disabled') ink.ConfigureShapeRecognition({ ...config, isInkToShapeEnabled: false });
    if (action === 'wash') ink.CurrentAttributes.TaperKind = TaperKind.InkWash;
    if (action === 'highlighter') ink.Tool = InkTool.Highlighter;
    const last = draw(source('sparse-line')[0], false);
    advance(action === 'brief' ? 200 : 500);
    if (action === 'view') ink.ViewTransform = matrixFromArray([2, 0, 0, 2, 0, 0]);
    if (action === 'view') assert.equal(ink.ShapePreview.length, 0);
    ink.onPointerUp(p(last.X, last.Y), action === 'canceled');
    assert.equal(ink.HasHeldShapePreview, false, action);
    assert.equal(ink.Document.Count, 1, action);
    assert.equal(ink.Document.Strokes[0].IsRecognizedShape, false, action);
  }
  const { ink, draw } = board();
  draw(source('loop-circle')[0]);
  assert.equal(ink.Document.Strokes[0].IsRecognizedShape, true, 'fast closed-round recognition is preserved');
  const next = board();
  next.draw(source('rectangle')[0]);
  assert.equal(next.ink.Document.Strokes[0].IsRecognizedShape, false, 'polygons require an actual hold');
});

test('axis and cube previews replace only live same-layer, same-color sources and persist editable groups', () => {
  for (const [id, expected] of [['crossing-axes', RecognizedShape.CoordinateAxes], ['complete-wireframe', RecognizedShape.Cube]]) {
    const { ink, config, draw, advance } = board();
    const strokes = source(id);
    let last;
    for (const [i, line] of strokes.entries()) last = draw(line, i < strokes.length - 1);
    advance(460);
    assert.equal(ink.HasHeldShapePreview, true, id);
    assert.equal(ink.Document.Count, strokes.length - 1, id);
    const rawBefore = ink.Document.Strokes.slice();
    assert.ok(rawBefore.every(stroke => ink.IsHeldRecognitionSource(stroke)), id);
    ink.onPointerUp(last);
    const replacements = ink.Document.Strokes;
    assert.equal(replacements.length, expected === RecognizedShape.Cube ? 12 : 2, id);
    assert.ok(replacements.every(shape => shape.IsRecognizedShape && shape.ShapeSource), id);
    assert.equal(new Set(replacements.map(shape => shape.ShapeSource.GroupId)).size, 1, id);
    ink.Undo();
    assert.equal(ink.Document.Count, strokes.length, id);
    assert.deepEqual(ink.Document.Strokes.slice(0, rawBefore.length), rawBefore, id);

    const disabled = board();
    disabled.ink.ConfigureShapeRecognition({ ...config, RecognizeAxes: expected !== RecognizedShape.CoordinateAxes,
      RecognizeCube: expected !== RecognizedShape.Cube });
    for (const [i, line] of strokes.entries()) disabled.draw(line, i < strokes.length - 1);
    disabled.advance(460);
    assert.ok(!disabled.ink.Document.Strokes.some(item => disabled.ink.IsHeldRecognitionSource(item)), id);
  }

  const { ink, draw, advance } = board();
  const axes = source('crossing-axes');
  draw(axes[0]);
  const previous = ink.Document.Strokes[0];
  ink.CurrentAttributes.Color = InkColor.fromPackedArgb(0xff4b90e9);
  draw(axes[1], false);
  advance(460);
  assert.equal(ink.IsHeldRecognitionSource(previous), false);
});

test('Harmony persists the independent shape class and pause settings', () => {
  const settings = createDefaultSettings();
  settings.inkToShape.HoldMilliseconds = 900;
  settings.inkToShape.RecognizeCube = false;
  settings.inkToShape.RecognizeAxes = false;
  settings.inkToShape.RecognizePolygons = true;
  const loaded = parseSettings(stringifySettings(settings));
  assert.deepEqual(loaded.inkToShape, settings.inkToShape);
  const { ink, draw, advance } = board();
  ink.ConfigureShapeRecognition(loaded.inkToShape);
  draw(source('sparse-line')[0], false);
  advance(899);
  assert.equal(ink.HasHeldShapePreview, false);
  advance(1);
  assert.equal(ink.HasHeldShapePreview, true);
});
