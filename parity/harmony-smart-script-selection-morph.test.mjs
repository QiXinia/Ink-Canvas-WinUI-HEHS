import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { identityMatrix, InkPoint, InkStroke, Rect, StrokeAttributes } from '@inkcanvas/core';
import { InkController } from '../harmony/ink/src/main/ets/InkController.ts';
import { InkTool, PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';

function stroke(left, top, width = 50, height = 60) {
  const ink = new InkStroke(new StrokeAttributes());
  ink.restorePoints(Array.from({ length: 12 }, (_, i) => new InkPoint(left + width * i / 11, top + height * i / 11, .5, 2, i)));
  ink.IsCompleted = true;
  return ink;
}

function inkAt(controller) {
  return controller.Document.Strokes.map(item => item.Points.map(point => point.toArray()));
}

function pointer(x, y, time, ctrl = false) {
  return new PointerSample(1, x, y, 0.5, 0, 0, PointerKind.Mouse, time, false, ctrl);
}

test('Harmony selection box and handles follow the animated hull while saved points stay final', () => {
  const controller = new InkController();
  const before = stroke(60, 80);
  const after = stroke(180, 80);
  controller.Document.add(after);
  controller.SelectAll();
  controller.SmartScriptMorphs.retarget(new Map([[before, after]]), 50, false);
  const final = inkAt(controller);
  assert.equal(controller.HasAnimatedSelection, true);
  assert.equal(controller.DisplaySelectionBounds.Right, before.bounds().Right);
  assert.equal(controller.selectionFrameSummary(true).Bounds[2], before.bounds().Right);
  assert.equal(controller.selectionScreenHandles(true)[2].X, before.bounds().Right);
  assert.equal(controller.selectionScreenHandles()[2].X, after.bounds().Right);
  controller.SmartScriptMorphs.advance(160);
  assert.ok(Math.abs(controller.DisplaySelectionBounds.Right - (before.bounds().Right + 105)) < 1e-8);
  assert.deepEqual(inkAt(controller), final);
  controller.SmartScriptMorphs.advance(270);
  assert.equal(controller.HasAnimatedSelection, false);
  assert.equal(controller.DisplaySelectionBounds.Right, after.bounds().Right);
});

test('Harmony picks a displayed corner, finishes its morph and resizes the committed selection by the pointer delta', () => {
  const controller = new InkController();
  const before = stroke(60, 80);
  const after = stroke(180, 80);
  controller.Document.add(after);
  controller.SelectAll();
  const final = inkAt(controller);
  const canonicalRight = controller.SelectionBounds.Right;
  const canonicalBottom = controller.SelectionBounds.Bottom;
  controller.SmartScriptMorphs.retarget(new Map([[before, after]]), 0, false);
  const corner = controller.selectionScreenHandles(true)[2];
  controller.onPointerDown(pointer(corner.X, corner.Y, 1));
  assert.equal(controller.SmartScriptMorphs.active, false);
  assert.deepEqual(inkAt(controller), final);
  controller.onPointerMove(pointer(corner.X + 20, corner.Y + 14, 20));
  controller.onPointerUp(pointer(corner.X + 20, corner.Y + 14, 25));
  assert.equal(controller.History.UndoCount, 1);
  assert.ok(controller.SelectionBounds.Right > canonicalRight + 18);
  assert.ok(controller.SelectionBounds.Bottom > canonicalBottom + 12);
  const resized = inkAt(controller);
  controller.Undo();
  assert.deepEqual(inkAt(controller), final);
  controller.Redo();
  assert.deepEqual(inkAt(controller), resized);
});

test('Harmony a control-click on visible ink during a morph does not hit the undisplayed destination', () => {
  const controller = new InkController();
  const drawn = stroke(60, 80);
  const canonical = stroke(180, 80);
  controller.Document.add(canonical);
  controller.SelectAll();
  controller.SmartScriptMorphs.retarget(new Map([[drawn, canonical]]), 0, false);
  controller.onPointerDown(pointer(205, 110, 5, true));
  controller.onPointerUp(pointer(205, 110, 6, true));
  assert.ok(controller.Selection.includes(canonical));
  controller.SelectAll();
  controller.SmartScriptMorphs.retarget(new Map([[drawn, canonical]]), 11, false);
  controller.onPointerDown(pointer(85, 110, 15, true));
  controller.onPointerUp(pointer(85, 110, 16, true));
  assert.equal(controller.HasSelection, false);
});

test('Harmony responsive tools use the same displayed bounds and keep nonanimating selected assets in the union', () => {
  const controller = new InkController();
  const before = stroke(60, 80);
  const after = stroke(260, 80);
  const asset = { getFrame: () => ({ Bounds: new Rect(120, 140, 190, 180), Transform: identityMatrix() }),
    isPresent: () => true };
  controller.Document.add(after);
  controller.GetSelectableElements = () => [asset];
  controller.SelectAll();
  controller.SmartScriptMorphs.retarget(new Map([[before, after]]), 0, false);
  assert.deepEqual(controller.selectionFrameSummary(true).Bounds, [before.bounds().Left, before.bounds().Top, 190, 180]);
  const corners = controller.selectionScreenHandles(true).slice(0, 4);
  assert.equal(Math.min(...corners.map(point => point.X)), before.bounds().Left);
  assert.equal(Math.max(...corners.map(point => point.X)), 190);
  controller.SmartScriptMorphs.advance(220);
  assert.deepEqual(controller.selectionFrameSummary(true).Bounds, [120, after.bounds().Top, after.bounds().Right, 180]);
  const index = readFileSync(new URL('../harmony/entry/src/main/ets/pages/Index.ets', import.meta.url), 'utf8');
  assert.match(index, /updateSelectionToolbarPosition\(handles: HandlePoint\[\] = this\.controller\.selectionScreenHandles\(this\.boardOpen\)\)/);
  assert.match(index, /animatedSelection \|\| this.animatedSelectionToolbar\)\) this.updateSelectionToolbarPosition\(\)/);
});

test('Harmony rapid spacing changes start from the last visible box, then one undo restores the prior canonical spacing', () => {
  const controller = new InkController();
  controller.Document.addRange([stroke(20, 80), stroke(120, 80), stroke(220, 80)]);
  controller.SelectAll();
  let now = 40;
  controller.SmartScriptMorphTime = () => now;
  assert.equal(controller.AdjustSelectionSpacing(1.4), true);
  const wide = inkAt(controller);
  controller.SmartScriptMorphs.advance(100);
  const displayed = controller.DisplaySelectionBounds.Right;
  now = 110;
  assert.equal(controller.AdjustSelectionSpacing(0.85), true);
  assert.ok(Math.abs(controller.DisplaySelectionBounds.Right - displayed) < 1e-8);
  assert.notDeepEqual(inkAt(controller), wide);
  controller.Undo();
  assert.deepEqual(inkAt(controller), wide);
  assert.equal(controller.HasAnimatedSelection, false);
  assert.equal(controller.Tool, InkTool.Select);
});
