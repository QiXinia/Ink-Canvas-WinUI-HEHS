import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { InkColor } from '../harmony/core/src/main/ets/ink/InkColor.ts';
import { InkPoint } from '../harmony/core/src/main/ets/ink/InkPoint.ts';
import { InkStroke } from '../harmony/core/src/main/ets/ink/InkStroke.ts';
import { InkDocument } from '../harmony/core/src/main/ets/ink/InkDocument.ts';
import { StrokeAttributes, TaperKind } from '../harmony/core/src/main/ets/ink/StrokeAttributes.ts';
import { Point2 } from '../harmony/core/src/main/ets/math/Matrix3x2.ts';
import { refineScriptGeometry } from '../harmony/core/src/main/ets/ink/SmartScriptGeometry.ts';
import { refineStableSmartScriptBatch, refineStableSmartScriptOnline } from '../harmony/core/src/main/ets/ink/SmartScriptOnline.ts';
import {
  SmartScriptMode, adjustSmartScriptSpacing, isHandwritingStroke, refineSmartScriptOnline, refineSmartScriptStrokes,
  smartScriptOptions
} from '../harmony/core/src/main/ets/ink/SmartScriptEngine.ts';
import { parseSettings, stringifySettings } from '../harmony/core/src/main/ets/persistence/SettingsCodec.ts';
import { InkController } from '../harmony/ink/src/main/ets/InkController.ts';
import { InkTool, PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';

const vectors = JSON.parse(readFileSync(new URL('../shared/mobile/ink-reference.json', import.meta.url), 'utf8'));

function sample([x, y, pressure, width, time, hardware, tiltX, tiltY]) {
  return new InkPoint(x, y, pressure, width, time, tiltX, tiltY, hardware);
}

function restore(input) {
  const attributes = new StrokeAttributes();
  attributes.Color = InkColor.fromPackedArgb(input.color);
  attributes.BaseWidth = input.baseWidth;
  attributes.IsHighlighter = input.isHighlighter;
  attributes.HighlighterAlpha = input.highlighterAlpha;
  attributes.TaperKind = TaperKind.None;
  const stroke = new InkStroke(attributes);
  stroke.InkLayerIndex = input.layer;
  stroke.LayerOrder = input.layerOrder;
  stroke.IsRecognizedShape = input.recognized;
  stroke.restorePoints(input.points.map(sample));
  stroke.complete();
  return stroke;
}

function near(value, expected, context, tolerance = 0.002) {
  assert.ok(Math.abs(value - expected) <= tolerance, `${context} expected ${expected}, observed ${value}`);
}

for (const fixture of vectors.smartScript.geometry) {
  test(`Harmony SmartScript geometry matches Windows for ${fixture.id}`, () => {
    const result = refineScriptGeometry(fixture.input.map(([x, y]) => new Point2(x, y)), fixture.baseWidth,
      fixture.strength, fixture.straightenStrokes, fixture.optimizeCjk);
    assert.equal(result.length, fixture.expected.length);
    result.forEach((point, index) => {
      near(point.X, fixture.expected[index][0], `point ${index} X`);
      near(point.Y, fixture.expected[index][1], `point ${index} Y`);
    });
  });
}

test('Harmony near-axis straightening moves endpoints continuously and preserves the guarded cases', () => {
  const samples = (x, y) => Array.from({ length: 11 }, (_, i) => new Point2(200 + x * i / 10, 160 + y * i / 10));
  for (const [x, y, minor] of [[150, -25.5, 'Y'], [-136, 20.94, 'Y'], [18, -119, 'X'], [-17, 119, 'X'], [75, -12.75, 'Y']]) {
    const raw = samples(x, y);
    const result = refineScriptGeometry(raw, 2.5, 1, true);
    const originalDelta = raw.at(-1)[minor] - raw[0][minor];
    near(result.at(-1)[minor] - result[0][minor], originalDelta * 0.35, `ending delta ${x}, ${y}`);
    const sign = Math.sign(originalDelta);
    assert.ok(result.slice(1).every((point, i) => (point[minor] - result[i][minor]) * sign > 0));
    const disabled = refineScriptGeometry(raw, 2.5, 1, false);
    near(disabled.at(-1)[minor] - disabled[0][minor], originalDelta, 'disabled');
  }
  for (const [x, y] of [[110, 29], [8, 1]]) {
    const raw = samples(x, y);
    assert.deepEqual(refineScriptGeometry(raw, 2.5, 1), refineScriptGeometry(raw, 2.5, 1, false));
  }
  const hook = [[0, 0], [8, -1], [16, -2], [24, -3], [32, -4], [40, -5], [35, 0], [30, 3]]
    .map(([x, y]) => new Point2(x, y));
  const guarded = refineScriptGeometry(hook, 2.5, 1);
  assert.deepEqual(guarded[0], hook[0]);
  assert.deepEqual(guarded.at(-1), hook.at(-1));
  assert.ok(Math.max(...guarded.map(p => p.X)) > guarded.at(-1).X + 4);
});

for (const fixture of vectors.smartScript.cases) {
  test(`Harmony SmartScript matches Windows for ${fixture.id}`, () => {
    const strokes = fixture.strokes.map(restore);
    const options = smartScriptOptions(fixture.mode, fixture.characterSpacing, fixture.lineSpacing,
      fixture.straightenStrokes, fixture.alignLines, fixture.optimizeCjk);
    let actual;
    if (fixture.operation === 'online') {
      const updates = refineSmartScriptOnline(strokes[fixture.latestIndex], fixture.recentIndices.map(i => strokes[i]), options);
      actual = strokes.map(stroke => updates.get(stroke) ?? stroke);
    } else if (fixture.operation === 'adjustSpacing') {
      actual = adjustSmartScriptSpacing(strokes, fixture.characterSpacing, fixture.lineSpacing, fixture.optimizeCjk);
    } else {
      actual = refineSmartScriptStrokes(strokes, options);
    }
    actual ??= strokes;
    const changed = actual.flatMap((stroke, index) => stroke === strokes[index] ? [] : [index]);
    assert.deepEqual(changed, fixture.expected.map(row => row.index));
    for (const expected of fixture.expected) {
      const stroke = actual[expected.index];
      const input = expected.stroke;
      assert.equal(stroke.Id === strokes[expected.index].Id, expected.idPreserved);
      assert.equal(stroke.InkLayerIndex, input.layer);
      assert.equal(stroke.LayerOrder, input.layerOrder);
      assert.equal(stroke.Attributes.Color.packedArgb() >>> 0, input.color);
      assert.equal(stroke.Attributes.BaseWidth, input.baseWidth);
      assert.equal(stroke.IsCompleted, true);
      assert.equal(stroke.Count, input.points.length);
      stroke.Points.forEach((point, index) => {
        const ref = sample(input.points[index]);
        for (const field of ['X', 'Y', 'Width', 'TimeMs', 'TiltX', 'TiltY']) near(point[field], ref[field], `${expected.index}/${index} ${field}`);
        near(point.Pressure, ref.Pressure, `${expected.index}/${index} pressure`, 0.00001);
        assert.equal(point.HasPressure, ref.HasPressure);
      });
    }
  });
}

function board() {
  const controller = new InkController();
  controller.RecognizeShapes = false;
  controller.CurrentAttributes.TaperKind = TaperKind.None;
  return controller;
}

function write(controller, points, time = 0, x = 0, y = 0, canceled = false) {
  const packet = ([px, py, pressure, , timestamp, hardware, tiltX, tiltY]) => new PointerSample(
    1, px + x, py + y, pressure, 0, 0, PointerKind.Pen, time + timestamp, false, false, tiltX, tiltY, hardware);
  controller.onPointerDown(packet(points[0]));
  for (const point of points.slice(1)) controller.onPointerMove(packet(point));
  controller.onPointerUp(packet(points.at(-1)), canceled);
}

test('Harmony online SmartScript commits the new stroke and neighbor updates as one history action', () => {
  const fixture = vectors.smartScript.cases.find(item => item.id === 'mixed-strong');
  const controller = board();
  controller.SmartScriptMode = SmartScriptMode.Strong;
  write(controller, fixture.strokes[0].points, 1);
  write(controller, fixture.strokes[1].points, 200);
  const previous = controller.Document.Strokes.slice();
  write(controller, fixture.strokes[2].points, 400);
  assert.equal(controller.History.UndoCount, 3);
  const refined = controller.Document.Strokes.slice();
  assert.ok(refined[0] !== previous[0] || refined[1] !== previous[1]);
  assert.equal(refined.length, 3);
  controller.Undo();
  assert.deepEqual(controller.Document.Strokes, previous);
  controller.Redo();
  assert.deepEqual(controller.Document.Strokes, refined);
  controller.Undo();
  controller.SmartScriptMode = SmartScriptMode.Off;
  write(controller, fixture.strokes[2].points, 650);
  assert.equal(controller.Document.Strokes[0], previous[0]);
  assert.equal(controller.Document.Strokes[1], previous[1]);
  assert.equal(controller.History.RedoCount, 0);
});

test('Harmony SmartScript filters canceled input, annotations, tool switches and page/layer boundaries', () => {
  const fixture = vectors.smartScript.cases.find(item => item.id === 'mixed-strong');
  const controller = board();
  controller.SmartScriptMode = SmartScriptMode.Strong;
  write(controller, fixture.strokes[0].points, 1, 0, 0, true);
  const canceled = controller.Document.Strokes[0];
  const off = board();
  write(off, fixture.strokes[0].points, 1, 0, 0, true);
  assert.deepEqual(canceled.Points, off.Document.Strokes[0].Points);
  const old = controller.Document;
  controller.BindDocument(new InkDocument());
  controller.Document.restoreInkLayers(2);
  write(controller, fixture.strokes[1].points, 220);
  const layerZero = controller.Document.Strokes[0];
  assert.equal(controller.SetActiveInkLayer(1), true);
  controller.Tool = InkTool.Highlighter;
  write(controller, fixture.strokes[0].points, 360);
  const marker = controller.Document.Strokes[1];
  assert.equal(marker.Attributes.IsHighlighter, true);
  const shape = restore(fixture.strokes[1]);
  shape.IsRecognizedShape = true;
  shape.InkLayerIndex = 1;
  controller.Document.add(shape);
  controller.Tool = InkTool.Pen;
  write(controller, fixture.strokes[0].points, 500, 0, 0, true);
  assert.equal(controller.RefineHandwriting(false), true);
  assert.equal(controller.Document.Strokes[0], layerZero);
  assert.equal(controller.Document.Strokes[1], marker);
  assert.equal(controller.Document.Strokes[2], shape);
  assert.equal(old.Strokes[0], canceled);
  const committed = controller.Document.Strokes[3];
  controller.Undo();
  assert.notEqual(controller.Document.Strokes[3], committed);
  controller.Redo();
  assert.equal(controller.Document.Strokes[3], committed);
});

test('Harmony on-demand SmartScript works with online Off, preserves unselected ink and persists settings', () => {
  const fixture = vectors.smartScript.cases.find(item => item.id === 'mixed-strong');
  const controller = board();
  const strokes = fixture.strokes.map(restore);
  controller.Document.addRange(strokes);
  controller.Tool = InkTool.Select;
  controller.Selection = [strokes[0]];
  assert.equal(controller.HasHandwritingSelection, true);
  assert.equal(controller.RefineHandwriting(true), true);
  assert.notEqual(controller.Document.Strokes[0], strokes[0]);
  assert.equal(controller.Document.Strokes[1], strokes[1]);
  assert.equal(controller.Selection[0], controller.Document.Strokes[0]);
  controller.Undo();
  assert.equal(controller.Document.Strokes[0], strokes[0]);
  const established = { smartScript: 3, smartScriptCharacterSpacing: 1.2, smartScriptLineSpacing: 1.4,
    smartScriptStraightenStrokes: false, smartScriptAlignLines: false };
  const settings = parseSettings(JSON.stringify({ canvas: established }));
  const saved = parseSettings(stringifySettings(settings));
  for (const [key, expected] of Object.entries(established)) assert.equal(saved.canvas[key], expected);
  assert.equal(parseSettings('{}').canvas.smartScript, SmartScriptMode.Off);
});

test('Harmony SmartScript bounds online work during continuous handwriting', () => {
  const fixture = vectors.smartScript.geometry[0];
  const controller = board();
  controller.SmartScriptMode = SmartScriptMode.Strong;
  const points = fixture.input.map(([x, y], i) => [x, y, 0.65, 3, i * 5, true, 8, -6]);
  const start = performance.now();
  for (let i = 0; i < 65; i++) write(controller, points, i * 100, (i % 12) * 72, Math.floor(i / 12) * 130);
  assert.equal(controller.Document.Count, 65);
  assert.equal(controller.History.UndoCount, 65);
  assert.ok(performance.now() - start < 1500);
});

test('Harmony Smart Script advances from the current document after manual ink or options change', () => {
  const fixture = vectors.smartScript.cases.find(item => item.id === 'mixed-strong');
  for (const change of [controller => {
    controller.Selection = controller.Document.Strokes.slice();
    controller.ScaleSelectionWidth(1.35);
    controller.ClearSelection();
  }, controller => { controller.SmartScriptStraightenStrokes = false; }]) {
    const controller = board();
    controller.SmartScriptMode = SmartScriptMode.Strong;
    write(controller, fixture.strokes[0].points, 1);
    write(controller, fixture.strokes[1].points, 200);
    change(controller);
    const neighbors = controller.Document.Strokes.slice();
    const widths = neighbors.map(stroke => stroke.Points.map(point => point.Width));
    write(controller, fixture.strokes[2].points, 400);
    assert.equal(controller.Document.Strokes[0], neighbors[0]);
    assert.equal(controller.Document.Strokes[1], neighbors[1]);
    assert.deepEqual(neighbors.map(stroke => stroke.Points.map(point => point.Width)), widths);
  }
});

test('Harmony Smart Script leaves dense online input in place without giving up on separate short handwriting', () => {
  const fixture = vectors.smartScript.geometry.find(item => item.id === 'cjk-right-angle');
  const options = smartScriptOptions(SmartScriptMode.Strong);
  const ordinary = restore({ color: 0xff000000, baseWidth: 3, points: fixture.input.map(([x, y], i) =>
    [x, y, 0.5, 3, i * 5, true, 0, 0]) });
  const [left, top] = fixture.input[0];
  const dense = (count, x) => restore({ color: 0xff000000, baseWidth: 3,
    points: Array.from({ length: count }, (_, i) => [x + i / count * 20, top + 5 * Math.sin(i / 25), 0.5, 3, i, true, 0, 0]) });
  const current = dense(3000, left);
  const far = dense(3000, left + 500);
  assert.equal(refineStableSmartScriptOnline(current, [], options).size, 0);
  assert.equal(refineStableSmartScriptOnline(ordinary, [{ original: current, current }], options).size, 0);
  const unblocked = refineStableSmartScriptOnline(ordinary, [], options);
  assert.ok(unblocked.size > 0);
  const separate = refineStableSmartScriptOnline(ordinary, [{ original: far, current: far }], options);
  assert.deepEqual([...separate.values()].map(stroke => stroke.Points.map(point => [point.X, point.Y])),
    [...unblocked.values()].map(stroke => stroke.Points.map(point => [point.X, point.Y])));
  const crowded = Array.from({ length: 13 }, () => dense(1000, left)).map(stroke => ({ original: stroke, current: stroke }));
  assert.equal(refineStableSmartScriptOnline(ordinary, crowded, options).size, 0);
});

const anglePoints = vectors.smartScript.geometry.find(item => item.id === 'cjk-right-angle').input;
const angleSamples = anglePoints.map(([x, y], i) => [x, y, .5, 3, i * 8, true, 0, 0]);
const [angleLeft, angleTop] = anglePoints[0];

function straightSamples(count, x = angleLeft - 4, y = angleTop) {
  return Array.from({ length: count }, (_, i) => [x + i * .6, y, .5, 3, i * 8, true, 0, 0]);
}

test('Harmony protects a same-layer raw straight stroke at 1025 points without treating it as handwriting', () => {
  const options = smartScriptOptions(SmartScriptMode.Strong);
  const ordinary = restore({ color: 0xff000000, baseWidth: 3, layer: 0, points: angleSamples });
  const spine = (count, layer = 0, flags = {}) => restore({ color: 0xff114477, baseWidth: 3, layer,
    points: straightSamples(count), ...flags });
  const probe = (candidate) => refineStableSmartScriptOnline(ordinary, [{ original: candidate, current: candidate }], options);
  assert.equal(isHandwritingStroke(spine(1025)), false);
  assert.ok(probe(spine(1024)).has(ordinary));
  assert.equal(probe(spine(1025)).size, 0);
  assert.ok(probe(spine(1025, 1)).has(ordinary));
  assert.ok(probe(spine(1025, 0, { recognized: true })).has(ordinary));
  assert.ok(probe(spine(1025, 0, { isHighlighter: true })).has(ordinary));
});

test('Harmony caps the same-layer online context at exactly 12000 raw points', () => {
  const options = smartScriptOptions(SmartScriptMode.Strong);
  const ordinary = restore({ color: 0xff000000, baseWidth: 3, layer: 0, points: angleSamples });
  const neighbors = (cap, layer) => {
    const recent = [];
    for (let remaining = cap - ordinary.Count; remaining > 0; remaining -= 1000) {
      const stroke = restore({ color: 0xff114477, baseWidth: 3, layer,
        points: straightSamples(Math.min(1000, remaining), angleLeft + 70, angleTop) });
      recent.push({ original: stroke, current: stroke });
    }
    return recent;
  };
  assert.ok(refineStableSmartScriptOnline(ordinary, neighbors(12000, 0), options).has(ordinary));
  assert.equal(refineStableSmartScriptOnline(ordinary, neighbors(12001, 0), options).size, 0);
  assert.ok(refineStableSmartScriptOnline(ordinary, neighbors(12001, 1), options).has(ordinary));
});

test('Harmony refreshes long-ink protection from the current document after undo and redo', () => {
  const baseline = board();
  write(baseline, angleSamples, 12000);
  const raw = baseline.Document.Strokes[0].Points.map(({ X, Y }) => [X, Y]);
  const controller = board();
  controller.SmartScriptMode = SmartScriptMode.Strong;
  write(controller, straightSamples(1110), 0);
  const blocker = controller.Document.Strokes[0];
  assert.ok(blocker.Count > 1024);
  assert.equal(isHandwritingStroke(blocker), false);
  for (const time of [12000, 14000]) {
    write(controller, angleSamples, time);
    assert.equal(controller.Document.Strokes[0], blocker);
    assert.deepEqual(controller.Document.Strokes[1].Points.map(({ X, Y }) => [X, Y]), raw);
    controller.Undo();
  }
  controller.Undo();
  assert.equal(controller.Document.Count, 0);
  controller.Redo();
  write(controller, angleSamples, 16000);
  assert.deepEqual(controller.Document.Strokes[1].Points.map(({ X, Y }) => [X, Y]), raw);
  controller.Undo();
  controller.Undo();
  write(controller, angleSamples, 18000);
  assert.notDeepEqual(controller.Document.Strokes[0].Points.map(({ X, Y }) => [X, Y]), raw);
});

const continuous = JSON.parse(readFileSync(new URL('../shared/mobile/ink-continuous.json', import.meta.url), 'utf8'));
const detached = JSON.parse(readFileSync(new URL('../shared/mobile/ink-detached.json', import.meta.url), 'utf8'));
const handwriting = JSON.parse(readFileSync(new URL(`../shared/mobile/${detached.sample}`, import.meta.url), 'utf8')).strokes;

test('a detached hook follows the closest eligible body and stays still if both bodies are equally close', () => {
  const contest = detached.contest;
  const options = smartScriptOptions(SmartScriptMode.Balanced);
  for (const scale of detached.scales) for (const fixture of contest.cases) {
    const make = proposal => contest.strokes.map((row, index) => {
      const dx = (index === contest.hook ? fixture.shift : 0) + (proposal ? contest.proposalDx[index] : 0);
      return restore({ color: 0xff000000, baseWidth: 3 * scale, layer: 0,
        points: Array.from({ length: row.length / 2 }, (_, i) =>
          [(row[i * 2] + dx) * scale, row[i * 2 + 1] * scale, 0.5, 3 * scale, i * 8, false, 0, 0]) });
    });
    for (const reverse of [false, true]) {
      const original = make(false);
      const proposal = make(true);
      if (reverse) { original.reverse(); proposal.reverse(); }
      const hook = reverse ? original.length - 1 - contest.hook : contest.hook;
      const result = refineStableSmartScriptBatch(original, options, undefined, undefined, [], proposal) ?? original;
      near((result[hook].bounds().centerX() - original[hook].bounds().centerX()) / scale, fixture.expectedDx,
        `hook shift ${fixture.shift}, scale ${scale}, reversed=${reverse}`);
    }
  }
});

test('half a selected enclosure keeps its contacts against stationary ink while adjacent glyphs and lines can move', () => {
  const path = vertices => restore({ color: 0xff000000, baseWidth: 3, layer: 0,
    points: vertices.flatMap(([x, y], i) => i === 0 ? [[x, y, 0.55, 3, 0, true, 0, 0]] :
      Array.from({ length: 8 }, (_, j) => {
        const t = (j + 1) / 8;
        const [x0, y0] = vertices[i - 1];
        return [x0 + (x - x0) * t, y0 + (y - y0) * t, 0.55, 3, i * 80 + j * 6, true, 0, 0];
      })) });
  const original = [path([[20, 31], [20, 65]]), path([[50, 34], [79, 34]]), path([[79, 34], [79, 73]]),
    path([[50, 34], [50, 73]]), path([[50, 73], [79, 73]]), path([[64, 108], [64, 139]])];
  const controller = board();
  controller.Document.addRange(original);
  controller.Tool = InkTool.Select;
  const select = () => {
    for (const [x, y] of [[20, 48], [64, 34], [79, 52], [64, 124]]) {
      const pointer = new PointerSample(1, x, y, 0.5, 0, 0, PointerKind.Mouse, 10, false, true);
      controller.onPointerDown(pointer);
      controller.onPointerUp(pointer);
    }
  };
  select();
  assert.deepEqual(controller.Selection, [original[0], original[1], original[2], original[5]]);
  const before = controller.Document.Strokes.slice();
  const withoutFixed = refineStableSmartScriptBatch(controller.Selection, smartScriptOptions(SmartScriptMode.Off), 1.2);
  assert.notDeepEqual(withoutFixed?.[2].Points, original[2].Points);
  assert.equal(controller.AdjustSelectionSpacing(1.2), true);
  const wider = controller.Document.Strokes.slice();
  assert.equal(wider[1], original[1]);
  assert.equal(wider[2], original[2]);
  assert.equal(wider[3], original[3]);
  assert.equal(wider[4], original[4]);
  assert.ok(wider[0].bounds().centerX() < original[0].bounds().centerX());
  assert.equal(controller.AdjustSelectionSpacing(undefined, 1.18), true);
  const withLine = controller.Document.Strokes.slice();
  assert.equal(withLine[1], original[1]);
  assert.equal(withLine[2], original[2]);
  assert.ok(withLine[5].bounds().centerY() > original[5].bounds().centerY());
  assert.equal(controller.AdjustSelectionSpacing(1, 1), true);
  assert.deepEqual(controller.Document.Strokes, before);
  controller.Undo();
  assert.deepEqual(controller.Document.Strokes, withLine);
  assert.equal(controller.Selection.length, 4);
  controller.ClearSelection();
  select();
  assert.equal(controller.Selection.length, 4);
  assert.equal(controller.SelectionCharacterSpacing, 1);
  assert.equal(controller.SelectionLineSpacing, 1);
});

test('Harmony spacing increases between glyphs while preserving separated and narrow multistroke letters', () => {
  const difference = (strokes, [left, right]) => strokes[right].bounds().centerX() - strokes[left].bounds().centerX();
  const capAndStem = [[7, 8], [8, 9]];
  const spacings = Array.from({ length: 25 }, (_, i) => (60 + 5 * i) / 100);
  for (const scale of detached.scales) {
    const original = handwriting.map(row => restore({ color: 0xff000000, baseWidth: detached.baseWidth * scale, layer: 0,
      points: Array.from({ length: row.length / 2 }, (_, i) =>
        [row[i * 2] * scale, row[i * 2 + 1] * scale, .5, detached.baseWidth * scale, i * 6, true, 0, 0]) }));
    for (const mode of detached.modes) {
      for (const operation of ['layout', 'refinement', 'selection spacing']) {
        const outcomes = spacings.map(spacing => {
          const options = smartScriptOptions(mode, spacing);
          const target = (operation === 'layout' ? refineSmartScriptStrokes(original, options) :
            refineStableSmartScriptBatch(original, options, operation === 'selection spacing' ? spacing : undefined)) ?? original;
          const protectedPairs = operation === 'layout' ? capAndStem : [...capAndStem, ...detached.withinGlyph];
          for (const pair of protectedPairs) {
            const drift = Math.abs(difference(target, pair) - difference(original, pair)) / scale;
            assert.ok(drift <= detached.maxInternalDrift,
              `scale=${scale}, mode=${mode}, ${operation}, ${spacing}, strokes ${pair}: ${drift}`);
          }
          return target;
        });
        for (const pair of detached.betweenGlyphs) {
          for (let i = 1; i < outcomes.length; i++) {
            const step = (difference(outcomes[i], pair) - difference(outcomes[i - 1], pair)) / scale;
            assert.ok(step >= -1e-7,
              `scale=${scale}, mode=${mode}, ${operation}, ${spacings[i]}, strokes ${pair}: reversed by ${step}`);
          }
          const response = (difference(outcomes.at(-1), pair) - difference(outcomes[0], pair)) / scale;
          assert.ok(response >= detached.minSpacingResponse,
            `scale=${scale}, mode=${mode}, ${operation}, strokes ${pair}: spacing response ${response}`);
        }
      }
    }
  }
});

test('Harmony keeps separated inner marks inside their enclosure and moves separate enclosures independently', () => {
  const path = (vertices, color = 0xff000000) => restore({ color, baseWidth: 2, layer: 0,
    points: vertices.flatMap(([x, y], i) => i === 0 ? [[x, y, .7, 2, 0, true, 0, 0]] :
      Array.from({ length: 8 }, (_, j) => {
        const [x0, y0] = vertices[i - 1];
        const t = (j + 1) / 8;
        return [x0 + (x - x0) * t, y0 + (y - y0) * t, .7, 2, i * 80 + j * 6, true, 0, 0];
      })) });
  const original = [path([[2, 2], [36, 2], [36, 44], [2, 44], [2, 2]]), path([[12, 19], [22, 23], [16, 27]]),
    path([[61, 2], [91, 2], [91, 42], [61, 42], [61, 2]]), path([[70, 18], [82, 23], [78, 26]])];
  const close = refineStableSmartScriptBatch(original, smartScriptOptions(SmartScriptMode.Strong, .6)) ?? original;
  const far = refineStableSmartScriptBatch(original, smartScriptOptions(SmartScriptMode.Strong, 1.8)) ?? original;
  const center = (list, index) => list[index].bounds().centerX();
  for (const variant of [close, far]) {
    for (const [outer, inner] of [[0, 1], [2, 3]]) {
      const box = variant[outer].bounds(), mark = variant[inner].bounds();
      assert.ok(box.Left < mark.Left && box.Right > mark.Right && box.Top < mark.Top && box.Bottom > mark.Bottom);
      assert.ok(Math.abs(center(variant, inner) - center(variant, outer) - center(original, inner) + center(original, outer)) <= 2);
    }
  }
  assert.ok(center(far, 2) - center(far, 0) > center(close, 2) - center(close, 0) + 2);
  const controller = board();
  const document = new InkDocument();
  document.addRange(original);
  controller.BindDocument(document);
  controller.SmartScriptMode = SmartScriptMode.Strong;
  controller.SmartScriptCharacterSpacing = 1.8;
  assert.equal(controller.RefineHandwriting(false), true);
  const final = document.Strokes.slice();
  assert.equal(controller.History.UndoCount, 1);
  controller.Undo();
  assert.deepEqual(document.Strokes, original);
  controller.Redo();
  assert.deepEqual(document.Strokes, final);
});

function continuousStrokes(controller, scale, offsetY = 0) {
  continuous.segments.forEach(([x1, y1, x2, y2], index) => {
    const points = Array.from({ length: continuous.pointsPerSegment }, (_, i) => {
      const t = i / (continuous.pointsPerSegment - 1);
      return [(x1 + (x2 - x1) * t) * scale, (y1 + (y2 - y1) * t) * scale, 0.65, 3, i * 8, true, 8, -6];
    });
    write(controller, points, index * 200, 0, offsetY);
  });
}

function contactGap(a, b) {
  const nearest = (points, other) => Math.min(...points.map(point => other.distanceTo(point.X, point.Y)));
  return Math.min(nearest(a.Points, b), nearest(b.Points, a));
}

function checkContacts(original, adjusted, scale, mode) {
  assert.equal(adjusted.length, original.length);
  for (const [a, b] of continuous.contacts) {
    const before = contactGap(original[a], original[b]);
    const after = contactGap(adjusted[a], adjusted[b]);
    assert.ok(after - before <= 1.01, `scale ${scale}, mode ${mode}, strokes ${a}/${b}: ${before} -> ${after}`);
  }
}

test('Harmony online SmartScript preserves all observed contacts of 十 工 口 at three input scales', () => {
  for (const scale of continuous.scales) {
    const unchanged = board();
    continuousStrokes(unchanged, scale);
    const originals = unchanged.Document.Strokes;
    for (const mode of continuous.modes) {
      const controller = board();
      controller.SmartScriptMode = mode;
      continuousStrokes(controller, scale);
      checkContacts(originals, controller.Document.Strokes, scale, mode);
      for (let i = 0; i < originals.length; i++) {
        assert.equal(controller.Document.Strokes[i].Count, continuous.pointsPerSegment);
        controller.Document.Strokes[i].Points.forEach((point, index) => {
          const raw = originals[i].Points[index];
          assert.ok(Math.hypot(point.X - raw.X, point.Y - raw.Y) <= 3.001);
          assert.equal(point.Pressure, raw.Pressure);
          assert.equal(point.TimeMs, raw.TimeMs);
        });
      }
    }
  }
});

test('Harmony manual layer, selection and spacing commands preserve joins in 十 工 口', () => {
  for (const scale of continuous.scales) {
    for (const command of ['layer', 'selection', 'spacing']) {
      const controller = board();
      continuousStrokes(controller, scale);
      const originals = controller.Document.Strokes.slice();
      if (command !== 'layer') {
        controller.Tool = InkTool.Select;
        controller.SelectAll();
      }
      if (command === 'spacing') controller.AdjustSelectionSpacing(1.35, 1.2);
      else controller.RefineHandwriting(command === 'selection');
      checkContacts(originals, controller.Document.Strokes, scale, command);
      if (controller.History.UndoCount > continuous.segments.length) {
        controller.Undo();
        assert.deepEqual(controller.Document.Strokes, originals);
      }
    }
  }
});

test('Harmony spacing-only commands retain every relative position, width, pressure and tilt', () => {
  const controller = board();
  continuousStrokes(controller, 0.25);
  const originals = controller.Document.Strokes.slice();
  controller.Tool = InkTool.Select;
  controller.SelectAll();
  assert.equal(controller.AdjustSelectionSpacing(1.35, 1.2), true);
  controller.Document.Strokes.forEach((stroke, index) => {
    const original = originals[index];
    const dx = stroke.Points[0].X - original.Points[0].X;
    const dy = stroke.Points[0].Y - original.Points[0].Y;
    stroke.Points.forEach((point, at) => {
      const source = original.Points[at];
      near(point.X - source.X, dx, 'same X offset', 1e-8);
      near(point.Y - source.Y, dy, 'same Y offset', 1e-8);
      assert.deepEqual(point.toArray().slice(2), source.toArray().slice(2));
    });
  });
});

test('Harmony default layer refinement limits whole-glyph motion while explicit spacing can move farther', () => {
  const controller = board();
  continuousStrokes(controller, 0.5);
  const originals = controller.Document.Strokes.slice();
  controller.RefineHandwriting(false);
  const balanced = controller.Document.Strokes;
  for (const members of [[0, 1], [2, 3, 4], [5, 6, 7, 8]]) {
    const bounds = members.map(index => originals[index].bounds()).reduce((a, b) => a.union(b));
    const maxMove = Math.min(12, Math.max(2, 0.1 * Math.max(bounds.width(), bounds.height())));
    for (const index of members) {
      balanced[index].Points.forEach((point, j) => {
        const raw = originals[index].Points[j];
        assert.ok(Math.hypot(point.X - raw.X, point.Y - raw.Y) <= maxMove + 0.76);
      });
    }
  }
  const explicit = board();
  continuousStrokes(explicit, 0.5);
  explicit.Tool = InkTool.Select;
  explicit.SelectAll();
  assert.equal(explicit.AdjustSelectionSpacing(1.8), true);
  const furthest = Math.max(...explicit.Document.Strokes.map((stroke, index) =>
    Math.abs(stroke.Points[0].X - originals[index].Points[0].X)));
  assert.ok(furthest > 12);
});

test('Harmony three character spacing actions keep the connected glyph order and leave space between glyphs', () => {
  const boxes = (strokes) => [[0, 1], [2, 3, 4], [5, 6, 7, 8]].map((group) =>
    group.map(index => strokes[index].bounds()).reduce((a, b) => a.union(b)));
  const spans = [];
  for (const ratio of [0.85, 1, 1.20]) {
    const controller = board();
    continuousStrokes(controller, 0.5);
    const original = controller.Document.Strokes.slice();
    const originalBoxes = boxes(original);
    controller.Tool = InkTool.Select;
    controller.SelectAll();
    assert.equal(controller.AdjustSelectionSpacing(ratio), ratio !== 1);
    checkContacts(original, controller.Document.Strokes, 0.5, ratio);
    const [a, b, c] = boxes(controller.Document.Strokes);
    assert.ok(a.Right < b.Left && b.Right < c.Left);
    if (ratio === 1) {
      assert.ok(b.Left - a.Right >= 0.5 * (originalBoxes[1].Left - originalBoxes[0].Right));
      assert.ok(c.Left - b.Right >= 0.5 * (originalBoxes[2].Left - originalBoxes[1].Right));
    }
    spans.push(c.Right - a.Left);
  }
  assert.ok(spans[0] < spans[1] && spans[1] < spans[2]);
});

test('Harmony preserves all selected glyphs through spacing undo and redo', () => {
  const controller = board();
  continuousStrokes(controller, 0.5);
  controller.Tool = InkTool.Select;
  controller.SelectAll();
  const original = controller.Selection.slice();
  assert.equal(original.length, 9);
  assert.equal(controller.AdjustSelectionSpacing(1.20), true);
  const spaced = controller.Selection.slice();
  assert.ok(spaced.some((stroke, i) => stroke !== original[i]));
  assert.ok(spaced.some((stroke, i) => stroke === original[i]));
  controller.Undo();
  assert.deepEqual(controller.Selection, original);
  assert.deepEqual(controller.Document.Strokes, original);
  controller.Redo();
  assert.deepEqual(controller.Selection, spaced);
  assert.deepEqual(controller.Document.Strokes, spaced);
});

test('Harmony line spacing moves complete glyph rows while preserving their order and shape', () => {
  const heights = [];
  for (const ratio of [0.88, 1, 1.18]) {
    const controller = board();
    continuousStrokes(controller, 0.25);
    continuousStrokes(controller, 0.25, 165);
    const original = controller.Document.Strokes.slice();
    controller.Tool = InkTool.Select;
    controller.SelectAll();
    assert.equal(controller.AdjustSelectionSpacing(undefined, ratio), ratio !== 1);
    const result = controller.Document.Strokes;
    checkContacts(original.slice(0, 9), result.slice(0, 9), 0.25, ratio);
    checkContacts(original.slice(9), result.slice(9), 0.25, ratio);
    assert.ok(Math.max(...result.slice(0, 9).map(stroke => stroke.bounds().Bottom)) <
      Math.min(...result.slice(9).map(stroke => stroke.bounds().Top)));
    assert.equal(result[0], original[0]);
    heights.push(result[9].Points[0].Y - result[0].Points[0].Y);
  }
  assert.ok(heights[0] < heights[2]);
});

function selectedLines() {
  const controller = board();
  continuousStrokes(controller, 0.5);
  continuousStrokes(controller, 0.5, 220);
  controller.Tool = InkTool.Select;
  controller.SelectAll();
  return controller;
}

function allPositions(controller) {
  return controller.Selection.map(stroke => stroke.Points.map(point => [point.X, point.Y]));
}

test('Harmony selection percentages use one baseline and a repeated preset does not create history', () => {
  const controller = selectedLines();
  const original = allPositions(controller);
  assert.equal(controller.AdjustSelectionSpacing(1.20), true);
  const wider = allPositions(controller);
  const undoCount = controller.History.UndoCount;
  assert.equal(controller.SelectionCharacterSpacing, 1.2);
  assert.equal(controller.AdjustSelectionSpacing(1.20), false);
  assert.equal(controller.History.UndoCount, undoCount);
  assert.deepEqual(allPositions(controller), wider);
  assert.equal(controller.AdjustSelectionSpacing(0.85), true);
  const independent = selectedLines();
  assert.equal(independent.AdjustSelectionSpacing(0.85), true);
  assert.deepEqual(allPositions(controller), allPositions(independent));
  assert.equal(controller.AdjustSelectionSpacing(1), true);
  assert.deepEqual(allPositions(controller), original);
  assert.equal(controller.SelectionCharacterSpacing, 1);
  controller.Undo();
  assert.equal(controller.SelectionCharacterSpacing, 1);
  assert.deepEqual(allPositions(controller), allPositions(independent));
});

test('Harmony character and line presets restore either axis independently and reset after reselection', () => {
  const controller = selectedLines();
  const original = allPositions(controller);
  assert.equal(controller.AdjustSelectionSpacing(1.20), true);
  const xExpanded = allPositions(controller);
  assert.equal(controller.AdjustSelectionSpacing(undefined, 1.18), true);
  assert.equal(controller.SelectionCharacterSpacing, 1.2);
  assert.equal(controller.SelectionLineSpacing, 1.18);
  assert.equal(controller.AdjustSelectionSpacing(undefined, 1), true);
  assert.deepEqual(allPositions(controller), xExpanded);
  assert.equal(controller.AdjustSelectionSpacing(undefined, 0.88), true);
  assert.equal(controller.AdjustSelectionSpacing(1), true);
  const onlyLines = allPositions(controller);
  onlyLines.forEach((stroke, index) => stroke.forEach(([x], i) => assert.equal(x, original[index][i][0])));
  controller.ClearSelection();
  controller.SelectAll();
  assert.equal(controller.SelectionLineSpacing, 1);
  assert.equal(controller.AdjustSelectionSpacing(undefined, 1), false);
  assert.deepEqual(allPositions(controller), onlyLines);
});

function largeDocument(dense) {
  const controller = board();
  const strokes = Array.from({ length: 3000 }, (_, i) => {
    const x = dense ? 64 : Math.floor(i / 2) % 30 * 30;
    const y = dense ? 64 : Math.floor(i / 60) * 42;
    const points = Array.from({ length: 17 }, (_, index) => {
      const ratio = index / 16;
      const jitter = index % 2 === 0 ? -0.9 : 0.9;
      return i % 2 === 0 ? new InkPoint(x + ratio * 16, y + jitter, 0.65, 3, index * 8) :
        new InkPoint(x + 8 + jitter, y - 10 + ratio * 20, 0.65, 3, index * 8);
    });
    const stroke = new InkStroke(new StrokeAttributes());
    stroke.restorePoints(points);
    stroke.complete();
    return stroke;
  });
  controller.Document.addRange(strokes);
  return { controller, strokes };
}

test('Harmony manual SmartScript processes a regular 3000-stroke page as one undoable action', () => {
  const { controller, strokes } = largeDocument(false);
  const start = performance.now();
  assert.equal(controller.RefineHandwriting(false), true);
  assert.ok(performance.now() - start < 1800);
  assert.equal(controller.Document.Count, 3000);
  assert.equal(controller.History.UndoCount, 1);
  controller.Undo();
  assert.deepEqual(controller.Document.Strokes, strokes);
});

test('Harmony manual SmartScript safely declines 3000 overlapping strokes without an undo item', () => {
  const { controller, strokes } = largeDocument(true);
  const start = performance.now();
  assert.equal(controller.RefineHandwriting(false), false);
  assert.ok(performance.now() - start < 800);
  assert.equal(controller.History.UndoCount, 0);
  assert.deepEqual(controller.Document.Strokes, strokes);
});
