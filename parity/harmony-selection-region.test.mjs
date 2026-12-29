import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { InkPoint } from '../harmony/core/src/main/ets/ink/InkPoint.ts';
import { InkStroke, Rect, SelectionFrameState } from '../harmony/core/src/main/ets/ink/InkStroke.ts';
import { StrokeAttributes } from '../harmony/core/src/main/ets/ink/StrokeAttributes.ts';
import { identityMatrix, matrixFromArray } from '../harmony/core/src/main/ets/math/Matrix3x2.ts';
import { parseSettings, stringifySettings } from '../harmony/core/src/main/ets/persistence/SettingsCodec.ts';
import { SelectionRegion } from '../harmony/core/src/main/ets/selection/LassoGeometry.ts';
import { InkController } from '../harmony/ink/src/main/ets/InkController.ts';
import { InkTool, PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';
import { LayerAction } from '../harmony/ink/src/main/ets/DrawingObject.ts';
import { InkScene, Invalidation } from '../harmony/ink/src/main/ets/Renderer.ts';
import { loadAdapter } from './node/arkts-adapter.mjs';

const fixture = JSON.parse(readFileSync(new URL('../shared/mobile/selection-regions.json', import.meta.url), 'utf8'));
const square = [[0, 0], [100, 0], [100, 100], [0, 100]];
const region = (outline, rectangular = false) =>
  new SelectionRegion(outline.map(([X, Y]) => ({ X, Y })), rectangular);

function stroke(points, width = 2, rings = undefined) {
  const attributes = new StrokeAttributes();
  attributes.BaseWidth = width;
  const result = new InkStroke(attributes);
  result.restorePoints(points.map(([x, y, w]) => new InkPoint(x, y, 0.5, w ?? width)));
  if (rings) result.ShapeSource = { GroupId: 'fill', Provider: 'inkcanvas.shape', FilledContourLengths: rings };
  return result;
}

for (const sample of fixture.cases) {
  test(`Harmony region agrees with Windows · ${sample.name}`, () => {
    const polygon = region(sample.lasso);
    const view = sample.view ? matrixFromArray(sample.view) : identityMatrix();
    assert.equal(polygon.IsValid, sample.valid);
    for (const full of [false, true]) {
      const value = sample.bounds
        ? polygon.MatchesFrame(new SelectionFrameState(new Rect(...sample.bounds), matrixFromArray(sample.matrix)), view, full)
        : polygon.MatchesStroke(stroke(sample.points ?? sample.rings.flat(), sample.width,
          sample.rings?.map(path => path.length)), view, full);
      assert.equal(value, full ? sample.full : sample.partial);
    }
  });
}

test('region uses the stored pressure widths and includes exactly tangent edges', () => {
  const polygon = region(square);
  assert.equal(polygon.MatchesStroke(stroke([[-5, 40], [-5, 60]], 10), identityMatrix(), false), true);
  assert.equal(polygon.MatchesStroke(stroke([[10, 40, 2], [10, 60, 24]]), identityMatrix(), true), false);
  assert.equal(polygon.MatchesStroke(stroke([[10, 40, 2], [10, 60, 24]]), identityMatrix(), false), true);
  assert.equal(polygon.MatchesStroke(stroke([[5, 40], [5, 60]], 10), identityMatrix(), true), true);
});

test('full containment rejects an internal hole but includes a path retraced across a filled area', () => {
  const surround = [[0, 0], [100, 0], [100, 100], [0, 100], [0, 0], [30, 30]];
  const holed = region([...surround, [70, 30], [70, 70], [30, 70], [30, 30], [0, 0]]);
  const retraced = region([...surround, [0, 0]]);
  const frame = new SelectionFrameState(new Rect(8, 8, 80, 80), identityMatrix());
  for (const outline of [holed, retraced]) assert.equal(outline.MatchesFrame(frame, identityMatrix(), false), true);
  assert.equal(holed.MatchesFrame(frame, identityMatrix(), true), false);
  assert.equal(retraced.MatchesFrame(frame, identityMatrix(), true), true);
});

const pointer = ([x, y], time = 0, shift = false, control = false) =>
  new PointerSample(1, x, y, 0.5, 0, 0, PointerKind.Touch, time, shift, control);

function trace(controller, points, end = 'up') {
  controller.onPointerDown(pointer(points[0]));
  for (let i = 1; i < points.length; i++) controller.onPointerMove(pointer(points[i], i * 15));
  const last = pointer(points.at(-1), points.length * 15);
  if (end === 'up') controller.onPointerUp(last);
  else if (end === 'cancel') controller.onPointerCanceled(last);
}

test('selection chooses complete shape groups in full mode and preserves active ink layers', () => {
  const controller = new InkController();
  controller.Tool = InkTool.Select;
  controller.UseLassoSelection = true;
  const first = stroke([[12, 10], [21, 10]]);
  const remainder = stroke([[92, 95], [121, 95]]);
  const otherLayer = stroke([[45, 41], [55, 51]]);
  const free = stroke([[57, 53], [73, 67]]);
  const shape = { GroupId: 'complex', Provider: 'synthetic' };
  first.ShapeSource = shape;
  remainder.ShapeSource = shape;
  otherLayer.InkLayerIndex = 1;
  controller.Document.addRange([first, remainder, otherLayer, free]);
  trace(controller, square);
  assert.deepEqual(controller.Selection, [free]);
  controller.ClearSelection();
  controller.RequireFullRegionSelection = false;
  trace(controller, square);
  assert.deepEqual(controller.Selection, [first, remainder, free]);
  assert.equal(controller.History.CanUndo, false);
});

test('a lasso can begin over an unselected image, with a separate tap and cancellable drag', () => {
  const controller = new InkController();
  controller.Tool = InkTool.Select;
  controller.UseLassoSelection = true;
  controller.RequireFullRegionSelection = false;
  const old = stroke([[180, 180], [195, 195]]);
  controller.Document.add(old);
  controller.Selection = [old];
  const image = {
    id: () => 'test-image', isPresent: () => true,
    getFrame: () => new SelectionFrameState(new Rect(30, 30, 130, 130), identityMatrix()),
    layerOrder: () => null, isImageElement: () => true
  };
  controller.GetSelectableElements = () => [image];
  const taps = [];
  controller.SelectionElementTapped = id => taps.push(id);
  const gesture = [[50, 50], [110, 50], [110, 90], [50, 90]];
  trace(controller, gesture, 'cancel');
  assert.deepEqual(controller.Selection, [old]);
  assert.deepEqual(controller.SelectedElements, []);
  assert.equal(controller.MarqueePath, null);
  trace(controller, gesture, '');
  assert.ok(controller.MarqueePath);
  assert.equal(controller.CancelRegionSelection(), true);
  controller.onPointerUp(pointer(gesture.at(-1), 90));
  assert.deepEqual(controller.Selection, [old]);
  trace(controller, gesture);
  assert.deepEqual(controller.SelectedElements, [image]);
  assert.deepEqual(taps, []);
  controller.ClearSelection();
  trace(controller, [[50, 50]]);
  assert.deepEqual(controller.SelectedElements, [image]);
  assert.deepEqual(taps, ['test-image']);
});

test('neither rectangle nor lasso drags an unselected image on its first touch', () => {
  const controller = new InkController();
  controller.Tool = InkTool.Select;
  controller.RequireFullRegionSelection = false;
  const pose = identityMatrix();
  const image = {
    id: () => 'test-image', isPresent: () => true,
    getFrame: () => new SelectionFrameState(new Rect(20, 20, 200, 200), pose),
    transform: () => assert.fail('region drag must leave the image in place'),
    layerOrder: () => null, isImageElement: () => true
  };
  controller.GetSelectableElements = () => [image];
  for (const lasso of [false, true]) {
    controller.ClearSelection();
    controller.UseLassoSelection = lasso;
    trace(controller, [[90, 90], [160, 170]]);
    assert.deepEqual(controller.SelectedElements, lasso ? [] : [image]);
    assert.equal(controller.History.CanUndo, false);
    controller.ClearSelection();
    trace(controller, lasso ? [[90, 90], [160, 90], [160, 170], [90, 170]] : [[90, 90], [160, 170]]);
    assert.deepEqual(controller.SelectedElements, [image]);
  }
});

test('the mode popover blocks the canvas and image dragging requires Pan on the base layer through release', () => {
  const host = readFileSync(new URL('../harmony/entry/src/main/ets/pages/Index.ets', import.meta.url), 'utf8');
  const guards = host.slice(host.indexOf('private overlayBlocksInk()'), host.indexOf('private handleTouch('));
  assert.match(guards, /this\.selectionModeOpen/);
  const drag = host.slice(host.indexOf('private routeBoardImageDrag('), host.indexOf('private finishImageDrag('));
  assert.match(drag, /if \(!this\.boardOpen \|\| this\.controller\.Tool !== InkTool\.Pan \|\| this\.controller\.ActiveInkLayer !== 0\) \{\s*this\.finishImageDrag\(false\)/);
});

test('inversion commits an in-flight move once and ignores that drag’s later pointer release', () => {
  const controller = new InkController();
  controller.Tool = InkTool.Select;
  const moving = stroke([[20, 40], [100, 40]]);
  const other = stroke([[20, 120], [100, 120]]);
  controller.Document.addRange([moving, other]);
  trace(controller, [[60, 40], [90, 60]], '');
  controller.InvertSelection();
  assert.deepEqual(controller.Selection, [other]);
  assert.equal(controller.History.UndoCount, 1);
  controller.onPointerUp(pointer([110, 70], 90));
  assert.deepEqual(controller.Selection, [other]);
  assert.equal(controller.Document.Strokes[0].Points[0].X, 50);
  assert.equal(controller.History.UndoCount, 1);
  controller.Undo();
  assert.equal(controller.Document.Strokes[0].Points[0].X, 20);
});

test('paint ordering and undo only change the selected ink layer', () => {
  const controller = new InkController();
  controller.Document.restoreInkLayers(3);
  const below = stroke([[20, 30], [60, 30]]);
  const first = stroke([[20, 40], [60, 40]]);
  const second = stroke([[20, 50], [60, 50]]);
  const above = stroke([[20, 60], [60, 60]]);
  below.LayerOrder = 17;
  first.InkLayerIndex = second.InkLayerIndex = 1;
  first.LayerOrder = 30;
  second.LayerOrder = 35;
  above.InkLayerIndex = 2;
  above.LayerOrder = 41;
  controller.Document.addRange([below, first, second, above]);
  const picture = { id: () => 'picture', isPresent: () => true, isImageElement: () => true, layerOrder: () => 12,
    setLayerOrder: () => assert.fail('cannot reorder the picture from another ink layer') };
  controller.GetSelectableElements = () => [picture];
  assert.ok(controller.SetActiveInkLayer(1));
  controller.SelectAll();
  controller.Selection = [first];
  assert.equal(controller.CanArrangeSelection(LayerAction.SendToBack), false);
  controller.ArrangeSelection(LayerAction.SendToBack);
  assert.equal(controller.History.UndoCount, 0);
  assert.equal(controller.CanArrangeSelection(LayerAction.BringToFront), true);
  controller.ArrangeSelection(LayerAction.BringToFront);
  const painted = () => controller.DrawingObjects.map(item => item.Stroke ?? item.Element);
  assert.deepEqual(painted(), [picture, below, second, first, above]);
  assert.deepEqual([below.LayerOrder, above.LayerOrder], [17, 41]);
  controller.Undo();
  assert.deepEqual(painted(), [picture, below, first, second, above]);
  assert.deepEqual([below.LayerOrder, first.LayerOrder, second.LayerOrder, above.LayerOrder], [17, 30, 35, 41]);
  controller.Redo();
  assert.deepEqual(painted(), [picture, below, second, first, above]);
});

test('a sole selected object cannot be reordered across another ink layer', () => {
  const controller = new InkController();
  controller.Document.restoreInkLayers(2);
  const base = stroke([[20, 30], [60, 30]]);
  const upper = stroke([[20, 40], [60, 40]]);
  upper.InkLayerIndex = 1;
  controller.Document.addRange([base, upper]);
  assert.ok(controller.SetActiveInkLayer(1));
  controller.SelectAll();
  assert.deepEqual(controller.Selection, [upper]);
  for (const action of [LayerAction.BringToFront, LayerAction.MoveForward, LayerAction.MoveBackward, LayerAction.SendToBack]) {
    assert.equal(controller.CanArrangeSelection(action), false);
    controller.ArrangeSelection(action);
  }
  assert.equal(controller.History.UndoCount, 0);
  assert.deepEqual([base.LayerOrder, upper.LayerOrder], [null, null]);
});

test('rectangle and lasso multi-select toggle whole groups, union repeated regions and keep selection on empty tap', () => {
  for (const useLasso of [false, true]) {
    const controller = new InkController();
    controller.Tool = InkTool.Select;
    controller.UseLassoSelection = useLasso;
    controller.RequireFullRegionSelection = false;
    controller.Document.restoreInkLayers(2);
    const one = stroke([[20, 25], [140, 25]]);
    const two = stroke([[20, 105], [140, 105]]);
    const hidden = stroke([[20, 65], [140, 65]]);
    one.ShapeSource = two.ShapeSource = hidden.ShapeSource = { Provider: 'inkcanvas.shape', GroupId: 'shape' };
    hidden.InkLayerIndex = 1;
    const separate = stroke([[178, 65], [280, 65]]);
    controller.Document.addRange([one, two, hidden, separate]);
    assert.ok(controller.SetMultiSelect(true));
    trace(controller, [[60, 25]]);
    assert.deepEqual(controller.Selection, [one, two]);
    assert.equal(controller.selectionScreenHandles().length, 4);
    const fromInside = useLasso ? [[60, 40], [250, 40], [250, 90], [60, 90]] : [[60, 40], [250, 90]];
    for (let repeats = 0; repeats < 2; repeats++) trace(controller, fromInside);
    assert.deepEqual(controller.Selection, [one, two, separate]);
    trace(controller, [[60, 105]]);
    assert.deepEqual(controller.Selection, [separate]);
    assert.equal(controller.MultiSelect, true);
    trace(controller, [[300, 180]]);
    assert.equal(controller.MultiSelect, false);
    assert.deepEqual(controller.Selection, [separate]);
    assert.ok(controller.selectionScreenHandles().length > 4);
    assert.equal(controller.History.UndoCount, 0);
    trace(controller, [[300, 180]]);
    assert.deepEqual(controller.Selection, []);
  }
});

test('Shift adds a hit and Ctrl toggles its whole group without dragging the current selection', () => {
  const controller = new InkController();
  controller.Tool = InkTool.Select;
  const first = stroke([[20, 25], [140, 25]]);
  const second = stroke([[20, 105], [140, 105]]);
  const free = stroke([[170, 70], [270, 70]]);
  first.ShapeSource = second.ShapeSource = { Provider: 'inkcanvas.shape', GroupId: 'group' };
  controller.Document.addRange([first, second, free]);
  trace(controller, [[190, 70]]);
  const tap = (position, shift, control) => {
    controller.onPointerDown(pointer(position, 0, shift, control));
    controller.onPointerUp(pointer(position, 30, shift, control));
  };
  tap([45, 25], true, false);
  assert.deepEqual(controller.Selection, [free, first, second]);
  tap([45, 105], false, true);
  assert.deepEqual(controller.Selection, [free]);
  tap([45, 25], false, true);
  assert.deepEqual(controller.Selection, [free, first, second]);
  assert.equal(controller.MultiSelect, false);
  assert.equal(controller.History.UndoCount, 0);
});

test('a single shape frame defers to unselected foreground ink and a multi-object frame still moves together', () => {
  const controller = new InkController();
  controller.Tool = InkTool.Select;
  const lower = stroke([[20, 25], [140, 25]]);
  const lowerEdge = stroke([[20, 105], [140, 105]]);
  const top = stroke([[80, 10], [80, 139]]);
  const another = stroke([[150, 40], [220, 40]]);
  lower.ShapeSource = lowerEdge.ShapeSource = { Provider: 'inkcanvas.shape', GroupId: 'frame-shape' };
  controller.Document.addRange([lower, lowerEdge, top, another]);
  controller.Selection = [lower, lowerEdge];
  trace(controller, [[80, 65]]);
  assert.deepEqual(controller.Selection, [top]);
  controller.Selection = [lower, lowerEdge, another];
  trace(controller, [[80, 65], [100, 75]]);
  assert.deepEqual(controller.Selection, [lower, lowerEdge, another]);
  assert.equal(lower.Points[0].X, 40);
  assert.equal(top.Points[0].X, 80);
  assert.equal(controller.History.UndoCount, 1);
});

test('multi-selection draws an outline, keeps unrelated ink untouched, and redraws only the overlay coverage', async () => {
  const { CanvasInkRenderer } = await loadAdapter(new URL(
    '../harmony/platform/src/main/ets/rendering/CanvasInkRenderer.ets', import.meta.url), {});
  const makeCanvas = () => {
    const lines = [], curves = [], clears = [], colors = [], transforms = [];
    const context = new Proxy({ lineTo(...p) { lines.push(p); }, arc(...p) { curves.push(p); },
      clearRect(...p) { clears.push(p); }, stroke() { colors.push([this.strokeStyle, this.lineWidth]); },
      setTransform(...p) { transforms.push(p); } }, { get: (target, key) => target[key] ?? (() => {}) });
    return { context, lines, curves, clears, colors, transforms };
  };
  const base = makeCanvas(), overlay = makeCanvas();
  const renderer = new CanvasInkRenderer(base.context, overlay.context);
  renderer.resize(360, 420);
  const scene = new InkScene();
  scene.View = [2, 0, 0, 2, 0, 0];
  scene.Selection = { Handles: [{ X: 40, Y: 40 }, { X: 200, Y: 40 }, { X: 200, Y: 180 }, { X: 40, Y: 180 }],
    Bounds: [20, 20, 100, 90], RotationRadians: 0, ScreenSpace: true };
  scene.SelectedInkOutline = [[20, 20, 35, 20, 35, 24, 20, 24]];
  scene.SelectedElementFrames = [[{ X: 95, Y: 90 }, { X: 150, Y: 80 }, { X: 163, Y: 152 }, { X: 103, Y: 158 }]];
  renderer.render(scene, Invalidation.full());
  assert.equal(overlay.curves.length, 0);
  assert.ok(overlay.lines.some(([x, y]) => x === 35 && y === 24));
  assert.ok(overlay.lines.some(([x, y]) => x === 163 && y === 152));
  assert.ok(overlay.colors.some(([, width]) => width === 1.25));
  assert.ok(overlay.transforms.some(matrix => matrix[0] === 1));
  assert.deepEqual(base.lines, []);
  const baseClears = base.clears.length;
  scene.SelectedInkOutline = [];
  renderer.render(scene, Invalidation.full());
  assert.equal(base.clears.length, baseClears);
  assert.ok(overlay.clears.at(-1)[2] < 220 && overlay.clears.at(-1)[3] < 220);
});

test('region preferences retain defaults and round-trip using Windows setting names', () => {
  const settings = parseSettings('{}');
  assert.equal(settings.canvas.selectionMode, 0);
  assert.equal(settings.canvas.requireFullRegionSelection, true);
  settings.canvas.selectionMode = 1;
  settings.canvas.requireFullRegionSelection = false;
  const roundTrip = parseSettings(stringifySettings(settings));
  assert.equal(roundTrip.canvas.selectionMode, 1);
  assert.equal(roundTrip.canvas.requireFullRegionSelection, false);
});

test('a view change or a dense region exceeding its geometry budget preserves the existing selection', () => {
  const controller = new InkController();
  controller.Tool = InkTool.Select;
  controller.UseLassoSelection = true;
  const old = stroke([[180, 180], [195, 195]]);
  controller.Document.add(old);
  controller.Selection = [old];
  trace(controller, square, '');
  controller.ViewTransform = matrixFromArray([2, 0, 0, 2, 5, 8]);
  controller.onPointerUp(pointer(square.at(-1), 90));
  assert.deepEqual(controller.Selection, [old]);
  controller.ViewTransform = identityMatrix();
  const region = Array.from({ length: 180 }, (_, i) => {
    const angle = i * Math.PI * 2 / 180;
    return [50 + 30 * Math.cos(angle), 50 + 30 * Math.sin(angle)];
  });
  for (let i = 0; i < 500; i++) controller.Document.add(stroke([[15, 48], [85, 48]]));
  trace(controller, region);
  assert.deepEqual(controller.Selection, [old]);
  assert.equal(controller.History.CanUndo, false);
});
