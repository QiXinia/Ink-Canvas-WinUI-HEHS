import test from 'node:test';
import assert from 'node:assert/strict';
import { InkDocument, ShapeKind, createTranslationMatrix, createScaleMatrix, createRotationMatrix, matrixToArray, isTwoStepSolid, isHyperbola,
  parseIcink, stringifyIcink } from '@inkcanvas/core';
import { InkController, InkTool, InkEraserMode, transformStroke, buildSceneFromCommands } from '@inkcanvas/ink';
import { PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';
import { expandGroups } from '../harmony/ink/src/main/ets/ShapeGroups.ts';
import { SHAPE_MENU_ROWS } from '../harmony/controls/src/main/ets/ShapePickerCatalog.ts';

let now = 0;
const pointer = (x, y) => new PointerSample(1, x, y, .5, 0, 0, 0, now += 14);
function gesture(c, x, y, u = x, v = y, cancel = false) {
  c.onPointerDown(pointer(x, y));
  c.onPointerMove(pointer(u, v));
  const end = pointer(u, v);
  if (cancel) c.onPointerCanceled(end);
  else c.onPointerUp(end);
}
function parts(c, kind, sticky = false) {
  c.SelectShape(kind, sticky);
  gesture(c, 30, 50, 130, 130);
  if (isTwoStepSolid(kind) || isHyperbola(kind)) {
    assert.ok(c.HasPendingShape && c.ShapePreview.length);
    assert.equal(c.Tool, InkTool.Shape);
    gesture(c, 165, 180, 240, 150);
  }
  assert.equal(c.ShapePreview.length, 0);
  assert.equal(c.HasPendingShape, false);
  assert.equal(c.Tool, sticky ? InkTool.Shape : InkTool.Pen);
}
const source = c => c.Document.Strokes[0].ShapeSource;
const geometry = stroke => JSON.parse(stroke.ShapeSource.Definition);
const group = stroke => stroke.ShapeSource.GroupId;

test('every quick and library tool commits one undo unit and preserves its construction across icink', () => {
  for (const { Id: name, Kind: kind } of SHAPE_MENU_ROWS.flat()) {
    for (const sticky of [false, true]) {
      const c = new InkController();
      parts(c, kind, sticky);
      const strokes = c.Document.Strokes.slice();
      assert.ok(strokes.length > 0, name);
      assert.equal(new Set(strokes.map(group)).size, 1, name);
      assert.match(source(c).GroupId, /^[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}$/i);
      assert.equal(source(c).Provider, 'inkcanvas.shape');
      const saved = parseIcink(stringifyIcink(strokes));
      assert.equal(saved.length, strokes.length);
      for (const s of saved) {
        assert.equal(group(s), source(c).GroupId);
        const d = geometry(s);
        assert.equal(d.Kind, kind, name);
        assert.equal(d.Construction, isTwoStepSolid(kind) ? 1 : isHyperbola(kind) ? 2 : 0, name);
        assert.equal(d.Parameters.length, d.Construction ? 6 : 4, name);
        assert.ok(d.Parameters.every(Number.isFinite) && d.Vertices.every(Number.isFinite));
        assert.deepEqual(d.Transform, [1, 0, 0, 1, 0, 0]);
      }
      assert.equal(c.History.UndoCount, 1, name);
      c.Undo();
      assert.equal(c.Document.Count, 0, name);
      c.Redo();
      assert.deepEqual(c.Document.Strokes, strokes, name);
    }
  }
});

test('tap slop, cancellation, Back, undo and rebinding do not consume a previous figure', () => {
  for (const kind of [ShapeKind.Cuboid, ShapeKind.SquarePyramid, ShapeKind.HyperbolaWithAsymptotes]) {
    const c = new InkController();
    parts(c, ShapeKind.Triangle);
    const original = c.Document.Strokes[0];
    c.ViewTransform = createScaleMatrix(.25, .25);
    c.SelectShape(kind);
    gesture(c, 20, 20, 21, 21);
    assert.equal(c.HasPendingShape, false);
    assert.equal(c.Tool, InkTool.Shape);
    gesture(c, 20, 20, 130, 90, true);
    assert.equal(c.ShapePreview.length, 0);
    gesture(c, 20, 20, 130, 90);
    const face = c.ShapePreview.slice();
    assert.ok(c.HasPendingShape && face.length);
    gesture(c, 100, 70, 201, 40, true);
    assert.deepEqual(c.ShapePreview, face);
    c.Undo();
    assert.equal(c.ShapePreview.length, 0);
    assert.equal(c.History.UndoCount, 1);
    assert.deepEqual(c.Document.Strokes, [original]);
    gesture(c, 20, 20, 130, 90);
    c.CancelShapePreview();
    assert.equal(c.ShapePreview.length, 0);
    assert.deepEqual(c.Document.Strokes, [original]);
    gesture(c, 20, 20, 130, 90);
    const other = new InkDocument();
    c.BindDocument(other);
    assert.equal(c.HasPendingShape, false);
    assert.equal(c.ShapePreview.length, 0);
    assert.equal(other.Count, 0);
  }
});

test('a multi-path figure can be picked by one dash, moved and cloned independently', () => {
  const c = new InkController();
  c.SelectShape(ShapeKind.DashedLine);
  gesture(c, 32, 62, 250, 62);
  const strokes = c.Document.Strokes.slice();
  assert.ok(strokes.length > 3);
  const id = source(c).GroupId;
  c.Tool = InkTool.Select;
  gesture(c, 34, 62, 87, 91);
  assert.deepEqual(c.Selection, strokes);
  assert.ok(strokes.every(s => geometry(s).Transform[4] === 53 && geometry(s).Transform[5] === 29));
  c.Undo();
  assert.ok(strokes.every(s => geometry(s).Transform[4] === 0 && geometry(s).Transform[5] === 0));
  c.Redo();
  c.ClearSelection();
  gesture(c, 87, 91);
  c.CloneMode = true;
  c.BeginSelectionGesture();
  c.ApplySelectionGesture(createTranslationMatrix(0, 142));
  c.EndSelectionGesture();
  const clones = c.Document.Strokes.slice(strokes.length);
  assert.equal(clones.length, strokes.length);
  assert.equal(new Set(clones.map(group)).size, 1);
  assert.notEqual(group(clones[0]), id);
  assert.ok(strokes.every(s => group(s) === id && geometry(s).Transform[5] === 29));
  assert.ok(clones.every(s => geometry(s).Transform[5] === 171));
  c.ClearSelection();
  c.CloneMode = false;
  gesture(c, 87, 233);
  assert.deepEqual(c.Selection, clones);
  c.DeleteSelection();
  assert.deepEqual(c.Document.Strokes, strokes);
  c.Undo();
  assert.equal(c.Document.Count, strokes.length * 2);
  c.Undo();
  assert.deepEqual(c.Document.Strokes, strokes);
});

test('area eraser keeps surviving contours together and undo recovers the editable definition', () => {
  const c = new InkController();
  c.SelectShape(ShapeKind.DashedLine);
  gesture(c, 32, 62, 250, 62);
  const original = c.Document.Strokes.slice();
  const id = source(c).GroupId;
  c.Tool = InkTool.Eraser;
  c.EraserMode = InkEraserMode.Area;
  c.EraserRadius = 4;
  gesture(c, 36, 62);
  assert.ok(c.Document.Count > 0);
  assert.ok(c.Document.Strokes.every(s => group(s) === id && geometry(s).Construction === 4));
  c.Undo();
  assert.deepEqual(c.Document.Strokes, original);
  assert.ok(c.Document.Strokes.every(s => geometry(s).Construction === 0));
  c.Redo();
  assert.ok(c.Document.Strokes.every(s => geometry(s).Construction === 4));
  c.EraserMode = InkEraserMode.WholeStroke;
  const pt = c.Document.Strokes.at(-1).Points[0];
  gesture(c, pt.X, pt.Y);
  assert.equal(c.Document.Count, 0);
  c.Undo();
  assert.ok(c.Document.Count > 0);
});

test('polygon side count, grid settings, layer boundaries and provider data survive export and transform', () => {
  for (let n = 3; n <= 16; n++) {
    const c = new InkController();
    c.PolygonVertexCount = n;
    parts(c, ShapeKind.Polygon);
    const stroke = c.Document.Strokes[0];
    assert.equal(geometry(stroke).Vertices.length, n * 2);
    assert.equal(stroke.Points.length, n + 1);
    assert.ok(Math.abs(stroke.Points[0].X - stroke.Points.at(-1).X) < 1e-5);
  }
  const c = new InkController();
  c.GridOptions.rows = 3;
  c.GridOptions.columns = 7;
  parts(c, ShapeKind.TableGrid);
  const strokes = c.Document.Strokes;
  const [first] = strokes;
  assert.equal(geometry(first).GridOptions.Columns, 7);
  const other = first.clone();
  other.InkLayerIndex++;
  const unrelated = first.clone();
  unrelated.ShapeSource.Provider = 'third.party';
  const all = [...strokes, other, unrelated];
  assert.deepEqual(expandGroups(all, [first]), strokes);
  for (const payload of ['{bad}', '{}', 'null', '1'.repeat(100000)]) {
    const corrupt = first.clone();
    corrupt.ShapeSource.Definition = payload;
    transformStroke(corrupt, createTranslationMatrix(5, 10), false);
    assert.equal(corrupt.ShapeSource.Definition, payload);
  }
  const definition = unrelated.ShapeSource.Definition;
  transformStroke(unrelated, createTranslationMatrix(5, 10), false);
  assert.equal(unrelated.ShapeSource.Definition, definition);
});
test('selection outline tracks actual hit targets through drag previews, pan, zoom, resize and rotation', () => {
  const c = new InkController();
  parts(c, ShapeKind.Cuboid);
  c.Tool = InkTool.Select;
  gesture(c, 30, 80);
  assert.equal(c.Selection.length, c.Document.Count);
  const first = c.selectionScreenHandles();
  assert.equal(first.length, 9);
  c.onPointerDown(pointer(68, 100));
  c.onPointerMove(pointer(241, 163));
  const moved = c.selectionScreenHandles();
  const near = (a, b) => assert.ok(Math.abs(a - b) < .001, a + ' vs. ' + b);
  moved.forEach((h, i) => {
    near(h.X - first[i].X, 173);
    near(h.Y - first[i].Y, 63);
  });
  c.onPointerUp(pointer(241, 163));
  assert.deepEqual(c.selectionScreenHandles(), moved);
  c.Undo();
  assert.deepEqual(c.selectionScreenHandles(), first);
  c.Redo();
  c.ViewTransform = createScaleMatrix(2.5, 2.5);
  c.ViewTransform.M31 = -127;
  c.ViewTransform.M32 = 14;
  const zoomed = c.selectionScreenHandles();
  near(zoomed[0].X, moved[0].X * 2.5 - 127);
  near(zoomed[0].Y, moved[0].Y * 2.5 + 14);
  near(zoomed[0].Y - zoomed[4].Y, 28);
  const br = zoomed[2];
  gesture(c, br.X, br.Y, br.X + 61, br.Y + 42);
  const resized = c.selectionScreenHandles();
  near(resized[2].X, br.X + 61);
  near(resized[2].Y, br.Y + 42);
  c.TransformSelectionUndoable(createRotationMatrix(.6), 'rotate');
  const handles = c.selectionScreenHandles();
  assert.notEqual(handles[0].Y, handles[1].Y);
  const tx = (handles[0].X + handles[1].X) / 2;
  const ty = (handles[0].Y + handles[1].Y) / 2;
  near(Math.hypot(tx - handles[4].X, ty - handles[4].Y), 28);
  const bounds = c.selectionFrameSummary().Bounds;
  const scene = buildSceneFromCommands([], null, { Left: bounds[0], Top: bounds[1], Right: bounds[2],
    Bottom: bounds[3], RotationRadians: .6, ScreenHandles: handles }, matrixToArray(c.ViewTransform));
  assert.ok(scene.Selection.ScreenSpace);
  assert.deepEqual(scene.Selection.Handles, handles);
  c.ClearSelection();
  assert.deepEqual(c.selectionScreenHandles(), []);
});
