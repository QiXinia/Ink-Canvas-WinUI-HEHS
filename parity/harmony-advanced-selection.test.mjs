import assert from 'node:assert/strict';
import test from 'node:test';
import { readFileSync } from 'node:fs';
import { Point2, Rect, identityMatrix, matrixToArray, matrixFromArray, transformPointByMatrix } from '@inkcanvas/core';
import { InkController, InkTool, PointerKind, PointerSample } from '@inkcanvas/ink';
import { InkPoint, InkStroke, StrokeAttributes } from '@inkcanvas/core';
import { AdvancedSelectionMode as Mode, AdvancedSelectionState, AdvancedSelectionSession } from
  '../harmony/ink/src/main/ets/AdvancedSelection.ts';

const reference = JSON.parse(readFileSync(new URL('../shared/mobile/selection-transforms.json', import.meta.url), 'utf8'));
const modes = { rotate: Mode.Rotate, point: Mode.PointReflection, axis: Mode.AxisReflection };
const point = values => values ? new Point2(...values) : null;
for (const sample of reference.cases) {
  test(`Harmony advanced transform agrees with Windows · ${sample.name}`, () => {
    const state = new AdvancedSelectionState(modes[sample.mode], point(sample.first), point(sample.second), sample.angle ?? 0);
    assert.equal(state.CanApply, sample.canApply);
    matrixToArray(state.Matrix).forEach((n, i) => assert.ok(Math.abs(n - sample.matrix[i]) < 0.0002, `${i}: ${n}`));
  });
}

test('axis works from distinct taps, creation drag, moving a marker, and translating the line', () => {
  const view = matrixFromArray([2, 0, 0, 2, -20, -30]);
  const session = new AdvancedSelectionSession(Mode.AxisReflection, new Rect(0, 0, 200, 100));
  const at = (id, a, b = a, canceled = false) => {
    session.begin(id, point(a), view);
    session.move(id, point(b), view, false);
    session.finish(id, point(b), view, false, canceled);
  };
  at(1, [10, 10]);
  assert.equal(session.CanApply, false);
  at(2, [10, 90]);
  assert.equal(session.CanApply, true);
  at(3, [10, 55], [30, 55]);
  assert.deepEqual(session.State.First, point([30, 10]));
  assert.deepEqual(session.State.Second, point([30, 90]));
  at(4, [30, 90], [50, 90]);
  assert.deepEqual(session.State.Second, point([50, 90]));
  at(5, [70, 10], [120, 13], true);
  assert.deepEqual(session.State.Second, point([50, 90]));
  at(6, [70, 10], [72, 10]);
  assert.equal(session.CanApply, false);
  at(7, [24, 10], [95, 10]);
  assert.equal(session.CanApply, true);
  assert.deepEqual(session.State.First, point([70, 10]));
  assert.deepEqual(session.State.Second, point([95, 10]));
});

test('rotation can take the selection center, a tapped center, numbers, and a cancelable fixed-screen handle', () => {
  const bounds = new Rect(80, 230, 160, 310);
  const view = identityMatrix();
  const session = new AdvancedSelectionSession(Mode.Rotate, bounds);
  assert.equal(session.CanApply, false);
  assert.equal(session.setAngle(75), true);
  assert.equal(session.CanApply, false);
  assert.equal(session.useSelectionCenter(), true);
  assert.deepEqual(session.State.First, point([120, 270]));
  session.begin(1, point([10, 35]), view);
  session.finish(1, point([10, 35]), view, false, false);
  assert.deepEqual(session.State.First, point([10, 35]));
  assert.equal(session.setAngle(0), true);
  const guide = session.rotationHandle(view);
  session.begin(2, guide, view);
  const quarter = new Point2(10 - (guide.Y - 35), 35 + guide.X - 10);
  session.move(2, quarter, view, true);
  assert.equal(session.State.Angle, 90);
  assert.equal(session.CanApply, false, 'preview can be changed but cannot be applied while a reference is being dragged');
  assert.equal(session.finish(2, quarter, view, true, true), true);
  assert.equal(session.State.Angle, 0);
  session.setAngle(-30);
  assert.deepEqual(transformPointByMatrix(session.State.Matrix, 10, 35), point([10, 35]));
});

test('the controller gates preview, keeps original ink and layer order until applying, and commits exactly one edit', () => {
  const controller = new InkController();
  const selected = new InkStroke(new StrokeAttributes());
  selected.restorePoints([new InkPoint(60, 50, 0.75, 2), new InkPoint(80, 50, 0.5, 3)]);
  selected.InkLayerIndex = 1;
  selected.LayerOrder = 24;
  const base = selected.cloneAsNew();
  base.InkLayerIndex = 0;
  base.LayerOrder = 12;
  controller.Document.restoreInkLayers(2);
  controller.Document.addRange([base, selected]);
  assert.ok(controller.SetActiveInkLayer(1));
  controller.Tool = InkTool.Select;
  controller.SelectAll();
  assert.deepEqual(controller.Selection, [selected]);
  assert.equal(controller.BeginAdvancedSelection(Mode.PointReflection), false);
  controller.AdvancedSelectionEnabled = true;
  assert.ok(controller.BeginAdvancedSelection(Mode.PointReflection));
  const sample = new PointerSample(1, 100, 100, 0.5, 0, 0, PointerKind.Touch, 1);
  controller.onPointerDown(sample);
  assert.equal(controller.CanApplyAdvancedSelection, false);
  controller.onPointerUp(sample);
  assert.equal(controller.CanApplyAdvancedSelection, true);
  const coords = stroke => stroke.Points.map(p => [p.X, p.Y, p.Pressure, p.Width]);
  const original = [[60, 50, .75, 2], [80, 50, .5, 3]];
  assert.deepEqual(coords(selected), original);
  assert.equal(controller.History.UndoCount, 0);
  assert.ok(controller.CommitAdvancedSelection());
  assert.deepEqual(coords(selected), [[140, 150, .75, 2], [120, 150, .5, 3]]);
  assert.deepEqual(coords(base), original);
  assert.deepEqual([base.LayerOrder, selected.LayerOrder], [12, 24]);
  assert.equal(controller.History.UndoCount, 1);
  controller.Undo();
  assert.deepEqual(coords(selected), original);
  controller.Redo();
  assert.equal(selected.Points[0].X, 140);
  assert.ok(controller.BeginAdvancedSelection(Mode.PointReflection));
  controller.onPointerDown(sample);
  controller.AdvancedSelectionEnabled = false;
  controller.onPointerUp(sample);
  assert.equal(controller.AdvancedSelection, null);
  assert.deepEqual(controller.Selection, [selected]);
  assert.equal(controller.History.UndoCount, 1);
});
