import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { measurePalmContact, findPalmThreshold, matchingPalmThreshold, PalmCalibrationSession, PalmCalibrationSample }
  from '../harmony/core/src/main/ets/input/TouchCalibration.ts';
import { createDefaultSettings } from '../harmony/core/src/main/ets/settings/AppSettings.ts';
import { parseSettings, stringifySettings } from '../harmony/core/src/main/ets/persistence/SettingsCodec.ts';
import { InkController } from '../harmony/ink/src/main/ets/InkController.ts';
import { InkTool, PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';

const reference = JSON.parse(readFileSync(new URL('../shared/mobile/palm-calibration.json', import.meta.url), 'utf8'));

test('Harmony contact measurement and threshold match all Windows calibration vectors', () => {
  for (const { id, width, height, quad, size } of reference.measurements) {
    assert.equal(measurePalmContact(width, height, quad), size ?? 0, id);
  }
  for (const { id, fingers, palms, threshold } of reference.thresholds) {
    assert.equal(findPalmThreshold(fingers, palms), threshold, id);
  }
  assert.equal(measurePalmContact(35, Infinity, false), 0);
  assert.equal(measurePalmContact(NaN, 25, false), 0);
});

test('the calibration uses one isolated peak per complete contact with separate writing and palm phases', () => {
  const session = new PalmCalibrationSession();
  session.begin(1, true);
  session.sample(1, 23, 0, true);
  assert.equal(session.finish(1, true), PalmCalibrationSample.MissingAxes);
  session.begin(2, true);
  session.sample(2, 10, 10, true);
  session.begin(4, false);
  assert.equal(session.finish(2, false), PalmCalibrationSample.Invalid);
  session.begin(3, true);
  session.sample(3, 10, 10, true);
  session.cancel();
  assert.equal(session.finish(3, true), PalmCalibrationSample.Waiting);
  assert.equal(session.fingerCount, 0);
  for (const [i, width] of [7, 8, 10, 30, 34, 29].entries()) {
    session.begin(i, true);
    session.sample(i, width - 1, width - 1, true);
    session.sample(i, width, width, true);
    session.sample(i, 0, 0, true);
    assert.equal(session.finish(i, true), PalmCalibrationSample.Accepted);
  }
  assert.equal(session.fingerCount, 3);
  assert.equal(session.palmCount, 3);
  assert.equal(session.threshold, 19.5);
  session.reset();
  assert.equal(session.threshold, 0);
});

test('a Harmony threshold is independently persisted and requires the same display', () => {
  const older = parseSettings('{"gesture":{"PalmErases":true},"advanced":{"touchMultiplier":1.45}}');
  assert.equal(older.advanced.touchMultiplier, 1.45);
  assert.equal(older.gesture.mobilePalmCalibratedErase, false);
  assert.equal(older.gesture.mobilePalmCalibrationThreshold, undefined);
  const settings = createDefaultSettings();
  settings.gesture.mobilePalmCalibratedErase = true;
  settings.gesture.mobilePalmCalibrationDisplay = 'internal';
  settings.gesture.mobilePalmCalibrationThreshold = 19.5;
  const restored = parseSettings(stringifySettings(settings));
  assert.equal(restored.gesture.mobilePalmCalibratedErase, true);
  assert.equal(matchingPalmThreshold(restored.gesture.mobilePalmCalibrationDisplay, 'internal',
    restored.gesture.mobilePalmCalibrationThreshold), 19.5);
  assert.equal(matchingPalmThreshold(restored.gesture.mobilePalmCalibrationDisplay, 'external', 19.5), 0);
  assert.equal(matchingPalmThreshold('', '', 19.5), 0);
  assert.equal(matchingPalmThreshold('internal', 'internal', 300), 0);
});

function contact(time, x = 100, width = 44, height = 35, id = 2, kind = PointerKind.Touch) {
  return new PointerSample(id, x, 80, .65, width, height, kind, time);
}

function ink(threshold = 19.5) {
  const controller = new InkController();
  controller.UseCalibratedPalmInput = true;
  controller.ConfigureCalibratedPalm(threshold);
  controller.onPointerDown(contact(0, 20, 0, 0, 1, PointerKind.Pen));
  controller.onPointerMove(contact(20, 180, 0, 0, 1, PointerKind.Pen));
  controller.onPointerUp(contact(25, 180, 0, 0, 1, PointerKind.Pen));
  return controller;
}

test('calibrated palm erases only after a stable move and records one normally undoable area erase', () => {
  const controller = ink();
  const original = controller.Document.Strokes[0];
  controller.onPointerDown(contact(100));
  controller.onPointerMove(contact(130, 103));
  controller.onPointerMove(contact(191, 100));
  assert.deepEqual(controller.Document.Strokes, [original]);
  assert.equal(controller.History.UndoCount, 1);
  controller.onPointerMove(contact(204, 107));
  assert.notDeepEqual(controller.Document.Strokes, [original]);
  controller.onPointerMove(contact(243, 118));
  controller.onPointerUp(contact(247, 145, 0, 0));
  assert.equal(controller.History.UndoCount, 2);
  assert.equal(controller.Tool, InkTool.Pen);
  const edited = controller.Document.Strokes.slice();
  assert.ok(edited.at(-1).Points[0].X < 145);
  controller.Undo();
  assert.deepEqual(controller.Document.Strokes, [original]);
  controller.Redo();
  assert.deepEqual(controller.Document.Strokes, edited);
});

test('missing/corrupt axes, an uncalibrated device, cancellation, or a competing contact never erase', () => {
  for (const scenario of ['disabled', 'missing', 'extreme', 'cancel', 'second', 'disabled-during', 'background']) {
    const controller = ink(scenario === 'disabled' ? 0 : 19.5);
    const original = controller.Document.Strokes[0];
    controller.onPointerDown(contact(100));
    if (scenario === 'second') controller.onPointerDown(contact(140, 130, 50, 40, 3));
    if (scenario === 'disabled-during') controller.ConfigureCalibratedPalm(0);
    if (scenario === 'background') controller.ResetCalibratedPalm();
    if (scenario === 'cancel') controller.onPointerCanceled(contact(190, 110));
    if (scenario === 'missing') controller.onPointerMove(contact(193, 111, 45, 0));
    if (scenario === 'extreme') controller.onPointerMove(contact(193, 111, 61, 2));
    controller.onPointerMove(contact(208, 127));
    if (scenario === 'second') controller.onPointerMove(contact(243, 132, 50, 40, 3));
    controller.onPointerUp(contact(250, 127));
    assert.ok(controller.Document.Strokes.includes(original), scenario);
    assert.equal(controller.History.UndoCount, 1, scenario);
  }
});

test('the exact calibrated palm threshold never activates erasing and ends a previously stable gesture', () => {
  const atThreshold = ink(35);
  const stroke = atThreshold.Document.Strokes[0];
  atThreshold.onPointerDown(contact(100, 100, 35, 30));
  atThreshold.onPointerMove(contact(195, 110, 35, 30));
  atThreshold.onPointerUp(contact(220, 126, 35, 30));
  assert.deepEqual(atThreshold.Document.Strokes, [stroke]);
  assert.equal(atThreshold.History.UndoCount, 1);

  const pending = ink(35);
  const original = pending.Document.Strokes[0];
  pending.onPointerDown(contact(100));
  pending.onPointerMove(contact(195, 107, 35, 30));
  pending.onPointerMove(contact(225, 119));
  pending.onPointerUp(contact(240, 128));
  assert.deepEqual(pending.Document.Strokes, [original]);
  assert.equal(pending.History.UndoCount, 1);

  const active = ink(35);
  active.onPointerDown(contact(100));
  active.onPointerMove(contact(195, 110));
  const erased = active.Document.Strokes.slice();
  active.onPointerMove(contact(210, 145, 35, 30));
  active.onPointerMove(contact(225, 150));
  active.onPointerUp(contact(240, 165));
  assert.deepEqual(active.Document.Strokes, erased);
  assert.equal(active.History.UndoCount, 2);
});
