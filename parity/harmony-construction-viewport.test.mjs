import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import test from 'node:test';
import { InkPoint, Matrix3x2, transformPointByMatrix } from '@inkcanvas/core';
import { sceneCommandForStroke } from '@inkcanvas/ink';
import { ConstructionHistory, constructionOperand, constructionPosition, copyConstruction, moveConstructionPoint }
  from '../harmony/entry/src/main/ets/pages/ConstructionEditor.ts';
import { solveConstruction } from '../harmony/entry/src/main/ets/pages/ConstructionSolver.ts';
import { constructionBoardStrokes, constructionPlacement, newConstruction, parseConstruction }
  from '../harmony/entry/src/main/ets/pages/GeometryConstruction.ts';
import { ConstructionFrameQueue, ConstructionPinch, constructionCompactLabels, constructionDockWidth, constructionGridStep, constructionPanelPadding,
  constructionQuickTileWidth, constructionSideDock, constructionTrayHeight, constructionTrayOverlays, hitConstructionShape,
  constructionStacksCoordinates, resizeConstructionViewport, zoomConstructionViewport }
  from '../harmony/entry/src/main/ets/pages/ConstructionViewport.ts';

test('construction layout provides a dock on wide or short windows without sacrificing the phone canvas', () => {
  assert.equal(constructionSideDock(390, 800), false);
  assert.equal(constructionSideDock(700, 370), true);
  assert.equal(constructionSideDock(830, 1070), true);
  assert.equal(constructionDockWidth(700), 210);
  assert.equal(constructionDockWidth(1366), 350);
});

test('geometry keeps six touchable tools visible at 320 vp and reserves space for graph gestures on short windows', () => {
  for (const [width, height] of [[320, 660], [390, 844], [500, 320], [700, 300], [1220, 760]]) {
    const tile = constructionQuickTileWidth(width, height, 6);
    assert.ok(tile >= 44);
    assert.ok(6 * tile + 5 * 4 <= width - 2 * constructionPanelPadding(height));
  }
  assert.equal(constructionSideDock(500, 320), true);
  assert.ok(500 - 2 * constructionPanelPadding(320) - constructionDockWidth(500) - 8 > 300);
  assert.equal(constructionTrayOverlays(320, 300), true);
  assert.equal(constructionTrayOverlays(500, 320), false);
  assert.equal(constructionTrayOverlays(320, 660), false);
  assert.equal(constructionTrayHeight(660, false), 217);
  assert.ok(constructionTrayHeight(410, true) < constructionTrayHeight(410, false));
  assert.equal(constructionCompactLabels(320, 660), true);
  assert.equal(constructionCompactLabels(500, 320), true);
  assert.equal(constructionCompactLabels(390, 844), false);
  assert.equal(constructionStacksCoordinates(500, 320), true);
  assert.equal(constructionStacksCoordinates(700, 370), true);
  assert.equal(constructionStacksCoordinates(320, 660), false);
  assert.equal(constructionStacksCoordinates(900, 1050), false);
});

test('geometry coalesces 240 pointer events into 60 draws and ignores callbacks from a dismissed panel', () => {
  const scheduled = [], painted = [];
  let sample = 0;
  const frames = new ConstructionFrameQueue(next => scheduled.push(next), () => painted.push(sample));
  for (let frame = 0; frame < 60; frame++) {
    for (let input = 0; input < 4; input++) {
      sample++;
      frames.request();
    }
    assert.equal(scheduled.length, 1);
    scheduled.shift()();
  }
  assert.deepEqual(painted, Array.from({ length: 60 }, (_, index) => (index + 1) * 4));
  frames.request();
  frames.reset();
  frames.request();
  scheduled.shift()();
  assert.equal(painted.length, 60);
  scheduled.shift()();
  assert.equal(painted.length, 61);
});

test('geometry pinch keeps the anchor through pointer reordering and rebaselines when a finger is replaced', () => {
  const pinch = new ConstructionPinch();
  const a = { id: 1, x: 80, y: 80 }, b = { id: 2, x: 120, y: 80 }, c = { id: 3, x: 400, y: 380 };
  const initial = new Matrix3x2(40, 0, 0, -40, 150, 170);
  assert.equal(pinch.update(initial, [a, b]), initial);
  const next = pinch.update(initial, [c, { ...b, x: 160 }, a]);
  assert.equal(next.M11, 80);
  assert.deepEqual(constructionPosition(next, 120, 80), constructionPosition(initial, 100, 80));
  assert.equal(pinch.update(next, [c, a]), next);
  assert.equal(pinch.update(next, [a, c]), next);
  pinch.reset();
  assert.equal(pinch.update(next, [a, b]), next);
});

