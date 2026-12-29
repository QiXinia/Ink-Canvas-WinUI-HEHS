import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { InkColor } from '../harmony/core/src/main/ets/ink/InkColor.ts';
import { InkDocument } from '../harmony/core/src/main/ets/ink/InkDocument.ts';
import { InkPoint } from '../harmony/core/src/main/ets/ink/InkPoint.ts';
import { InkStroke } from '../harmony/core/src/main/ets/ink/InkStroke.ts';
import { StrokeAttributes, TaperKind } from '../harmony/core/src/main/ets/ink/StrokeAttributes.ts';
import { SmartScriptMode, refineSmartScriptStrokes, smartScriptOptions } from '../harmony/core/src/main/ets/ink/SmartScriptEngine.ts';
import { SmartScriptStyle } from '../harmony/core/src/main/ets/ink/SmartScriptStyle.ts';
import { computeSmartScriptRequest } from '../harmony/core/src/main/ets/ink/SmartScriptBatchTransfer.ts';
import { parseSettings, stringifySettings } from '../harmony/core/src/main/ets/persistence/SettingsCodec.ts';
import { InkController, SmartScriptApplyResult } from '../harmony/ink/src/main/ets/InkController.ts';
import { InkTool } from '../harmony/ink/src/main/ets/ControllerTypes.ts';
import { SmartScriptPreviewModel, handwritingPreviewPlacement } from '../harmony/controls/src/main/ets/SmartScriptPreview.ts';
import { handwritingSample } from '../harmony/controls/src/main/ets/HandwritingSample.ts';

const fixture = JSON.parse(readFileSync(new URL('../shared/mobile/ink-styles.json', import.meta.url), 'utf8'));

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
  stroke.restorePoints(input.points.map(([x, y, pressure, width, time, hardware, tiltX, tiltY]) =>
    new InkPoint(x, y, pressure, width, time, tiltX, tiltY, hardware)));
  stroke.complete();
  return stroke;
}

function pointValues(point) {
  return [point.X, point.Y, point.Pressure, point.Width, point.TimeMs, point.HasPressure, point.TiltX, point.TiltY];
}

for (const entry of fixture.cases) {
  for (const preset of entry.styles) {
    test(`Harmony SmartScript ${preset.name} matches Windows on ${entry.id}`, () => {
      const source = entry.strokes.map(restore);
      const selected = entry.selectedIndices.map(index => source[index]);
      const options = smartScriptOptions(entry.mode, 1, 1, entry.straightenStrokes, entry.alignLines, entry.optimizeCjk, preset.style);
      const result = refineSmartScriptStrokes(selected, options) ?? selected;
      const output = source.slice();
      entry.selectedIndices.forEach((index, local) => { output[index] = result[local]; });
      const expected = new Map(preset.expected.map(item => [item.index, item]));
      for (let index = 0; index < output.length; index++) {
        const actual = output[index];
        const row = expected.get(index);
        if (!row) {
          assert.equal(actual, source[index]);
          continue;
        }
        assert.equal(actual.Id === source[index].Id, row.idPreserved);
        assert.equal(actual.LayerOrder, row.stroke.layerOrder);
        assert.equal(actual.InkLayerIndex, row.stroke.layer);
        assert.equal(actual.Attributes.Color.packedArgb() >>> 0, row.stroke.color);
        assert.equal(actual.Count, row.stroke.points.length);
        actual.Points.forEach((point, pointIndex) => {
          pointValues(point).forEach((value, field) => {
            const target = row.stroke.points[pointIndex][field];
            if (field === 5) assert.equal(value, target);
            else assert.ok(Math.abs(value - target) <= (field === 2 ? 0.00001 : 0.002),
              `${index}/${pointIndex} ${fixture.pointFields[field]} expected ${target}, received ${value}`);
          });
        });
      }
    });
  }
}

function board(strokes, selection) {
  const controller = new InkController();
  controller.Document = new InkDocument();
  controller.Document.addRange(strokes);
  controller.Tool = InkTool.Select;
  controller.Selection = selection;
  return controller;
}

test('Selection switches styles from the same geometry, preserves stationary neighbors and supports exact undo and redo', () => {
  const data = fixture.cases.find(item => item.id === 'three-glyphs-with-crossing-neighbors');
  const strokes = data.strokes.map(restore);
  const controller = board(strokes, data.selectedIndices.map(index => strokes[index]));
  controller.SmartScriptMode = SmartScriptMode.Strong;
  controller.SmartScriptStyle = SmartScriptStyle.SoftBrush;
  assert.equal(controller.RefineHandwritingResult(true, SmartScriptStyle.Rounded), SmartScriptApplyResult.Applied);
  const rounded = controller.Document.Strokes.slice();
  assert.equal(controller.RefineHandwritingResult(true, SmartScriptStyle.Rounded), SmartScriptApplyResult.Unchanged);
  assert.equal(controller.RefineHandwritingResult(true, SmartScriptStyle.Print), SmartScriptApplyResult.Applied);
  const print = controller.Document.Strokes.slice();
  const independent = board(strokes, data.selectedIndices.map(index => strokes[index]));
  independent.SmartScriptMode = SmartScriptMode.Strong;
  independent.RefineHandwriting(true, SmartScriptStyle.Print);
  assert.deepEqual(print.map(stroke => stroke.Points.map(pointValues)),
    independent.Document.Strokes.map(stroke => stroke.Points.map(pointValues)));
  assert.equal(controller.SmartScriptStyle, SmartScriptStyle.SoftBrush);
  for (const index of [1, 4]) {
    assert.equal(rounded[index], strokes[index]);
    assert.equal(print[index], strokes[index]);
  }
  controller.Undo();
  assert.deepEqual(controller.Document.Strokes, rounded);
  controller.Undo();
  assert.deepEqual(controller.Document.Strokes, strokes);
  controller.Redo();
  controller.Redo();
  assert.deepEqual(controller.Document.Strokes, print);
});

