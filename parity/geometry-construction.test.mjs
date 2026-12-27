import test from 'node:test';
import assert from 'node:assert/strict';
import { Matrix3x2, StrokeAttributes, matrixFromArray, transformPointByMatrix } from '@inkcanvas/core';
import { InkController } from '../harmony/ink/src/main/ets/InkController.ts';
import { InkTool } from '../harmony/ink/src/main/ets/ControllerTypes.ts';
import { constructionNumber, constructionPaths, constructionPlacement, constructionStrokes, newConstruction,
  parseConstruction, solveConstruction } from '../harmony/entry/src/main/ets/pages/GeometryConstruction.ts';

import { ConstructionHistory, appendConstruction, constructionPosition, hitConstructionPoint }
  from '../harmony/entry/src/main/ets/pages/ConstructionEditor.ts';

test('touch editor maps points through the active view, validates tools and bounds undo history', () => {
  let model = newConstruction();
  const placement = constructionPlacement(model, 360, 460);
  const a = transformPointByMatrix(placement, -2, -1);
  assert.equal(hitConstructionPoint(model, placement, a.X + 7, a.Y - 5), 'A');
  assert.deepEqual(constructionPosition(placement, a.X, a.Y), [-2, -1]);
  assert.equal(hitConstructionPoint(model, placement, 2, 2), '');
  assert.equal(appendConstruction(model, 'circle', ['A', 'A']), undefined);
  assert.equal(appendConstruction(model, 'threePointCircle', ['A', 'B', 'M']), undefined);
  const history = new ConstructionHistory();
  history.push(model);
  model = appendConstruction(model, 'point', [], 2.5, -4);
  assert.equal(model.points.at(-1).label, 'D');
  model = appendConstruction(model, 'circle', ['M', 'A']);
  const circle = model.shapes.at(-1).label;
  model = appendConstruction(model, 'midpoint', [circle]);
  model = appendConstruction(model, 'line', ['A', 'B']);
  const axis = model.shapes.at(-1).label;
  model = appendConstruction(model, 'intersect', [axis, circle]);
  const state = solveConstruction(model);
  pos(state, model.points.at(-2).label, -2, -1);
  pos(state, model.points.at(-1).label, 2, -1);
  const before = history.undo(model);
  assert.deepEqual(before, newConstruction());
  assert.deepEqual(history.redo(before), model);
  for (let i = 0; i < 34; i++) { history.push(model); model.points[0].x = i; }
  let count = 0;
  while (history.canUndo()) { model = history.undo(model); count++; }
  assert.equal(count, 32);
  assert.equal(model.points[0].x, 1);
  history.push(model);
  assert.equal(history.canRedo(), false);
});

const free = (label, x, y, visible = true) => ({ label, x, y, inputs: [], visible });
const shape = (label, kind, ...inputs) => ({ label, kind, inputs, visible: true });
const point = (label, kind, ...inputs) => ({ ...shape(label, kind, ...inputs), x: 0, y: 0 });
const pos = (result, name, x, y) => {
  const p = result.points.get(name);
  assert.ok(p && Math.abs(p.X - x) < 1e-7 && Math.abs(p.Y - y) < 1e-7,
    name + ' expected [' + x + ',' + y + '], got [' + p?.X + ',' + p?.Y + ']');
};

test('order-independent GGB dependencies update after moving a hidden point', () => {
  const model = { points: [point('I', 'intersection', 'base', 'bisector'), point('J', 'intersection', 'pl', 'perp'),
    point('M', 'midpoint', 's'), free('A', 0, 0), free('B', 4, 0, false), free('C', 0, 2)],
    shapes: [shape('pl', 'line', 'C', 'base'), shape('bisector', 'bisector', 's'),
      shape('perp', 'perpendicular', 'B', 'base'), shape('base', 'line', 'A', 'B'), shape('s', 'segment', 'A', 'B')], skipped: 0 };
  const first = solveConstruction(model);
  assert.equal(first.unresolved, 0);
  pos(first, 'I', 2, 0);
  pos(first, 'J', 4, 2);
  pos(first, 'M', 2, 0);
  model.points[4].x = 8;
  const second = solveConstruction(model);
  pos(second, 'J', 8, 2);
  pos(second, 'M', 4, 0);
  assert.equal(constructionPaths(model, second).filter(p => p.length === 1).length, 5);
});

test('circumcircle and intersections retain both branches while tangencies and degenerate objects stay finite', () => {
  const model = { points: [free('A', -5, 0), free('B', 5, 0), free('C', 0, 5), free('D', 6, 0),
    point('O', 'center', 'circ'), point('I', 'intersection', 'axis', 'circ'),
    { ...point('J', 'intersection', 'circ', 'axis'), branch: 1 },
    point('K', 'intersection', 'circ', 'second'), { ...point('L', 'intersection', 'circ', 'second'), branch: 1 }],
    shapes: [shape('second', 'circle', 'D', '5'), shape('circ', 'circle', 'A', 'B', 'C'), shape('axis', 'line', 'A', 'B')],
    skipped: 0 };
  let result = solveConstruction(model);
  assert.equal(result.unresolved, 0);
  pos(result, 'O', 0, 0); pos(result, 'I', -5, 0); pos(result, 'J', 5, 0);
  pos(result, 'K', 3, 4); pos(result, 'L', 3, -4);
  model.points[3].x = 10;
  result = solveConstruction(model);
  pos(result, 'K', 5, 0);
  assert.equal(result.points.has('L'), false);
  model.points[2].y = 0;
  result = solveConstruction(model);
  assert.equal(result.paths.has('circ'), false);
  assert.equal(result.points.has('O'), false);
  assert.ok(constructionPaths(model, result).flat().every(p => Number.isFinite(p.X + p.Y)));
});

