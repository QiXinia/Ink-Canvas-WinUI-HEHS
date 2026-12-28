import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { SmartScriptMode, TaperKind } from '@inkcanvas/core';
import { InkController, PointerKind, PointerSample } from '@inkcanvas/ink';

const readSample = file => JSON.parse(readFileSync(new URL(`../shared/mobile/${file}`, import.meta.url), 'utf8'));
const criteria = readSample('ink-detached.json');
const handwriting = readSample(criteria.sample).strokes;

function sampleLiveHandwriting(mode, scale, spacing) {
  const controller = new InkController();
  controller.RecognizeShapes = false;
  controller.CurrentAttributes.BaseWidth = criteria.baseWidth * scale;
  controller.CurrentAttributes.TaperKind = TaperKind.None;
  controller.SmartScriptMode = mode;
  controller.SmartScriptCharacterSpacing = spacing;
  const history = [[]];
  handwriting.forEach((row, index) => {
    const length = row.length / 2;
    const packets = Array.from({ length }, (_, i) => new PointerSample(
      1, (row[i * 2] + 20) * scale, (row[i * 2 + 1] + 20) * scale,
      .3 + .4 * i / Math.max(1, length - 1), 0, 0, PointerKind.Pen,
      index * 350 + i * 6, false, false, 0, 0, true));
    controller.onPointerDown(packets[0]);
    for (const packet of packets.slice(1)) controller.onPointerMove(packet);
    controller.onPointerUp(packets.at(-1));
    history.push(controller.Document.Strokes.slice());
  });
  return { controller, history };
}

const within = (strokes, [a, b]) => strokes[b].bounds().centerX() - strokes[a].bounds().centerX();
const points = strokes => strokes.map(stroke => stroke.Points.map(p => [p.X, p.Y, p.Width, p.Pressure, p.TimeMs]));

test('Harmony keeps disconnected handwriting together during real pointer commits at all sample scales and spacing settings', () => {
  for (const scale of criteria.scales) {
    const raw = sampleLiveHandwriting(SmartScriptMode.Off, scale, 1).history.at(-1);
    for (const mode of criteria.modes) {
      for (const spacing of criteria.characterSpacing) {
        const result = sampleLiveHandwriting(mode, scale, spacing).history.at(-1);
        assert.equal(result.length, raw.length);
        assert.ok(result.every(stroke => stroke.Count > 0 && stroke.Points.some(sample => sample.HasPressure)));
        for (const pair of criteria.withinGlyph) {
          const drift = Math.abs(within(result, pair) - within(raw, pair)) / scale;
          assert.ok(drift <= criteria.maxInternalDrift, `scale ${scale}, mode ${mode}, spacing ${spacing}: ${pair}, ${drift}`);
        }
      }
    }
  }
});

test('Harmony restores all neighboring ink exactly through repeated undo and redo of continuous handwriting', () => {
  for (const spacing of [.6, 1.8]) {
    const { controller, history } = sampleLiveHandwriting(SmartScriptMode.Strong, 1, spacing);
    const reference = history.map(points);
    assert.equal(controller.History.UndoCount, handwriting.length);
    for (let replay = 0; replay < 2; replay++) {
      for (let i = history.length - 2; i >= 0; i--) {
        controller.Undo();
        assert.deepEqual(points(controller.Document.Strokes), reference[i]);
        assert.ok(controller.Document.Strokes.every((stroke, index) => stroke === history[i][index]));
      }
      for (let i = 1; i < history.length; i++) {
        controller.Redo();
        assert.deepEqual(points(controller.Document.Strokes), reference[i]);
        assert.ok(controller.Document.Strokes.every((stroke, index) => stroke === history[i][index]));
      }
    }
  }
});
