import assert from 'node:assert/strict';
import test from 'node:test';
import { createDefaultSettings } from '../harmony/core/src/main/ets/settings/AppSettings.ts';
import {
  ERASER_DIAMETERS, INK_WASH_PEN_STYLE, InkBrush, inkBrushColor, regularInkStyle, toEraserRadius
} from '../harmony/core/src/main/ets/settings/OriginalMenuCatalog.ts';
import { parseSettings, stringifySettings } from '../harmony/core/src/main/ets/persistence/SettingsCodec.ts';

test('legacy Harmony and Windows writing settings preserve their appearance while ink-wash colors become independent', () => {
  for (const style of [4, INK_WASH_PEN_STYLE]) {
    const old = parseSettings(JSON.stringify({ Canvas: { InkStyle: style, PenColor: 0xff225588,
      HighlighterColor: 0xffcacf42, InkWashWidth: 30, HighlighterWidth: 18 } }));
    assert.equal(old.canvas.inkStyle, style);
    assert.equal(regularInkStyle(old.canvas), style === INK_WASH_PEN_STYLE ? 0 : style);
    assert.equal(inkBrushColor(old.canvas, InkBrush.Pen, false), 0xff225588);
    assert.equal(inkBrushColor(old.canvas, InkBrush.InkWash, false), 0xff225588);
    assert.equal(inkBrushColor(old.canvas, InkBrush.Highlighter, false), 0xffcacf42);
    old.canvas.penColor = 0xff00a040;
    const saved = parseSettings(stringifySettings(old));
    assert.equal(inkBrushColor(saved.canvas, InkBrush.Pen, true), 0xff00a040);
    assert.equal(inkBrushColor(saved.canvas, InkBrush.InkWash, true), 0xff225588);
    assert.equal(inkBrushColor(saved.canvas, InkBrush.Highlighter, true), 0xffcacf42);
    assert.equal(saved.canvas.InkWashWidth, 30);
    assert.equal(saved.canvas.highlighterWidth, 18);
  }
});

test('automatic defaults, a saved ordinary pen style and the exact eraser presets survive repeated loads', () => {
  const settings = createDefaultSettings();
  settings.canvas.inkStyle = INK_WASH_PEN_STYLE;
  settings.canvas.regularInkStyle = 6;
  settings.canvas.penColor = 0xff0067c0;
  settings.canvas.eraserDiameter = 112.5;
  let recovered = settings;
  for (let i = 0; i < 3; i++) recovered = parseSettings(stringifySettings(recovered));
  assert.equal(recovered.canvas.inkWashColor, undefined);
  assert.equal(regularInkStyle(recovered.canvas), 6);
  assert.equal(inkBrushColor(recovered.canvas, InkBrush.InkWash, true), 0xffffffff);
  assert.equal(inkBrushColor(recovered.canvas, InkBrush.InkWash, false), 0xff000000);
  assert.equal(inkBrushColor(recovered.canvas, InkBrush.Highlighter, true), 0xffeab308);
  assert.deepEqual(ERASER_DIAMETERS, [45, 72, 90, 112.5, 162]);
  assert.deepEqual(ERASER_DIAMETERS, ERASER_DIAMETERS.map((_, index) => toEraserRadius(index) * 2));
  assert.equal(recovered.canvas.eraserDiameter, ERASER_DIAMETERS[3]);
});