test('GGB vector, closest point, transformations, centroid, angle bisector and ray bounds', () => {
  const model = { points: [free('A', 0, 0), free('B', 3, 0), free('C', 0, 6), free('P', -4, 2),
    point('D', 'rotate', 'B', '90°'), point('E', 'dilate', 'B', '2', 'A'), point('F', 'reflect', 'P', 's'),
    point('G', 'translate', 'P', 'v'), point('H', 'closest', 's', 'P'), point('I', 'centroid', 'poly'),
    point('J', 'intersection', 'ang', 'diag'), point('Out', 'intersection', 'ray', 'vertical')],
    shapes: [shape('s', 'segment', 'A', 'B'), shape('v', 'vector', 'B', 'C'), shape('poly', 'polygon', 'A', 'B', 'C'),
      shape('ang', 'angleBisector', 'B', 'A', 'C'), shape('diag', 'line', 'B', 'C'),
      shape('ray', 'ray', 'A', 'B'), shape('vertical', 'perpendicular', 'P', 's')], skipped: 0 };
  const result = solveConstruction(model);
  pos(result, 'D', 0, 3); pos(result, 'E', 6, 0); pos(result, 'F', -4, -2); pos(result, 'G', -7, 8);
  pos(result, 'H', 0, 0); pos(result, 'I', 1, 2); pos(result, 'J', 2, 2);
  assert.equal(result.points.has('Out'), false);
  assert.equal(result.unresolved, 1);
  const paths = constructionPaths(model, result);
  assert.equal(paths[2].length, 3);
  assert.equal(paths[2][1].Y, 6);
  assert.equal(paths[3][0], paths[3].at(-1));
});

test('cyclic references and missing vertices are not converted to midpoints or partial polygons', () => {
  const model = { points: [free('A', 0, 0), free('B', 3, 4), point('M', 'midpoint', 'N', 'B'),
    point('N', 'midpoint', 'M', 'A')], shapes: [shape('bad', 'polygon', 'A', 'B', 'Missing')], skipped: 0 };
  const result = solveConstruction(model);
  assert.equal(result.unresolved, 3);
  assert.equal(constructionPaths(model, result).length, 2);
  assert.throws(() => parseConstruction('{"points":null}'));
  assert.throws(() => parseConstruction(JSON.stringify({ ...model, placement: [1, 2, 2, 4, 5, 6] })));
  assert.throws(() => parseConstruction(JSON.stringify({ ...model, points: [...model.points, free('A', 2, 4)] })));
  for (const value of ['', '-', '1e', '0x20', 'Infinity', '1e12']) assert.equal(constructionNumber(value), undefined);
  assert.equal(constructionNumber(' -.125e+2 '), -12.5);
});

test('large numeric circles fit the preview independent of their distance from the origin', () => {
  const model = { points: [free('A', 1e6, -1e6)], shapes: [shape('c', 'circle', 'A', '300')], skipped: 0 };
  const placement = constructionPlacement(model, 800, 480);
  const strokes = constructionStrokes(model, placement, new StrokeAttributes(), 'preview');
  assert.equal(strokes.length, 2);
  assert.equal(strokes[0].Points.length, 97);
  for (const p of strokes[0].Points) assert.ok(Math.abs(Math.hypot(p.X - 400, p.Y - 240) - 120) < 1e-6);
});

test('reopening after group transform preserves placement, attributes, layer and undo/redo on control point edit', () => {
  const model = newConstruction();
  const controller = new InkController();
  const placement = constructionPlacement(model, 1024, 768);
  const strokes = constructionStrokes(model, placement, new StrokeAttributes(), 'group');
  assert.ok(strokes.every(s => s.IsCompleted));
  assert.equal(controller.InsertStrokes(strokes, 'insert'), true);
  controller.Tool = InkTool.Select;
  controller.SelectAll();
  controller.TransformSelection(new Matrix3x2(0, 2, -2, 0, 23, 51));
  const stroke = controller.Document.Strokes[0];
  const parsed = parseConstruction(stroke.ShapeSource.Definition, stroke.exportObjectFrame());
  const origin = transformPointByMatrix(matrixFromArray(parsed.placement), -2, -1);
  assert.equal(origin.X, stroke.Points[0].X); assert.equal(origin.Y, stroke.Points[0].Y);
  parsed.points[1].x = 3;
  const edited = constructionStrokes(parsed, matrixFromArray(parsed.placement), stroke.Attributes, 'group');
  assert.equal(controller.ReplaceShapeGroup('group', edited, 'edit'), true);
  assert.equal(edited[0].InkLayerIndex, stroke.InkLayerIndex);
  assert.equal(edited[0].Attributes.BaseWidth, stroke.Attributes.BaseWidth);
  assert.equal(edited[0].Points[0].X, origin.X);
  assert.notEqual(edited[0].Points[1].Y, stroke.Points[1].Y);
  controller.Undo();
  assert.equal(controller.Document.Strokes[0], stroke);
  controller.Redo();
  assert.equal(controller.Document.Strokes[0], edited[0]);
});
