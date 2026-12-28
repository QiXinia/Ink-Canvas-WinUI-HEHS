import test from 'node:test';
import assert from 'node:assert/strict';
import { InkDocument, PressureCurve, SmartScriptMode, StrokePathMode, parseSettings, stringifySettings } from '@inkcanvas/core';
import { handwritingSample } from '../harmony/controls/src/main/ets/HandwritingSample.ts';
import { penDynamicsPreviewStroke } from '../harmony/controls/src/main/ets/PenPreview.ts';
import { SmartScriptPreviewModel, handwritingPreviewPlacement } from '../harmony/controls/src/main/ets/SmartScriptPreview.ts';
import { shortWritingSettingsLayout } from '../harmony/controls/src/main/ets/WritingSettingsLayout.ts';
import { InkController } from '../harmony/ink/src/main/ets/InkController.ts';

const defaults = {
  style: 0, width: 5, nib: 0, path: StrokePathMode.Simple, curve: PressureCurve.Linear,
  minimum: 0, maximum: 1, sensitivity: 1, hardware: true, tilt: true
};

const preview = overrides => penDynamicsPreviewStroke({ ...defaults, ...overrides }, 0xFF86BCFF, 314, 74);
const positions = stroke => stroke.Points.map(point => [point.X, point.Y]);
const widths = stroke => stroke.Points.map(point => point.Width);

test('Harmony pen settings preview runs all three writing paths on the same representative input', () => {
  const simple = preview({});
  const curved = preview({ path: StrokePathMode.Curved });
  const modeled = preview({ path: StrokePathMode.Modeled });
  assert.equal(simple.Count, 25);
  assert.ok(curved.Count > simple.Count);
  assert.notDeepEqual(positions(modeled), positions(simple));
  for (const stroke of [simple, curved, modeled]) {
    assert.equal(stroke.IsCompleted, true);
    assert.equal(stroke.UsesHardwarePressure, true);
    assert.ok(stroke.Points.every(point => Number.isFinite(point.Width) && point.Width > 0));
    assert.deepEqual([stroke.Points[0].X, stroke.Points.at(-1).X], [simple.Points[0].X, simple.Points.at(-1).X]);
  }
});

test('Harmony pen settings preview reflects pressure curve, calibration and hardware switches', () => {
  const baseline = preview({});
  const soft = preview({ curve: PressureCurve.Sqrt });
  const firm = preview({ curve: PressureCurve.Pow3 });
  const calibrated = preview({ minimum: 0.25, maximum: 0.75, sensitivity: 1.3 });
  assert.ok(soft.Points[2].Width > baseline.Points[2].Width);
  assert.ok(firm.Points[2].Width < baseline.Points[2].Width);
  assert.notDeepEqual(widths(calibrated), widths(baseline));
  assert.equal(preview({ hardware: false }).UsesHardwarePressure, false);
  assert.ok(baseline.Points.some(point => Math.abs(point.TiltX) > 1));
  assert.ok(preview({ tilt: false }).Points.every(point => point.TiltX === 0 && point.TiltY === 0));
});

const scriptDefaults = { mode: SmartScriptMode.Strong, characterSpacing: 1, lineSpacing: 1,
  straighten: true, align: true, optimizeCjk: true };
const scriptColor = 0xFF16263B;
const smartScriptPreview = (rows, options) => new SmartScriptPreviewModel(rows, scriptColor).evaluate(options);

test('Harmony Smart Script preview uses real two-line ink and responds to the strength and three independent switches', () => {
  const rows = handwritingSample();
  const source = structuredClone(rows);
  const enabled = smartScriptPreview(rows, scriptDefaults);
  const original = enabled.original.map(positions);
  assert.deepEqual(original.map(stroke => stroke.flat()), source);
  const result = enabled.refined.map(positions);
  assert.notDeepEqual(result, original);
  const off = smartScriptPreview(rows, { ...scriptDefaults, mode: SmartScriptMode.Off, characterSpacing: 1.8 });
  assert.deepEqual(off.refined.map(positions), original);
  for (const change of [{ mode: SmartScriptMode.Subtle }, { align: false }, { optimizeCjk: false },
    { characterSpacing: 1.5 }, { lineSpacing: 1.6 }]) {
    const preview = smartScriptPreview(rows, { ...scriptDefaults, ...change });
    assert.notDeepEqual(preview.refined.map(positions), result);
    assert.deepEqual(preview.original.map(positions), original);
  }
  const freehand = smartScriptPreview(rows, { ...scriptDefaults, straighten: false });
  assert.ok(enabled.refined[11].Points.some((point, i) => Math.hypot(point.X - freehand.refined[11].Points[i].X,
    point.Y - freehand.refined[11].Points[i].Y) > 3));
  assert.deepEqual(rows, source);
});