test('geometry drag changes only the free point, updates dependent geometry and undoes the entire gesture', () => {
  const model = newConstruction();
  const before = solveConstruction(model);
  const point = model.points.find(item => item.label === 'C');
  const view = new Matrix3x2(40, 0, 0, -40, 200, 180);
  const marker = transformPointByMatrix(view, point.x, point.y);
  const down = [marker.X + 12, marker.Y - 4];
  const position = constructionPosition(view, down[0] + 30 - 12, down[1] - 16 + 4);
  const moved = moveConstructionPoint(model, 'C', ...position);
  const after = solveConstruction(moved);
  assert.deepEqual([after.points.get('C').X, after.points.get('C').Y], [point.x + 0.75, point.y + 0.4]);
  assert.notDeepEqual(before.paths.get(model.shapes[0].label), after.paths.get(model.shapes[0].label));
  assert.equal(moved.shapes, model.shapes);
  assert.equal(moveConstructionPoint(moved, 'C', ...position), moved);
  assert.equal(moveConstructionPoint(moved, 'M', 6, 7), moved);
  assert.equal(moveConstructionPoint(moved, 'C', Infinity, 0), moved);
  const history = new ConstructionHistory();
  history.push(model);
  assert.deepEqual(history.undo(moved), model);
  assert.deepEqual(history.redo(model), copyConstruction(moved));
});

test('geometry closes and records exactly one drag on mouse release or a touch-up without coordinates', () => {
  const source = readFileSync(new URL('../harmony/entry/src/main/ets/pages/ConstructionPanel.ets', import.meta.url), 'utf8');
  const methods = ['applyDrag', 'stopGesture', 'releasePointer', 'touch', 'mouseReleased'].map(name => {
    const body = source.match(new RegExp(`^  private ${name}\\([^]*?^  }`, 'm'))?.[0];
    assert.ok(body, `Missing geometry handler ${name}`);
    return body;
  }).join('\n');
  const TouchType = { Cancel: 0, Up: 1 }, MouseAction = { Release: 1 };
  const createPanel = new Function('constructionPosition', 'moveConstructionPoint', 'TouchType', 'MouseAction',
    `return ${stripTypeScriptTypes(`class ConstructionInteraction { ${methods} }`, { mode: 'transform' })}`);
  const Panel = createPanel(constructionPosition, moveConstructionPoint, TouchType, MouseAction);
  function dragging() {
    const model = newConstruction();
    const state = new Panel();
    Object.assign(state, { model, beforeDrag: model, pointer: 17, drag: 'C', pendingDrag: [1, 3],
      dragOffsetX: 0, dragOffsetY: 0, placement: new Matrix3x2(40, 0, 0, -40, 160, 272),
      frames: { reset() {} }, pinch: { reset() {} }, history: new ConstructionHistory(), draw() {} });
    return state;
  }
  const touch = dragging();
  touch.touch({ type: TouchType.Up, touches: [{ id: 17 }], changedTouches: [{ id: 18 }] });
  assert.equal(touch.history.canUndo(), false);
  touch.touch({ type: TouchType.Up, touches: [], changedTouches: [] });
  assert.equal(touch.canUndo, true);
  assert.equal(touch.model.points.find(point => point.label === 'C').x, 1);
  touch.mouseReleased({ action: MouseAction.Release, x: 214, y: 192 });
  assert.equal(touch.history.undo(touch.model).points.find(point => point.label === 'C').x, 0);
  assert.equal(touch.history.canUndo(), false);

  const mouse = dragging();
  mouse.mouseReleased({ action: MouseAction.Release, x: 214, y: 192 });
  assert.equal(mouse.canUndo, true);
  assert.equal(mouse.model.points.find(point => point.label === 'C').x, 1.35);
  mouse.touch({ type: TouchType.Up, touches: [], changedTouches: [{ id: 17, x: 214, y: 192 }] });
  const original = mouse.history.undo(mouse.model);
  assert.equal(original.points.find(point => point.label === 'C').x, 0);
  assert.equal(mouse.history.canUndo(), false);
  assert.equal(mouse.history.redo(original).points.find(point => point.label === 'C').x, 1.35);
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
