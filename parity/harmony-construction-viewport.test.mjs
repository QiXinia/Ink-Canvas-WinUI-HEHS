import assert from 'node:assert/strict';
import test from 'node:test';
import { InkPoint, Matrix3x2, transformPointByMatrix } from '@inkcanvas/core';
import { sceneCommandForStroke } from '@inkcanvas/ink';
import { constructionOperand, constructionPosition } from '../harmony/entry/src/main/ets/pages/ConstructionEditor.ts';
import { solveConstruction } from '../harmony/entry/src/main/ets/pages/ConstructionSolver.ts';
import { constructionBoardStrokes, constructionPlacement, newConstruction, parseConstruction }
  from '../harmony/entry/src/main/ets/pages/GeometryConstruction.ts';
import { constructionDockWidth, constructionGridStep, constructionSideDock, hitConstructionShape,
  resizeConstructionViewport, zoomConstructionViewport }
  from '../harmony/entry/src/main/ets/pages/ConstructionViewport.ts';

test('construction layout provides a dock on wide or short windows without sacrificing the phone canvas', () => {
  assert.equal(constructionSideDock(390, 800), false);
  assert.equal(constructionSideDock(700, 370), true);
  assert.equal(constructionSideDock(830, 1070), true);
  assert.equal(constructionDockWidth(700), 210);
  assert.equal(constructionDockWidth(1366), 350);
});

test('a viewport resize keeps the same world center and a pinch keeps its world anchor', () => {
  const view = new Matrix3x2(40, 0, 0, -40, 119, 252);
  const resized = resizeConstructionViewport(view, 360, 560, 510, 350);
  assert.deepEqual(constructionPosition(resized, 255, 175), constructionPosition(view, 180, 280));
  const oldAnchor = constructionPosition(view, 139, 302);
  const pinched = zoomConstructionViewport(view, 2.25, 139, 302, 200, 130);
  assert.deepEqual(constructionPosition(pinched, 200, 130), oldAnchor);
  assert.equal(pinched.M11, 90);
  for (const scale of [0.0035, 2.9, 34, 935]) {
    const step = constructionGridStep(scale) * scale;
    assert.ok(step > 30 && step < 78, `grid spacing ${step} at scale ${scale}`);
  }
});

test('shape hit testing follows the visible line, ray, and circle beyond their anchor points', () => {
  const model = { points: [
    { label: 'A', x: 0, y: 0, inputs: [], visible: true },
    { label: 'B', x: 1, y: 0, inputs: [], visible: true },
    { label: 'C', x: 0, y: 3, inputs: [], visible: true },
    { label: 'D', x: 1, y: 3, inputs: [], visible: true },
    { label: 'E', x: 0, y: -3, inputs: [], visible: true },
    { label: 'F', x: 2, y: -3, inputs: [], visible: true }
  ], shapes: [
    { label: 'line', kind: 'line', inputs: ['A', 'B'], visible: true },
    { label: 'ray', kind: 'ray', inputs: ['C', 'D'], visible: true },
    { label: 'circle', kind: 'circle', inputs: ['E', 'F'], visible: true },
    { label: 'hidden', kind: 'line', inputs: ['C', 'D'], visible: false }
  ], skipped: 0 };
  const view = new Matrix3x2(35, 0, 0, -35, 180, 220);
  const solution = solveConstruction(model);
  function hit(x, y) {
    const point = transformPointByMatrix(view, x, y);
    return hitConstructionShape(model, solution, view, point.X, point.Y);
  }
  assert.equal(hit(-4, 0.1), 'line');
  assert.equal(hit(5, 3.1), 'ray');
  assert.equal(hit(-3, 3), '');
  assert.equal(hit(0, -5.1), 'circle');
  assert.equal(hit(0, -3), '');
  assert.equal(constructionOperand('parallel', 0), 'point');
  assert.equal(constructionOperand('parallel', 1), 'shape');
  assert.equal(constructionOperand('intersect', 0), 'shape');
  assert.equal(constructionOperand('midpoint', 0), 'either');
});

test('whiteboard geometry keeps dark-paper contrast, fill rings and labels in the editable group', () => {
  const model = newConstruction();
  const placement = constructionPlacement(model, 800, 500);
  const receivedLabels = [];
  const label = (text, left, top, scale) => {
    receivedLabels.push([text, scale]);
    return [[new InkPoint(left, top), new InkPoint(left + 3, top), new InkPoint(left + 3, top + 3)]];
  };
  const dark = constructionBoardStrokes(model, placement, 'lesson', '#FF1F1F1F', 0.5, label);
  const light = constructionBoardStrokes(model, placement, 'lesson', '#FFF2F2F2', 0.5, label);
  assert.deepEqual(receivedLabels.slice(0, 4), [['A', 0.5], ['B', 0.5], ['C', 0.5], ['M', 0.5]]);
  assert.ok(dark[1].Attributes.Color.R > 200);
  assert.ok(light[1].Attributes.Color.R < 80);
  assert.equal(dark[0].Attributes.Color.A, 0x44);
  assert.deepEqual(dark[0].ShapeSource.FilledContourLengths, [3]);
  assert.equal(sceneCommandForStroke(dark[0]).Contours[0].length, 6);
  assert.ok(dark.slice(-4).every(stroke => sceneCommandForStroke(stroke).Contours.length === 1));
  assert.ok(dark.every(stroke => stroke.ShapeSource.GroupId === 'lesson' && stroke.IsCompleted));
  const parsed = parseConstruction(dark[0].ShapeSource.Definition);
  assert.equal(parsed.labelScale, 0.5);
  assert.deepEqual(parsed.points, model.points);
});