test('Selection worker transfers style and pressure widths, restores the natural baseline and rejects stale output', () => {
  const sample = fixture.cases[0].strokes[0];
  const strokes = Array.from({ length: 256 }, (_, i) => restore({ ...sample,
    points: sample.points.map(([x, y, ...pen]) => [x + (i % 16) * 96, y + Math.floor(i / 16) * 84, ...pen]) }));
  const controller = board(strokes, strokes.slice());
  controller.SmartScriptMode = SmartScriptMode.Subtle;
  controller.SmartScriptStraightenStrokes = false;
  controller.SmartScriptAlignLines = false;
  const job = controller.PrepareSmartScriptJob(true, undefined, undefined, SmartScriptStyle.Rounded);
  assert.ok(job.request instanceof ArrayBuffer);
  const computed = computeSmartScriptRequest(job.request);
  assert.equal(controller.FinishSmartScriptJob(job, computed), SmartScriptApplyResult.Applied);
  assert.notDeepEqual(controller.Document.Strokes[0].Points.map(p => p.Width), strokes[0].Points.map(p => p.Width));
  const natural = controller.PrepareSmartScriptJob(true, undefined, undefined, SmartScriptStyle.Natural);
  assert.equal(controller.FinishSmartScriptJob(natural, computeSmartScriptRequest(natural.request)), SmartScriptApplyResult.Applied);
  assert.deepEqual(controller.Document.Strokes, strokes);
  const stale = controller.PrepareSmartScriptJob(true, undefined, undefined, SmartScriptStyle.Print);
  controller.SmartScriptStyle = SmartScriptStyle.Running;
  assert.equal(controller.FinishSmartScriptJob(stale, computeSmartScriptRequest(stale.request)), SmartScriptApplyResult.Discarded);
});

test('Persisted styles drive the production preview with fixed scale and a stationary original', () => {
  const preview = new SmartScriptPreviewModel(handwritingSample(), 0xff102030);
  const options = { mode: SmartScriptMode.Strong, characterSpacing: 1, lineSpacing: 1, straighten: true, align: true, optimizeCjk: true };
  assert.equal(parseSettings('{"canvas":{"smartScript":3}}').canvas.smartScriptStyle, SmartScriptStyle.Natural);
  assert.equal(parseSettings('{"canvas":{"smartScriptStyle":17}}').canvas.smartScriptStyle, SmartScriptStyle.Natural);
  const shapes = new Set();
  for (let style = SmartScriptStyle.Natural; style <= SmartScriptStyle.Rounded; style++) {
    const settings = parseSettings(JSON.stringify({ canvas: { smartScriptStyle: style } }));
    assert.equal(parseSettings(stringifySettings(settings)).canvas.smartScriptStyle, style);
    const normal = preview.evaluate({ ...options, style });
    shapes.add(JSON.stringify(normal.refined.map(stroke => stroke.Points.map(pointValues))));
    for (const pane of [[147, 142], [124, 130], [106, 90]]) {
      const fixed = handwritingPreviewPlacement(normal.originalBounds, ...pane);
      for (const characterSpacing of [0.6, 1, 1.8]) {
        for (const lineSpacing of [0.8, 1, 2]) {
          const frame = preview.evaluate({ ...options, style, characterSpacing, lineSpacing });
          const shown = handwritingPreviewPlacement(frame.refinedBounds, ...pane);
          assert.deepEqual(handwritingPreviewPlacement(frame.originalBounds, ...pane), fixed);
          assert.equal(shown.scale, fixed.scale);
          assert.ok(shown.x + frame.refinedBounds.Left * shown.scale >= 0);
          assert.ok(shown.x + frame.refinedBounds.Right * shown.scale <= pane[0]);
          assert.ok(shown.y + frame.refinedBounds.Top * shown.scale >= 0);
          assert.ok(shown.y + frame.refinedBounds.Bottom * shown.scale <= pane[1]);
        }
      }
    }
  }
  assert.equal(shapes.size, 5);
  const off = preview.evaluate({ ...options, mode: SmartScriptMode.Off, style: SmartScriptStyle.Rounded });
  assert.equal(off.original, off.refined);
});
