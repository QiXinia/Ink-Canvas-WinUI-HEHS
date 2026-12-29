import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { InkPoint } from '../harmony/core/src/main/ets/ink/InkPoint.ts';
import { InkStroke } from '../harmony/core/src/main/ets/ink/InkStroke.ts';
import { StrokeAttributes } from '../harmony/core/src/main/ets/ink/StrokeAttributes.ts';
import { createRotationMatrix, createScaleMatrix, identityMatrix, Matrix3x2, matrixFromArray, multiplyMatrix,
  transformPointByMatrix } from '../harmony/core/src/main/ets/math/Matrix3x2.ts';
import { BoardDocument } from '../harmony/features/src/main/ets/board/BoardDocument.ts';
import { BoardSelectionElement } from '../harmony/features/src/main/ets/board/BoardSelectionElement.ts';
import { InkController } from '../harmony/ink/src/main/ets/InkController.ts';
import { InkTool, PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';
import { mobileLayout, selectionSpace } from '../harmony/controls/src/main/ets/MobileLayout.ts';

function path(x, y, layer = 0) {
  const attributes = new StrokeAttributes();
  attributes.BaseWidth = 3;
  const ink = new InkStroke(attributes);
  ink.InkLayerIndex = layer;
  ink.LayerOrder = 8;
  ink.restorePoints([new InkPoint(x, y, .2, 1.8, 10, 1, 2, true),
    new InkPoint(x + 11, y - 2, .7, 4.1, 25, 2, 3, true)]);
  ink.complete();
  return ink;
}

const points = ink => ink.Points.map(p => [p.X, p.Y, p.Width, p.Pressure, p.TimeMs, p.HasPressure, p.TiltX, p.TiltY]);
const near = (a, b) => assert.ok(Math.abs(a - b) < 1e-8, `${a} differs from ${b}`);

test('Selection presets transform mixed ink and images around the world center, one reversible edit at a time', () => {
  const board = new BoardDocument();
  const image = { Id: 'image', Data: 'cG5n', ContentType: 'image/png', Left: -24, Top: 7, Width: 40, Height: 20,
    Transform: [1, 0, 0, 1, 8, 4], LayerOrder: 3, Opacity: .75 };
  const untouched = { ...image, Id: 'untouched', Transform: null };
  board.Current.Images.push(image, untouched);
  const controller = new InkController();
  controller.Document = board.Current.Document;
  controller.Tool = InkTool.Select;
  controller.ViewTransform = new Matrix3x2(2.5, 0, 0, 2.5, 41, -29);
  const selected = path(-8, 10);
  const excluded = path(11, 10, 2);
  controller.Document.addRange([selected, excluded]);
  controller.Selection = [selected];
  controller.SelectedElements = [new BoardSelectionElement(board, image, false)];
  const original = points(selected);
  const excludedBefore = points(excluded);
  const originalImage = image.Transform.slice();
  const bounds = controller.SelectionBounds;
  const pivot = [bounds.centerX(), bounds.centerY()];
  for (const transform of [createRotationMatrix(-Math.PI / 2), createRotationMatrix(Math.PI / 2), createRotationMatrix(Math.PI / 12),
    createScaleMatrix(.8, .8), createScaleMatrix(1.25, 1.25), createScaleMatrix(-1, 1), createScaleMatrix(1, -1)]) {
    assert.ok(controller.TransformSelectionAroundCenter(transform, 'selection transform'));
    assert.equal(controller.History.UndoCount, 1);
    const accepted = points(selected);
    assert.notDeepEqual(accepted, original);
    for (let i = 0; i < accepted.length; i++) {
      const expected = transformPointByMatrix(transform, original[i][0] - pivot[0], original[i][1] - pivot[1]);
      near(accepted[i][0], pivot[0] + expected.X);
      near(accepted[i][1], pivot[1] + expected.Y);
      assert.deepEqual(accepted[i].slice(2, 6), original[i].slice(2, 6));
      near(Math.hypot(...accepted[i].slice(6)), Math.hypot(...original[i].slice(6)));
    }
    const acceptedImage = image.Transform.slice();
    const linear = multiplyMatrix(matrixFromArray(originalImage), transform);
    [linear.M11, linear.M12, linear.M21, linear.M22].forEach((value, i) => near(acceptedImage[i], value));
    const origin = transformPointByMatrix(transform, originalImage[4] - pivot[0], originalImage[5] - pivot[1]);
    near(acceptedImage[4], origin.X + pivot[0]);
    near(acceptedImage[5], origin.Y + pivot[1]);
    assert.deepEqual(points(excluded), excludedBefore);
    assert.equal(excluded.InkLayerIndex, 2);
    assert.equal(untouched.Transform, null);
    assert.equal(image.LayerOrder, 3);
    assert.equal(image.Opacity, .75);
    assert.equal(selected.Attributes.BaseWidth, 3);
    assert.equal(selected.LayerOrder, 8);
    controller.Undo();
    assert.deepEqual(points(selected), original);
    assert.deepEqual(image.Transform, originalImage);
    assert.deepEqual(controller.Selection, [selected]);
    controller.Redo();
    assert.deepEqual(points(selected), accepted);
    assert.deepEqual(image.Transform, acceptedImage);
    controller.Undo();
  }
  assert.equal(controller.TransformSelectionAroundCenter(identityMatrix(), 'empty transform'), false);
  assert.equal(controller.TransformSelectionAroundCenter(createScaleMatrix(0, 1), 'invalid transform'), false);
  controller.ClearSelection();
  assert.equal(controller.TransformSelectionAroundCenter(createScaleMatrix(-1, 1), 'empty selection'), false);
  assert.equal(controller.History.CanUndo, false);
});

test('Hidden eraser stays off the phone rail without changing its touch target or removing the More entry', () => {
  for (const [width, height] of [[320, 660], [500, 320], [292, 600]]) {
    const normal = mobileLayout(width, height, 'board', false);
    const muted = mobileLayout(width, height, 'board', false, true, false);
    assert.ok(normal.tools.includes('eraser'));
    assert.deepEqual(muted.tools, normal.tools.filter(id => id !== 'eraser'));
    assert.ok(muted.tools.includes('more'));
    assert.equal(muted.button, normal.button);
    assert.ok(muted.button >= 44);
    assert.equal(selectionSpace(width, height, false, false, false).height, 56);
  }
  const phone = readFileSync(new URL('../harmony/controls/src/main/ets/PhoneWorkspace.ets', import.meta.url), 'utf8');
  const host = readFileSync(new URL('../harmony/entry/src/main/ets/pages/Index.ets', import.meta.url), 'utf8');
  assert.ok(phone.includes("new PhoneTool('eraserOptions'"));
  assert.match(phone, /rail && this.showToolbarLabels/);
  assert.match(phone, /linearGradient\(this.toolbarGradient\(\)\)/);
  assert.match(host, /showToolbarLabels: this.settings.appearance.isEnableDisPlayFloatBarText/);
  assert.match(host, /showEraserButton: this.settings.appearance.isShowEraserButton/);
  assert.match(host, /colorfulToolbar: this.settings.appearance.isColorfulViewboxFloatingBar/);
});

test('Touch reselects transformed contours and never activates the same group on a different ink layer', () => {
  const controller = new InkController();
  controller.Tool = InkTool.Select;
  controller.Document.restoreInkLayers(2);
  const first = path(34, 36);
  const second = path(70, 54);
  const otherLayer = path(34, 36, 1);
  const source = { GroupId: 'shared-id', Provider: 'synthetic-group' };
  first.ShapeSource = source;
  second.ShapeSource = source;
  otherLayer.ShapeSource = source;
  const frozen = points(otherLayer);
  controller.Document.addRange([first, second, otherLayer]);
  controller.ViewTransform = new Matrix3x2(1.7, 0, 0, 1.7, 35, 18);
  function tap(point) {
    const view = transformPointByMatrix(controller.ViewTransform, point.X, point.Y);
    controller.onPointerDown(new PointerSample(1, view.X, view.Y, .5, 0, 0, PointerKind.Touch, 10));
    controller.onPointerUp(new PointerSample(1, view.X, view.Y, .5, 0, 0, PointerKind.Touch, 30));
  }
  tap(first.Points[0]);
  assert.deepEqual(controller.Selection, [first, second]);
  const oldBounds = controller.SelectionBounds;
  assert.ok(controller.TransformSelectionAroundCenter(createRotationMatrix(Math.PI / 2), 'rotate group'));
  assert.ok(Math.abs(controller.SelectionBounds.width() - oldBounds.width()) > 1);
  controller.ClearSelection();
  tap(first.Points[0]);
  assert.deepEqual(controller.Selection, [first, second]);
  assert.deepEqual(points(otherLayer), frozen);
  assert.ok(controller.SetActiveInkLayer(1));
  assert.deepEqual(controller.Selection, []);
  tap(otherLayer.Points[0]);
  assert.deepEqual(controller.Selection, [otherLayer]);
  controller.Selection = [first, otherLayer];
  assert.equal(controller.TransformSelectionAroundCenter(createScaleMatrix(-1, 1), 'stale mixed layer'), false);
  assert.deepEqual(points(otherLayer), frozen);
});

test('Inverting a partial shape excludes its whole active-layer group and remains reversible', () => {
  const controller = new InkController();
  controller.Tool = InkTool.Select;
  controller.Document.restoreInkLayers(2);
  const [a, b, plain, foreign] = [path(5, 20), path(5, 45), path(5, 70), path(5, 95, 1)];
  for (const part of [a, b, foreign]) part.ShapeSource = { GroupId: 'figure', Provider: 'inkcanvas.shape' };
  controller.Document.addRange([a, b, plain, foreign]);
  controller.Selection = [a];
  controller.InvertSelection();
  assert.deepEqual(controller.Selection.map(s => s.Points[0].Y), [70]);
  controller.InvertSelection();
  assert.deepEqual(controller.Selection, [a, b]);
  assert.equal(controller.History.UndoCount, 0);
  assert.ok(controller.SetActiveInkLayer(1));
  controller.InvertSelection();
  assert.deepEqual(controller.Selection, [foreign]);
});

test('Image actions and region selection never cross from a writing layer to the base layer', () => {
  const board = new BoardDocument();
  const picture = { Id: 'picture', Data: 'cG5n', ContentType: 'image/png', Left: 40, Top: 40, Width: 50, Height: 40,
    Transform: null, LayerOrder: 2, Opacity: 1 };
  board.Current.Images.push(picture);
  const controller = new InkController();
  controller.Document = board.Current.Document;
  controller.Document.restoreInkLayers(2);
  const note = path(140, 120, 1);
  controller.Document.addRange([note]);
  controller.Tool = InkTool.Select;
  // The real host creates a new wrapper on each access. Selection identity must use the asset ID.
  controller.GetSelectableElements = () => [new BoardSelectionElement(board, picture, false)];
  assert.ok(controller.SetActiveInkLayer(1));
  controller.SelectAll();
  assert.deepEqual(controller.Selection, [note]);
  assert.equal(controller.SelectedElements.length, 0);
  controller.InvertSelection();
  assert.equal(controller.HasSelection, false);
  assert.equal(controller.SelectElement('picture'), false);
  controller.onPointerDown(new PointerSample(1, 10, 10, .5, 0, 0, PointerKind.Touch, 10));
  controller.onPointerMove(new PointerSample(1, 110, 95, .5, 0, 0, PointerKind.Touch, 35));
  controller.onPointerUp(new PointerSample(1, 110, 95, .5, 0, 0, PointerKind.Touch, 60));
  assert.equal(controller.HasSelection, false);
  assert.ok(controller.SetActiveInkLayer(0));
  assert.ok(controller.SelectElement('picture'));
  controller.InvertSelection();
  assert.equal(controller.HasSelection, false);
  controller.InvertSelection();
  assert.deepEqual(controller.SelectedElements.map(item => item.id()), ['picture']);
  assert.equal(controller.History.UndoCount, 0);
});

for (const lasso of [false, true]) {
  test('Inverting selection clears a pending ' + (lasso ? 'lasso' : 'marquee') + ' and ignores the delayed lift', () => {
    const controller = new InkController();
    controller.Tool = InkTool.Select;
    controller.UseLassoSelection = lasso;
    const inside = path(35, 35), outside = path(190, 35);
    controller.Document.addRange([inside, outside]);
    const touch = (x, y, ms) => new PointerSample(7, x, y, .5, 0, 0, PointerKind.Touch, ms);
    controller.onPointerDown(touch(10, 10, 10));
    if (lasso) controller.onPointerMove(touch(90, 10, 20));
    controller.onPointerMove(touch(90, 90, 30));
    if (lasso) controller.onPointerMove(touch(10, 90, 40));
    assert.ok(lasso ? controller.MarqueePath : controller.MarqueeBounds);
    controller.InvertSelection();
    assert.equal(controller.MarqueeBounds, null);
    assert.equal(controller.MarqueePath, null);
    controller.onPointerUp(lasso ? touch(10, 10, 60) : touch(90, 90, 60));
    assert.deepEqual(controller.Selection, [inside, outside]);
    assert.equal(controller.History.UndoCount, 0);
  });
}
