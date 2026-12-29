import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { InkColor, InkPoint, InkStroke, StrokeAttributes, TaperKind } from '@inkcanvas/core';
import { ScriptContactPair } from '../harmony/core/src/main/ets/ink/SmartScriptBatchBudget.ts';
import { inferCrossbars } from '../harmony/core/src/main/ets/ink/SmartScriptCrossbars.ts';
import { SmartScriptMode, smartScriptOptions } from '../harmony/core/src/main/ets/ink/SmartScriptEngine.ts';
import { refineStableSmartScriptBatch } from '../harmony/core/src/main/ets/ink/SmartScriptOnline.ts';
import { connectedScriptSpacing } from '../harmony/core/src/main/ets/ink/SmartScriptSpacing.ts';
import { InkController } from '../harmony/ink/src/main/ets/InkController.ts';
import { InkTool, PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';

const fixture = JSON.parse(readFileSync(new URL('../shared/mobile/ink-crossbars.json', import.meta.url), 'utf8'));

function stroke(row, scale = 1) {
  const attributes = new StrokeAttributes();
  attributes.BaseWidth = fixture.baseWidth * scale;
  attributes.TaperKind = TaperKind.None;
  const ink = new InkStroke(attributes);
  ink.restorePoints(Array.from({ length: row.length / 2 }, (_, i) =>
    new InkPoint(row[i * 2] * scale, row[i * 2 + 1] * scale, .5, attributes.BaseWidth, i * 8, 12, -8, true)));
  ink.IsCompleted = true;
  return ink;
}

function differences(ink, pairs) {
  return pairs.map(([a, b]) => ink[b].bounds().centerX() - ink[a].bounds().centerX());
}

function checkLayout(baseline, outcomes, scale) {
  const within = differences(baseline, fixture.withinGlyph);
  const spacing = outcomes.map(strokes => differences(strokes, fixture.betweenGlyphs));
  for (const strokes of outcomes) {
    differences(strokes, fixture.withinGlyph).forEach((x, i) => assert.ok(Math.abs(x - within[i]) / scale <= fixture.maxInternalDrift));
  }
  spacing.at(-1).forEach((x, i) => assert.ok((x - spacing[0][i]) / scale >= fixture.minSpacingResponse));
  for (let i = 1; i < spacing.length; i++) assert.ok(spacing[i].every((x, j) => x >= spacing[i - 1][j] - 1e-7));
}

test('Harmony detached crossbars stay with their glyph through every shared spacing, scale and input order', () => {
  const options = smartScriptOptions(SmartScriptMode.Off);
  for (const vectors of [fixture.strokes, fixture.deviceStrokes]) for (const scale of fixture.scales) {
    const original = vectors.map(row => stroke(row, scale));
    for (const reverse of [false, true]) {
      const input = reverse ? original.slice().reverse() : original;
      const outcomes = fixture.characterSpacing.map(adjustment => {
        const result = refineStableSmartScriptBatch(input, options, adjustment) ?? input;
        return reverse ? result.slice().reverse() : result;
      });
      checkLayout(original, outcomes, scale);
      for (const adjusted of outcomes) {
        adjusted.forEach((ink, i) => {
          const before = original[i].Points;
          const dx = ink.Points[0].X - before[0].X;
          ink.Points.forEach((p, j) => {
            assert.ok(Math.abs(p.X - before[j].X - dx) < 1e-7);
            assert.deepEqual(p.toArray().slice(1), before[j].toArray().slice(1));
          });
        });
      }
    }
  }
});

test('Harmony inference requires a unique bar with a matching attached crossbar on the other end', () => {
  const stem = stroke([50, 0, 50, 30, 50, 60]);
  const top = stroke([20, 0, 50, 0, 80, 0]);
  const bottom = stroke([10, 72, 50, 72, 88, 72]);
  const pairs = [new ScriptContactPair(0, 1), new ScriptContactPair(1, 2)];
  assert.deepEqual([...inferCrossbars([top, stem, bottom], [0, 0, 2], pairs)], [[2, 1]]);
  assert.deepEqual([...inferCrossbars([bottom, stem, top], [0, 1, 1], pairs)], [[0, 1]]);
  assert.equal(inferCrossbars([top, stem, bottom], [0, 1, 2], pairs).size, 0);
  const unrelated = stroke([48, 72, 74, 72, 100, 72]);
  assert.equal(inferCrossbars([top, stem, unrelated], [0, 0, 2], pairs).size, 0);
  const beyondCell = stroke([10, 77, 50, 77, 88, 77]);
  assert.equal(inferCrossbars([top, stem, beyondCell], [0, 0, 2], pairs).size, 0);
  const tied = stroke([10, 72.25, 50, 72.25, 88, 72.25]);
  assert.equal(inferCrossbars([top, stem, bottom, tied], [0, 0, 2, 3], [...pairs, new ScriptContactPair(1, 3)]).size, 0);
  bottom.Attributes.Color = InkColor.fromPackedArgb(0xFFAA5522);
  assert.equal(inferCrossbars([top, stem, bottom], [0, 0, 2], pairs).size, 0);
  bottom.Attributes.Color = top.Attributes.Color;
  bottom.InkLayerIndex = 1;
  assert.equal(inferCrossbars([top, stem, bottom], [0, 0, 2], pairs).size, 0);
});

test('Harmony ambiguous stems and attached crossbars are rejected independently of candidate order', () => {
  const bar = stroke([10, 72, 50, 72, 90, 72]);
  const axes = [[38, 63], [50, 62.4], [62, 61.8]].flatMap(([x, end]) => [
    stroke([x - 26, 0, x, 0, x + 26, 0]), stroke([x, 0, x, end / 2, x, end])
  ]);
  const pairSets = [0, 2, 4].map(i => [new ScriptContactPair(i, i + 1), new ScriptContactPair(i + 1, 6)]);
  const contacts = [0, 0, 2, 2, 4, 4, 6];
  for (const order of [[0, 1, 2], [0, 2, 1], [1, 2, 0], [1, 0, 2], [2, 0, 1], [2, 1, 0]]) {
    assert.equal(inferCrossbars([...axes, bar], contacts, order.flatMap(i => pairSets[i])).size, 0);
  }
  assert.deepEqual([...inferCrossbars([...axes, bar], contacts, [...pairSets[2], ...pairSets[0]])], [[6, 1]]);
  const opposite = stroke([13, .25, 38, .25, 63, .25]);
  const testAxes = [...axes.slice(0, 2), bar, opposite];
  const forward = [new ScriptContactPair(0, 1), new ScriptContactPair(1, 2), new ScriptContactPair(1, 3)];
  assert.equal(inferCrossbars(testAxes, [0, 0, 2, 0], forward).size, 0);
  assert.equal(inferCrossbars(testAxes, [0, 0, 2, 0], forward.slice().reverse()).size, 0);
});

test('Harmony glyph-width overlap safeguards preserve an ambiguous overlap while spacing still affects a true neighbor', () => {
  const strokes = [stroke([0, 0, 25, 32, 50, 60]), stroke([9, 58, 31, 58, 53, 58]), stroke([75, 0, 98, 28, 125, 60])];
  const near = connectedScriptSpacing(strokes, [0, 1, 2], .6);
  const far = connectedScriptSpacing(strokes, [0, 1, 2], 1.8);
  assert.equal(near[0].X, near[1].X);
  assert.equal(far[0].X, far[1].X);
  assert.ok(far[2].X - near[2].X > 2);
});

test('Harmony continuous strong writing, spacing presets and undo keep the existing glyphs intact', () => {
  const controller = new InkController();
  controller.SmartScriptMode = SmartScriptMode.Strong;
  controller.RecognizeShapes = false;
  controller.CurrentAttributes.BaseWidth = fixture.baseWidth;
  controller.CurrentAttributes.TaperKind = TaperKind.None;
  fixture.strokes.forEach((row, ordinal) => {
    const points = Array.from({ length: row.length / 2 }, (_, i) => new PointerSample(
      1, row[i * 2], row[i * 2 + 1], .5, 0, 0, PointerKind.Pen, ordinal * 200 + i * 8, false, false));
    controller.onPointerDown(points[0]);
    points.slice(1).forEach(p => controller.onPointerMove(p));
    controller.onPointerUp(points.at(-1));
  });
  controller.Tool = InkTool.Select;
  controller.SelectAll();
  const original = controller.Document.Strokes.slice();
  assert.ok(controller.AdjustSelectionSpacing(.6));
  const near = controller.Document.Strokes.slice();
  assert.ok(controller.AdjustSelectionSpacing(1.8));
  const far = controller.Document.Strokes.slice();
  checkLayout(original, [near, far], 1);
  controller.Undo();
  assert.deepEqual(controller.Document.Strokes, near);
  controller.Redo();
  assert.deepEqual(controller.Document.Strokes, far);
  controller.Selection = controller.Selection.filter(ink => ink !== far[4]);
  controller.AdjustSelectionSpacing(1.2);
  const partial = controller.Document.Strokes;
  assert.equal(partial[4], far[4]);
  const baselineDeltas = differences(far, fixture.withinGlyph);
  differences(partial, fixture.withinGlyph).forEach((delta, i) => assert.ok(Math.abs(delta - baselineDeltas[i]) <= fixture.maxInternalDrift));
});
