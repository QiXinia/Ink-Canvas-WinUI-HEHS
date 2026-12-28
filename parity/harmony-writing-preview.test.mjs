import test from 'node:test';
import assert from 'node:assert/strict';
import { InkDocument, PressureCurve, SmartScriptMode, StrokePathMode, parseSettings, stringifySettings } from '@inkcanvas/core';
import { handwritingSample } from '../harmony/controls/src/main/ets/HandwritingSample.ts';
import { penDynamicsPreviewStroke } from '../harmony/controls/src/main/ets/PenPreview.ts';
import { SmartScriptPreviewModel } from '../harmony/controls/src/main/ets/SmartScriptPreview.ts';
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