test('Harmony uses the saved CJK option in live selection spacing and keeps disconnected radicals together', () => {
  assert.equal(parseSettings('{"canvas":{}}').canvas.smartScriptOptimizeCjk !== false, true);
  const explicit = parseSettings('{"canvas":{"smartScriptOptimizeCjk":false}}');
  assert.equal(parseSettings(stringifySettings(explicit)).canvas.smartScriptOptimizeCjk, false);
  const original = smartScriptPreview(handwritingSample(), scriptDefaults).original;
  function spacing(optimizeCjk) {
    const doc = new InkDocument();
    doc.addRange(original);
    const controller = new InkController();
    controller.BindDocument(doc);
    controller.Selection = original.slice();
    controller.SmartScriptOptimizeCjk = optimizeCjk;
    assert.equal(controller.AdjustSelectionSpacing(1.4, 1.25), true);
    const shifts = controller.Selection.map((stroke, i) => [stroke.Points[0].X - original[i].Points[0].X,
      stroke.Points[0].Y - original[i].Points[0].Y]);
    controller.Undo();
    assert.deepEqual(doc.Strokes.map(positions), original.map(positions));
    return shifts;
  }
  const on = spacing(true);
  const off = spacing(false);
  assert.ok(Math.abs(on[3][0] - on[4][0]) < 1e-6);
  assert.ok(Math.abs(off[3][0] - off[4][0]) > 10);
});

test('Harmony reuses Smart Script preview samples and geometry across resizes and no-op updates', () => {
  const model = new SmartScriptPreviewModel(handwritingSample(), scriptColor);
  const first = model.evaluate(scriptDefaults);
  assert.equal(model.evaluate({ ...scriptDefaults }), first);
  const revised = model.evaluate({ ...scriptDefaults, lineSpacing: 1.25 });
  assert.equal(revised.original, first.original);
  assert.notDeepEqual(revised.refined.map(positions), first.refined.map(positions));
  const off = model.evaluate({ ...scriptDefaults, mode: SmartScriptMode.Off });
  assert.equal(model.evaluate({ ...scriptDefaults, mode: SmartScriptMode.Off, characterSpacing: 1.8 }), off);
  assert.equal(off.original, off.refined);
});

test('Harmony keeps original handwriting stationary and both fixed-scale previews visible at extreme settings', () => {
  const model = new SmartScriptPreviewModel(handwritingSample(), scriptColor);
  const original = model.evaluate({ ...scriptDefaults, mode: SmartScriptMode.Off });
  for (const width of [92, 130, 260]) {
    const height = 142;
    const fixed = handwritingPreviewPlacement(original.originalBounds, width, height);
    assert.ok(fixed.scale > 0);
    for (const mode of [SmartScriptMode.Subtle, SmartScriptMode.Balanced, SmartScriptMode.Strong]) {
      for (const char of [0.6, 1, 1.8]) for (const line of [0.8, 1, 2]) {
        for (const straighten of [false, true]) for (const align of [false, true]) for (const optimizeCjk of [false, true]) {
          const frame = model.evaluate({ ...scriptDefaults, mode, characterSpacing: char, lineSpacing: line, straighten, align, optimizeCjk });
          const left = handwritingPreviewPlacement(frame.originalBounds, width, height);
          const right = handwritingPreviewPlacement(frame.refinedBounds, width, height);
          assert.deepEqual(left, fixed);
          assert.equal(right.scale, left.scale);
          for (const [bounds, placement] of [[frame.originalBounds, left], [frame.refinedBounds, right]]) {
            assert.ok(bounds.Left * placement.scale + placement.x >= 0);
            assert.ok(bounds.Top * placement.scale + placement.y >= 0);
            assert.ok(bounds.Right * placement.scale + placement.x <= width);
            assert.ok(bounds.Bottom * placement.scale + placement.y <= height);
          }
        }
      }
    }
  }
});

test('Harmony keeps both Smart Script panes in view beside scrolling settings on short landscape windows', () => {
  assert.deepEqual(shortWritingSettingsLayout(320, 660, false), { compact: false, previewWidth: 0, previewHeight: 142 });
  assert.deepEqual(shortWritingSettingsLayout(390, 280, false), { compact: true, previewWidth: 0, previewHeight: 142 });
  const model = new SmartScriptPreviewModel(handwritingSample(), scriptColor);
  for (const [width, height, sidebar] of [[500, 320, false], [500, 260, false], [850, 320, true]]) {
    const layout = shortWritingSettingsLayout(width, height, sidebar);
    assert.equal(layout.compact, true);
    assert.ok(layout.previewWidth >= 180);
    assert.ok(layout.previewHeight > 65 && layout.previewHeight + 184 <= height * (sidebar ? 0.88 : 1));
    const pane = (layout.previewWidth - 26) / 2;
    const off = model.evaluate({ ...scriptDefaults, mode: SmartScriptMode.Off });
    const original = handwritingPreviewPlacement(off.originalBounds, pane, layout.previewHeight);
    for (const [characterSpacing, lineSpacing] of [[.6, .8], [1, 1], [1.8, 2]]) {
      const current = model.evaluate({ ...scriptDefaults, characterSpacing, lineSpacing });
      const previous = handwritingPreviewPlacement(current.originalBounds, pane, layout.previewHeight);
      const next = handwritingPreviewPlacement(current.refinedBounds, pane, layout.previewHeight);
      assert.deepEqual(previous, original);
      assert.equal(next.scale, previous.scale);
      assert.ok(current.refinedBounds.Left * next.scale + next.x >= 0);
      assert.ok(current.refinedBounds.Top * next.scale + next.y >= 0);
      assert.ok(current.refinedBounds.Right * next.scale + next.x <= pane);
      assert.ok(current.refinedBounds.Bottom * next.scale + next.y <= layout.previewHeight);
    }
  }
});
