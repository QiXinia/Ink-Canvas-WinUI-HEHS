import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { InkStroke, StrokeAttributes, matrixFromArray } from '@inkcanvas/core';
import { InkController, InkEraserMode, InkTool, PointerKind, PointerSample } from '@inkcanvas/ink';

function stroke(x0, y0, x1, y1, layer = 0) {
  const value = new InkStroke(new StrokeAttributes());
  value.InkLayerIndex = layer;
  value.addPoint(x0, y0);
  value.addPoint(x1, y1);
  value.complete();
  return value;
}

function page() {
  const controller = new InkController();
  const hit = stroke(5, 20, 45, 20);
  const outside = stroke(7, 58, 50, 58);
  const backgroundInk = stroke(12, 24, 30, 24, 1);
  controller.Document.addRange([hit, outside, backgroundInk]);
  controller.ViewTransform = matrixFromArray([2, 0, 0, 2, 55, 17]);
  controller.Tool = InkTool.Eraser;
  controller.EraserMode = InkEraserMode.Lasso;
  let time = 0;
  const p = (x, y, id = 1, kind = PointerKind.Pen) => new PointerSample(id, x * 2 + 55, y * 2 + 17, .5, 0, 0, kind, ++time);
  const path = [p(15, 10), p(38, 10), p(38, 34), p(15, 34)];
  return { controller, hit, outside, backgroundInk, path, p };
}

test('board lasso erases crossing ink on the active layer and restores it in one undo under zoom', () => {
  const { controller, hit, outside, backgroundInk, path } = page();
  controller.onPointerDown(path[0]);
  for (const point of path.slice(1, -1)) controller.onPointerMove(point);
  controller.onPointerUp(path.at(-1));
  assert.deepEqual(controller.Document.Strokes, [outside, backgroundInk]);
  assert.equal(controller.History.UndoCount, 1);
  assert.equal(controller.LassoPath.length, 0);
  controller.Undo();
  assert.deepEqual(controller.Document.Strokes, [hit, outside, backgroundInk]);
  controller.Redo();
  assert.deepEqual(controller.Document.Strokes, [outside, backgroundInk]);
});

test('board lasso cancellation and an extra pointer leave the current gesture and undo order intact', () => {
  const { controller, hit, outside, backgroundInk, path, p } = page();
  controller.onPointerDown(path[0]);
  for (const point of path.slice(1)) controller.onPointerMove(point);
  const savedPath = controller.LassoPath.slice();
  const secondary = p(180, 55, 2, PointerKind.Mouse);
  controller.onPointerDown(secondary);
  controller.onPointerMove(p(140, 90, 2, PointerKind.Mouse));
  controller.onPointerUp(secondary);
  assert.deepEqual(controller.LassoPath, savedPath);
  controller.onPointerUp(path[0], true);
  assert.equal(controller.LassoPath.length, 0);
  assert.equal(controller.History.UndoCount, 0);
  assert.deepEqual(controller.Document.Strokes, [hit, outside, backgroundInk]);
  controller.onPointerDown(path[0]);
  for (const point of path.slice(1)) controller.onPointerMove(point);
  controller.onPointerUp(path[0]);
  assert.deepEqual(controller.Document.Strokes, [outside, backgroundInk]);
});

test('board lasso chooser is separate from rectangle selection and the adjustable radius', () => {
  const workspace = readFileSync(new URL('../harmony/controls/src/main/ets/PhoneWorkspace.ets', import.meta.url), 'utf8');
  assert.match(workspace, /this\.mode === 'board'\) modes\.push\(new PhoneTool\('eraserLasso'/);
  assert.match(workspace, /item\.id === 'eraserLasso'[\s\S]*?SelectionRegionIcon\(\{ lasso: true/);
  assert.match(workspace, /if \(!this\.active\('eraserLasso'\)\) this\.EraserDiameterControls\(\)/);
});
