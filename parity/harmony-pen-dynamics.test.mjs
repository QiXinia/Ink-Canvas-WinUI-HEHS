import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { InkStroke } from '../harmony/core/src/main/ets/ink/InkStroke.ts';
import { StrokeAttributes } from '../harmony/core/src/main/ets/ink/StrokeAttributes.ts';
import { PressureCalibration, evaluatePressureCurve } from '../harmony/core/src/main/ets/ink/PressureCurve.ts';
import { createScaleMatrix } from '../harmony/core/src/main/ets/math/Matrix3x2.ts';
import { parseSettings, stringifySettings } from '../harmony/core/src/main/ets/persistence/SettingsCodec.ts';
import { parseIcink, stringifyIcink } from '../harmony/core/src/main/ets/persistence/IcinkCodec.ts';
import { InkController } from '../harmony/ink/src/main/ets/InkController.ts';
import { PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';

const { pressure, strokes } = JSON.parse(readFileSync(new URL('../shared/mobile/ink-reference.json', import.meta.url), 'utf8'));

function near(actual, expected, tolerance, label) {
  assert.ok(Math.abs(actual - expected) <= tolerance, `${label}: actual ${actual}, expected ${expected}`);
}

function calibration(options) {
  return options ? new PressureCalibration(options.min, options.max, options.sensitivity) : new PressureCalibration();
}

for (const fixture of pressure.cases) {
  test(`Harmony pressure curve matches Windows for ${fixture.mode}`, () => {
    pressure.inputs.forEach((input, i) => near(evaluatePressureCurve(fixture.wireValue, input ?? NaN),
      fixture.expected[i], 0.00001, `pressure ${input}`));
  });
}

for (const fixture of pressure.calibrationCases) {
  test(`Harmony pressure calibration matches Windows for ${fixture.id}`, () => {
    const profile = calibration(fixture.calibration);
    near(profile.Min, fixture.normalized.min, 0.00001, 'minimum');
    near(profile.Max, fixture.normalized.max, 0.00001, 'maximum');
    near(profile.Sensitivity, fixture.normalized.sensitivity, 0.00001, 'sensitivity');
    pressure.inputs.forEach((input, i) => near(evaluatePressureCurve(fixture.wireValue, input ?? NaN, profile),
      fixture.expected[i], 0.00001, `pressure ${input}`));
  });
}

function compare(actual, expected) {
  assert.equal(actual.length, expected.length);
  actual.forEach((point, index) => {
    const [x, y, pressure, width, time, hardware, tiltX, tiltY] = expected[index];
    near(point.X, x, 0.002, `point ${index} X`);
    near(point.Y, y, 0.002, `point ${index} Y`);
    near(point.Width, width, 0.002, `point ${index} width`);
    near(point.TimeMs, time, 0.002, `point ${index} time`);
    near(point.TiltX, tiltX, 0.002, `point ${index} tilt X`);
    near(point.TiltY, tiltY, 0.002, `point ${index} tilt Y`);
    near(point.Pressure, pressure, 0.00001, `point ${index} pressure`);
    assert.equal(point.HasPressure, hardware);
  });
}

for (const fixture of strokes) {
  test(`Harmony freehand samples match Windows for ${fixture.id}`, () => {
    const attributes = new StrokeAttributes();
    attributes.BaseWidth = fixture.style.baseWidth;
    attributes.IsHighlighter = fixture.style.isHighlighter;
    attributes.TaperKind = fixture.style.taperKind;
    attributes.PathMode = fixture.style.pathMode;
    attributes.PressureCurve = fixture.style.pressureCurve;
    attributes.PressureCalibration = calibration(fixture.style.calibration);
    const stroke = new InkStroke(attributes);
    fixture.samples.forEach(([x, y, pressure, time, hardware, tiltX, tiltY], index) => {
      stroke.addPoint(x, y, pressure, time, tiltX, tiltY, hardware);
      assert.equal(stroke.Count, fixture.expected.counts[index], `sample ${index} point count`);
      assert.equal(stroke.StablePointCount, fixture.expected.stable[index], `sample ${index} stable prefix`);
    });
    compare(stroke.Points, fixture.expected.beforeComplete);
    stroke.complete();
    compare(stroke.Points, fixture.expected.points);
    assert.equal(stroke.StablePointCount, fixture.expected.stableAfterComplete);
    assert.equal(stroke.UsesHardwarePressure, fixture.expected.usesHardwarePressure);
    stroke.complete();
    compare(stroke.Points, fixture.expected.points);
  });
}

test('Harmony freehand controllers flush modeled and curved paths at lift in zoomed board coordinates', () => {
  for (const mode of [1, 2]) {
    const controller = new InkController();
    controller.RecognizeShapes = false;
    controller.ViewTransform = createScaleMatrix(2, 2);
    controller.CurrentAttributes.PathMode = mode;
    controller.CurrentAttributes.PressureCurve = 1;
    const packet = (x, y, time) => new PointerSample(1, x * 2, y * 2, 0.6, 0, 0, PointerKind.Pen, time,
      false, false, 16, -9, true);
    controller.onPointerDown(packet(100, 130, 1000));
    controller.onPointerMove(packet(110, 142, 1012));
    controller.onPointerMove(packet(122, 146, 1025));
    const liveLength = controller.ActiveStroke.Count;
    controller.onPointerUp(packet(122, 146, 1025));
    const completed = controller.Document.Strokes[0];
    assert.ok(completed.Count > liveLength);
    assert.equal(completed.IsCompleted, true);
    assert.equal(completed.UsesHardwarePressure, true);
    assert.equal(controller.History.UndoCount, 1);
    near(completed.Points.at(-1).X, 122, 0.051, 'lift X');
    near(completed.Points.at(-1).Y, 146, 0.051, 'lift Y');
    assert.ok(completed.Points.every(point => point.Width === controller.CurrentAttributes.BaseWidth));
    const imported = parseIcink(stringifyIcink([completed]))[0];
    compare(imported.Points, completed.Points.map(point => [point.X, point.Y, point.Pressure, point.Width,
      point.TimeMs, point.HasPressure, point.TiltX, point.TiltY]));
    controller.Undo();
    assert.equal(controller.Document.Count, 0);
    controller.Redo();
    assert.equal(controller.Document.Strokes[0], completed);
  }
});

test('Harmony a stylus dot keeps its sampled width, pressure, and tilt through tap settling and save', () => {
  const controller = new InkController();
  controller.CurrentAttributes.PressureCurve = 4;
  controller.CurrentAttributes.PressureCalibration = new PressureCalibration(0.1, 0.8, 1.4);
  const point = new PointerSample(1, 100, 150, 0.25, 0, 0, PointerKind.Pen, 500, false, false, 18, -11, true);
  controller.onPointerDown(point);
  const width = controller.ActiveStroke.Points[0].Width;
  controller.onPointerUp(point);
  const saved = parseIcink(stringifyIcink(controller.Document.Strokes))[0];
  assert.equal(saved.Count, 1);
  assert.equal(saved.Points[0].Width, width);
  assert.equal(saved.Points[0].Pressure, 0.25);
  assert.equal(saved.Points[0].HasPressure, true);
  assert.equal(saved.Points[0].TiltX, 18);
  assert.equal(saved.Points[0].TiltY, -11);
});

test('Harmony pressure settings persist independently and default to Linear and Simple for old settings', () => {
  const changes = { strokePathMode: 2, pressureCurve: 5, pressureMinimum: 0.15, pressureMaximum: 0.8, pressureSensitivity: 1.35 };
  const settings = parseSettings(JSON.stringify({ canvas: changes }));
  const restored = parseSettings(stringifySettings(settings));
  for (const [key, value] of Object.entries(changes)) assert.equal(restored.canvas[key], value);
  assert.equal(parseSettings('{}').canvas.strokePathMode, 0);
  assert.equal(parseSettings('{}').canvas.pressureCurve, 0);
});
