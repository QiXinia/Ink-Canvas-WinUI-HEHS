// Run with node --experimental-transform-types --experimental-loader ./parity/ts-resolve-loader.mjs tools/check-mobile-shapes.mjs
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { ShapeKind, generate, generateSolid, isTwoStepSolid, isHyperbola, createRotationMatrix,
  stringifyIcink, parseIcink } from '@inkcanvas/core';

import { InkController } from '@inkcanvas/ink';
import { PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';

const saved = new Map();
const payload = [];
for (let kind = 0; kind <= ShapeKind.CircularSegment; kind++) {
  for (const direction of [1, -1]) {
    const ink = new InkController();
    ink.SelectShape(kind);
    ink.PolygonVertexCount = direction === 1 ? 7 : 16;
    const drag = (x, y, dx, dy) => {
      ink.onPointerDown(new PointerSample(1, x, y));
      ink.onPointerMove(new PointerSample(1, x + dx, y + dy));
      ink.onPointerUp(new PointerSample(1, x + dx, y + dy));
    };
    drag(140, 132, 115 * direction, 78 * direction);
    if (isTwoStepSolid(kind) || isHyperbola(kind)) drag(283, 84, -34 * direction, 33 * direction);
    assert.ok(ink.Document.Count, ShapeKind[kind]);
    ink.SelectAll();
    const delta = createRotationMatrix(0.26 * direction);
    delta.M31 = 18;
    delta.M32 = -14;
    ink.TransformSelectionUndoable(delta, 'rotate and move');
    const strokes = parseIcink(stringifyIcink(ink.Document.Strokes));
    const source = strokes[0].ShapeSource;
    assert.ok(strokes.every(s => s.ShapeSource.GroupId === source.GroupId));
    assert.notEqual(JSON.parse(source.Definition).Transform[4], 0);
    payload.push(JSON.stringify(source));
    saved.set(source.GroupId.toLowerCase(), strokes);
  }
}

const root = fileURLToPath(new URL('../', import.meta.url));
const win = spawnSync('dotnet', ['run', '--file', 'tools/MobileShapeReference.cs', '--verbosity', 'quiet', '-p:NuGetAudit=false'],
  { cwd: root, input: payload.join('\n') + '\n', encoding: 'utf8', maxBuffer: 16 * 1024 * 1024 });
if (win.error) throw win.error;
assert.equal(win.status, 0, win.stderr + win.stdout.slice(0, 1500));
const attrs = { ColorPacked: 0xff000000, BaseWidth: 2, IsHighlighter: false, HighlighterAlpha: 96, TaperKind: 0 };
let restored = 0;
let count = 0;
let largest = 0;
const errors = [];
for (const line of win.stdout.split(/\r?\n/)) {
  if (!line.startsWith('{"name":') && !line.startsWith('{"saved":')) continue;
  const { name, kind, points, paths, saved: group } = JSON.parse(line);
  let strokes;
  let label;
  if (group) {
    strokes = saved.get(group);
    assert.ok(strokes);
    assert.equal(JSON.parse(strokes[0].ShapeSource.Definition).Kind, kind);
    label = 'restored ' + ShapeKind[kind] + ' ' + strokes[0].ShapeSource.Definition;
    restored++;
    saved.delete(group);
  } else {
    assert.equal(ShapeKind[name], kind, name);
    const [x, y, u, v, dx, dy] = points;
    strokes = dx || dy ? generateSolid(kind, x, y, u, v, dx, dy, attrs) : generate(kind, x, y, u, v, attrs);
    count++;
    label = name + ' ' + points.join(',');
  }
  if (paths.length !== strokes.length) {
    errors.push(label + ' strokes (Windows:Harmony) ' + paths.length + ':' + strokes.length);
    continue;
  }
  for (let i = 0; i < paths.length; i++) {
    const path = paths[i];
    const actual = strokes[i].Points;
    if (path.length !== actual.length) {
      errors.push(label + ' path ' + i + ' points (Windows:Harmony) ' + path.length + ':' + actual.length);
      break;
    }
    let delta = 0;
    for (const [j, [expectedX, expectedY]] of path.entries()) {
      delta = Math.max(delta, Math.abs(actual[j].X - expectedX), Math.abs(actual[j].Y - expectedY));
    }
    largest = Math.max(largest, delta);
    if (!(delta <= 0.002)) {
      errors.push(label + ' path ' + i + ' max error ' + delta);
      break;
    }
  }
}
assert.equal(count, 304); // 66 presets, 10 depth gestures, four drag directions
assert.equal(restored, 132);
assert.equal(saved.size, 0);
console.log('Windows / Harmony shape contours', count, 'comparisons,', restored, 'restored,', errors.length, 'differences, max delta', largest);
if (errors.length) {
  console.log(errors.join('\n'));
  process.exitCode = 1;
}
