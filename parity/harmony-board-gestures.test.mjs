import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { BoardViewportPinch } from '../harmony/core/src/main/ets/ink/TwoFingerManipulator.ts';
import { resolvePivot } from '../harmony/core/src/main/ets/ink/MatrixTransformCenter.ts';
import { identityMatrix, matrixFromArray, matrixToArray, transformPointByMatrix }
  from '../harmony/core/src/main/ets/math/Matrix3x2.ts';
import { Rect } from '../harmony/core/src/main/ets/ink/InkStroke.ts';
import { InkController } from '../harmony/ink/src/main/ets/InkController.ts';
import { InkTool, PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';

const shared = JSON.parse(readFileSync(new URL('./vectors/pivot.json', import.meta.url), 'utf8'));
const options = { allowZoom: true, allowTranslate: true, allowRotation: true, minScale: 0.2, maxScale: 8, zoomDeadZone: 2 };

function samePoint(actual, x, y) {
  assert.ok(Math.abs(actual.X - x) < 1e-8, `${actual.X} != ${x}`);
  assert.ok(Math.abs(actual.Y - y) < 1e-8, `${actual.Y} != ${y}`);
}

test('all three shared anchors hold their document point through simultaneous zoom, pan and rotation', () => {
  const view = matrixFromArray([0, 2, -2, 0, 28, 40]);
  for (const entry of shared.cases) {
    const { X: x, Y: y } = resolvePivot(...entry.input);
    assert.deepEqual({ X: x, Y: y }, entry.expected);
    const worldX = (y - 40) / 2, worldY = (28 - x) / 2;
    const pinch = new BoardViewportPinch(view, x, y, 50, 150, 150, 150, options);
    const result = pinch.transform(110, 42, 110, 242);
    samePoint(transformPointByMatrix(result, worldX, worldY), x + 10, y - 8);
    samePoint(transformPointByMatrix(result, worldX + 1, worldY), x + 6, y - 8);
  }
});

test('board viewport zoom retains limits and the last reliable geometry when contacts coincide', () => {
  const zoom = { ...options, allowTranslate: false, allowRotation: false };
  const pinch = new BoardViewportPinch(identityMatrix(), 100, 150, 50, 150, 150, 150, zoom);
  const large = pinch.transform(50, 170, 25000, 170);
  assert.equal(large.M11, 8);
  assert.equal(large.M12, 0);
  samePoint(transformPointByMatrix(large, 100, 150), 100, 150);
  assert.deepEqual(matrixToArray(pinch.transform(57, 180, 57, 180)), matrixToArray(large));
  assert.equal(pinch.transform(50, 170, 56, 170).M11, .2);
  assert.deepEqual(matrixToArray(pinch.transform(50, 150, 150, 150)), matrixToArray(identityMatrix()));

  const pan = new BoardViewportPinch(identityMatrix(), 100, 150, 50, 150, 150, 150,
    { ...options, allowZoom: false, allowRotation: false });
  assert.deepEqual(matrixToArray(pan.transform(110, 42, 110, 242)), [1, 0, 0, 1, 10, -8]);
});

function contact(id, x, y, time, kind = PointerKind.Touch) {
  return new PointerSample(id, x, y, .6, 0, 0, kind, time);
}

test('whiteboard input pins actual content even with no selection and writes the next pen stroke in world coordinates', () => {
  for (const option of [0, 1, 2]) {
    for (const empty of [false, true]) {
      const controller = new InkController();
      const view = matrixFromArray([2, 0, 0, 2, -20, 30]);
      controller.ViewCenter.X = 180;
      controller.ViewCenter.Y = 300;
      controller.ViewTransform = view;
      controller.TransformCenterOption = option;
      controller.ConfigureGestures(true, true, true);
      controller.MultiTouchEnabled = false;
      let queries = 0;
      controller.GetBoardViewportBounds = () => {
        queries++;
        return empty ? Rect.empty() : new Rect(-20, -10, 50, 30);
      };
      const worldPoint = option === 2 ? [60, 60] : option === 1 && !empty ? [15, 10] : [100, 135];
      const original = transformPointByMatrix(view, ...worldPoint);
      controller.onPointerDown(contact(1, 50, 150, 0));
      controller.onPointerDown(contact(2, 150, 150, 8));
      controller.onPointerMove(contact(1, 110, 42, 16));
      controller.onPointerMove(contact(2, 110, 242, 24));
      samePoint(transformPointByMatrix(controller.ViewTransform, ...worldPoint), original.X + 10, original.Y - 8);
      assert.ok(controller.IsViewManipulating);
      assert.equal(queries, option === 1 ? 1 : 0);

      const finalView = controller.ViewTransform;
      controller.onPointerCanceled(contact(1, 209, 200, 30));
      controller.onPointerUp(contact(2, 110, 242, 36));
      assert.equal(controller.ViewTransform, finalView);
      assert.equal(controller.IsViewManipulating, false);
      assert.equal(controller.Tool, InkTool.Pen);
      assert.equal(controller.Document.Count, 0);
      assert.equal(controller.History.UndoCount, 0);

      const start = transformPointByMatrix(finalView, 21, -18);
      const end = transformPointByMatrix(finalView, 43, 11);
      controller.onPointerDown(contact(7, start.X, start.Y, 40, PointerKind.Pen));
      controller.onPointerMove(contact(7, end.X, end.Y, 52, PointerKind.Pen));
      controller.onPointerUp(contact(7, end.X, end.Y, 56, PointerKind.Pen));
      const stroke = controller.Document.Strokes[0];
      samePoint(stroke.Points[0], 21, -18);
      samePoint(stroke.Points.at(-1), 43, 11);
    }
  }
});

test('board pinch preserves a third contact and rebases a replacement without a jump', () => {
  const controller = new InkController();
  controller.MultiTouchEnabled = false;
  controller.GetBoardViewportBounds = () => Rect.empty();
  controller.onPointerDown(contact(1, 50, 150, 0));
  controller.onPointerDown(contact(2, 150, 150, 8));
  controller.onPointerMove(contact(2, 170, 150, 15));
  const before = matrixToArray(controller.ViewTransform);
  controller.onPointerDown(contact(3, 220, 260, 18));
  controller.onPointerMove(contact(3, 250, 270, 24));
  assert.deepEqual(matrixToArray(controller.ViewTransform), before);
  controller.onPointerUp(contact(1, 50, 150, 32));
  assert.deepEqual(matrixToArray(controller.ViewTransform), before);
  controller.onPointerMove(contact(3, 280, 300, 43));
  assert.notDeepEqual(matrixToArray(controller.ViewTransform), before);
  controller.onPointerUp(contact(2, 170, 150, 50));
  controller.onPointerUp(contact(3, 280, 300, 60));
  assert.equal(controller.Document.Count, 0);
});
