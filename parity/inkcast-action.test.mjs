import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import test from 'node:test';
import { matrixFromArray, transformPointByMatrix } from '@inkcanvas/core';
import { InkController } from '@inkcanvas/ink';
import { parseInkAction, encodeInkAction, captureInkAction, placeInkAction, pointCount, INK_ACTION_LIMIT }
  from '../harmony/entry/src/main/ets/pages/InkCastAction.ts';

const sample = readFileSync(new URL('../samples/InkCast/lesson.inkaction.json', import.meta.url), 'utf8');

test('InkCast restores editable template strokes at the viewport centre and inserts as a single undo action', () => {
  const action = parseInkAction(sample);
  const controller = new InkController();
  controller.Document.restoreInkLayers(2);
  controller.SetActiveInkLayer(1);
  controller.ViewTransform = matrixFromArray([0, 2, -2, 0, 180, -40]);
  const strokes = placeInkAction(action, 1200, 600, controller.ViewTransform);
  assert.equal(strokes.length, 5);
  assert.equal(pointCount(action), 19);
  assert.ok(strokes.every(s => s.IsCompleted && s.ShapeSource === null));
  assert.equal(strokes[2].Attributes.IsHighlighter, true);
  assert.equal(strokes[2].Attributes.HighlighterAlpha, 96);
  assert.equal(strokes[3].Points[1].Width, 2);
  assert.equal(strokes[3].Points[1].HasPressure, true);
  assert.equal(strokes[3].Points[1].Pressure, 0.75);
  assert.equal(strokes[3].Points[1].TiltX, -9);
  assert.equal(strokes[3].Points[1].TiltY, -18);
  assert.equal(strokes[4].InkWashSeed, 1949);
  assert.equal(strokes[4].InkWash.Dryness, .42);
  const centre = strokes[3].Points[1];
  const pixel = transformPointByMatrix(controller.ViewTransform, centre.X, centre.Y);
  assert.deepEqual([pixel.X, pixel.Y], [600, 300]);
  assert.ok(controller.InsertStrokes(strokes, 'InkCast'));
  assert.equal(controller.Document.Strokes.length, 5);
  assert.ok(controller.Document.Strokes.every(s => s.InkLayerIndex === 1));
  controller.Undo();
  assert.equal(controller.Document.Strokes.length, 0);
  controller.Redo();
  assert.equal(controller.Document.Strokes.length, 5);
});

test('InkCast drops any object IDs, layer assignments, frame and provider secrets on export', () => {
  const strokes = placeInkAction(parseInkAction(sample), 1200, 600, matrixFromArray([1, 0, 0, 1, 0, 0]));
  const first = strokes[0];
  first.FileId = 'never-export-me';
  first.InkLayerIndex = 5;
  first.ShapeSource = { GroupId: 'g', Provider: 'private', Definition: 'never-export-me' };
  const json = encodeInkAction(captureInkAction(strokes));
  assert.doesNotMatch(json, /never-export-me|FileId|ShapeSource|ObjectFrame|LayerOrder|InkLayerIndex/);
  const again = parseInkAction(json);
  assert.equal(again.Strokes[3].Points[2][7], 1);
  assert.equal(again.Strokes[4].InkWashSeed, 1949);
  assert.ok(Math.abs(again.Strokes[4].InkWash.Angle - 44) < 1e-6);
});

test('InkCast rejects unexpected operations, extensions, credentials, invalid numbers, duplicates and oversized templates', () => {
  for (const text of [
    sample.replace('ink.insert', 'clear'), sample.replace('"Version": 1', '"Version": 2'),
    sample.replace('"Version": 1', '"Version": 0, "Version": 1'),
    sample.replace('"Version": 1', '"Version": 1, "Path":"original.txt"'),
    sample.replace('"Width":2', '"Width":1e999'), sample.replace('"Width":2', '"Width":-1'),
    sample.replace('"Shape":true', '"Shape":"true"'), sample.replace('"Color":', '"Script":"X","Color":'),
    sample.replace('0.35,1,0,10,23,1', '1.1,1,0,10,23,1'),
    sample.replace('0.35,1,0,10,23,1', '0.35,1,0,91,23,1'),
    sample.replace('0.35,1,0,10,23,1', '0.35,1,0,10,23,2'),
    sample.replace('"Angle":44', '"Angle":181'), sample.replace('"Angle":44', '"Angle":null'),
    sample.replace('"Angle":44', '"Command":"shell","Angle":44'),
    sample.replace('"Color":', '"Color":5,"Color":'), sample + ' '.repeat(INK_ACTION_LIMIT),
    '{"Version":1,"Action":"ink.insert","Strokes":[]}', 'null', '[1,2]', 'not JSON'
  ]) assert.throws(() => parseInkAction(text), text.slice(0, 70));
  const simple = { Color: 0xffaa22ff, Width: 2, Points: [[1, 2, 0, 0, 4]] };
  const document = strokes => JSON.stringify({ Version: 1, Action: 'ink.insert', Strokes: strokes });
  const long = { ...simple, Points: Array(4096).fill(simple.Points[0]) };
  assert.equal(parseInkAction(document(Array(4).fill(long))).Strokes.length, 4);
  assert.throws(() => parseInkAction(document(Array(5).fill(long))));
  assert.throws(() => parseInkAction(document([{ ...long, Points: long.Points.concat(simple.Points) }])));
  assert.throws(() => parseInkAction(document(Array(257).fill(simple))));
});
