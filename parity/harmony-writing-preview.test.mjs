import test from 'node:test';
import assert from 'node:assert/strict';
import { PressureCurve, StrokePathMode } from '@inkcanvas/core';
import { penDynamicsPreviewStroke } from '../harmony/controls/src/main/ets/PenPreview.ts';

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
