import assert from 'node:assert/strict';
import test from 'node:test';
import { InkPoint, InkStroke, PenNib, StrokeAttributes, TaperKind, WASH_OPACITY,
  matrixFromArray, washOptions } from '@inkcanvas/core';
import { toTaperKind, toPenStyle } from '../harmony/core/src/main/ets/settings/OriginalMenuCatalog.ts';
import { parseIcink, stringifyIcink } from '../harmony/core/src/main/ets/persistence/IcinkCodec.ts';
import { InkController } from '../harmony/ink/src/main/ets/InkController.ts';
import { InkTool, PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';
import { sceneCommandForStroke, CommittedStrokeCommands, LiveStrokeCommands } from '../harmony/ink/src/main/ets/SceneBuilder.ts';

import { quickTaperStyleForIndex, paletteWidthMaximum, storedBrushWidth, swatchMatches }
  from '../harmony/controls/src/main/ets/PenPaletteCatalog.ts';
import { createDefaultSettings, resetToRecommendation } from '../harmony/core/src/main/ets/settings/AppSettings.ts';
import { parseSettings, stringifySettings } from '../harmony/core/src/main/ets/persistence/SettingsCodec.ts';

test('tablet writing and eraser diameter are opt-in and reset without changing old settings files', () => {
  const current = createDefaultSettings();
  assert.equal(current.appearance.useTabletWritingBar === true, false);
  assert.equal(JSON.parse(stringifySettings(current)).canvas.eraserDiameter, undefined);
  current.appearance.useTabletWritingBar = true;
  current.gesture.singleFingerPan = true;
  current.canvas.eraserDiameter = 112.5;
  current.canvas.shapeKind = 34;
  const loaded = parseSettings(stringifySettings(current));
  assert.equal(loaded.appearance.useTabletWritingBar, true);
  assert.equal(loaded.gesture.singleFingerPan, true);
  assert.equal(loaded.canvas.eraserDiameter, 112.5);
  assert.equal(loaded.canvas.shapeKind, 34);
  resetToRecommendation(loaded);
  assert.equal(loaded.appearance.useTabletWritingBar, false);
  assert.equal(loaded.gesture.singleFingerPan, false);
  assert.equal(loaded.canvas.eraserDiameter, null);
  assert.equal(loaded.canvas.shapeKind, null);
});

test('palette widths, colors and brush controls retain independent values through settings reload', () => {
  assert.deepEqual([0, 1, 2, 3, 4].map(quickTaperStyleForIndex), [0, 1, 2, 5, 7]);
  assert.equal(paletteWidthMaximum(false, 1), 30);
  assert.equal(paletteWidthMaximum(true, 1), 120);
  assert.equal(paletteWidthMaximum(false, 7), 120);
  assert.equal(storedBrushWidth(120, false, 7), 120);
  assert.equal(storedBrushWidth(120, true, 7), 60);
  assert.equal(storedBrushWidth(22, false, 0), 11);
  assert.equal(swatchMatches(0xff000000, 0xff0000ff), false);
  assert.equal(swatchMatches(0xff234567, 0x76234567), true);
  const settings = createDefaultSettings();
  Object.assign(settings.canvas, { inkStyle: 7, inkWidth: 6, highlighterWidth: 32, InkWashWidth: 99,
    InkWash: { Dryness: 0.64, Angle: -121, Flatness: 0.55 }, penColor: 0xff335577, highlighterColor: 0xffccbbaa });
  const next = parseSettings(stringifySettings(settings));
  for (const key of ['inkStyle', 'inkWidth', 'highlighterWidth', 'InkWashWidth', 'InkWash', 'penColor', 'highlighterColor'])
    assert.deepEqual(next.canvas[key], settings.canvas[key]);
});

function brush(dry = 0.8) {
  const attributes = new StrokeAttributes();
  attributes.TaperKind = TaperKind.InkWash;
  attributes.BaseWidth = 32;
  const stroke = new InkStroke(attributes);
  stroke.InkWash = { Dryness: dry, Angle: 44, Flatness: 0.44 };
  stroke.InkWashSeed = 2317;
  return stroke;
}

test('wet ink and dry ink use distinct bands and transparent streaks with bounded, repeatable geometry', () => {
  const stroke = brush();
  for (let i = 0; i < 75; i++) stroke.addPoint(i * 5, 55 + Math.sin(i * 0.15) * 12, 0.7, i * 3, 45, 40, true);
  stroke.complete();
  const cache = new CommittedStrokeCommands();
  const command = cache.get(stroke, true);
  assert.deepEqual(WASH_OPACITY, [184, 77, 199, 240]);
  assert.equal(command.Wash.length, 4);
  assert.ok(command.Wash.every(c => c.layers.length === 4 && c.layers[0].length && c.layers[3].length === 3));
  assert.ok(command.Wash.some(c => c.cutouts.length > 0 && c.layers[1].length > 0));
  assert.ok(command.Contours.every(c => c.length >= 6 && c.length % 2 === 0 && c.every(Number.isFinite)));
  assert.equal(cache.get(stroke, true), command);
  const reopened = parseIcink(stringifyIcink([stroke]))[0];
  assert.deepEqual(sceneCommandForStroke(reopened), command);
  stroke.InkWash.Dryness = 0;
  const wet = cache.get(stroke, true);
  assert.ok(wet.Wash.every(c => c.cutouts.length === 0 && c.layers[1].length === 0));
  assert.notEqual(wet, command);
  assert.deepEqual(washOptions({ Dryness: 1.6, Angle: NaN, Flatness: -1 }), { Dryness: 1, Angle: 44, Flatness: 0 });
});

test('incremental brush keeps settled chunks and lift-off does not change the outlines', () => {
  const live = new LiveStrokeCommands();
  const stroke = brush(0.55);
  let early;
  let frame;
  for (let i = 0; i < 130; i++) {
    stroke.addPoint(i * 4, 95 + Math.cos(i / 10) * 12, 0.41, i * 8, 14, 30, true);
    if (i === 80) early = live.get(stroke, true).Chunks[0];
    if (i % 10 === 9) frame = live.get(stroke, true);
  }
  assert.equal(early, frame.Chunks[0]);
  stroke.complete();
  assert.deepEqual(frame.Chunks.map(c => c.Wash), sceneCommandForStroke(stroke, true).Wash);
  const flat = brush(0.4);
  flat.addPoint(0, 0);
  flat.addPoint(0, 0);
  assert.equal(sceneCommandForStroke(flat).Wash, undefined);
  flat.Attributes.IsHighlighter = true;
  flat.addPoint(50, 50);
  assert.equal(sceneCommandForStroke(flat).Wash, undefined);
});

test('a selected ink wash stroke rotates the brush, pen tilt and elliptical nib together and undo restores them', () => {
  const controller = new InkController();
  const stroke = brush();
  stroke.Attributes.Nib = PenNib.Ellipse45;
  stroke.restorePoints([new InkPoint(10, 5, 0.5, 12, 0, 30, 10, true), new InkPoint(20, 6, 0.5, 12, 16)]);
  stroke.complete();
  controller.Document.add(stroke);
  controller.Tool = InkTool.Select;
  controller.SelectAll();
  controller.TransformSelectionUndoable(matrixFromArray([0, 1, -1, 0, 100, 40]), 'rotate');
  assert.equal(stroke.Points[0].TiltX, -10);
  assert.equal(stroke.Points[0].TiltY, 30);
  assert.ok(Math.abs(stroke.InkWash.Angle + 46) < 0.0001);
  assert.ok(Math.abs(stroke.Attributes.NibRotation - Math.PI / 2) < 0.0001);
  controller.Undo();
  assert.equal(stroke.InkWash.Angle, 44);
  assert.equal(stroke.Attributes.NibRotation, 0);
  assert.equal(stroke.Points[0].TiltX, 30);
  controller.Redo();
  assert.ok(Math.abs(stroke.InkWash.Angle + 46) < 0.0001);
});

test('selecting the eighth style stores a per-stroke brush and seed and leaves the regular pen width alone', () => {
  assert.equal(toTaperKind(7), TaperKind.InkWash);
  assert.equal(toPenStyle(TaperKind.InkWash), 7);
  const controller = new InkController();
  controller.CurrentAttributes.BaseWidth = 4;
  controller.CurrentAttributes.TaperKind = toTaperKind(7);
  controller.InkWashWidth = 48;
  controller.InkWash = { Dryness: 0.8, Angle: 28, Flatness: 0.25 };
  const packet = x => new PointerSample(1, x, 30, 0.5, 0, 0, PointerKind.Pen, x);
  controller.onPointerDown(packet(5));
  controller.onPointerMove(packet(15));
  controller.onPointerUp(packet(90));
  const stroke = controller.Document.Strokes[0];
  assert.equal(stroke.Attributes.BaseWidth, 48);
  assert.equal(controller.CurrentAttributes.BaseWidth, 4);
  assert.deepEqual(stroke.InkWash, controller.InkWash);
  controller.InkWash.Dryness = 0.1;
  assert.equal(stroke.InkWash.Dryness, 0.8);
  assert.ok(Number.isInteger(stroke.InkWashSeed) && stroke.InkWashSeed > 0 && stroke.InkWashSeed < 10000);
  assert.ok(sceneCommandForStroke(stroke).Wash.length);
});
