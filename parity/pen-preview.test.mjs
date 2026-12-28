import assert from 'node:assert/strict';
import test from 'node:test';
import { InkStroke, PenNib, StrokeAttributes, TaperKind } from '@inkcanvas/core';
import { penPreviewStroke } from '../harmony/controls/src/main/ets/PenPreview.ts';

test('all eight pen style icons use the Windows sample, timing and ink engine', () => {
  const order = [TaperKind.Tail, TaperKind.Velocity, TaperKind.None, TaperKind.SmoothPen, TaperKind.SoftPen,
    TaperKind.Natural, TaperKind.Calligraphy, TaperKind.InkWash];
  for (const [style, kind] of order.entries()) {
    const stroke = penPreviewStroke(style, 0xff000000, true, 96, 32, 24, 1);
    assert.equal(stroke.Attributes.TaperKind, kind);
    assert.equal(stroke.Attributes.Nib, PenNib.Round);
    assert.equal(stroke.Attributes.BaseWidth, 8);
    assert.equal(stroke.InkWashSeed, 137);
    assert.equal(stroke.Points.length, 33);
    // Compare after the normal input filter has run on both paths.
    const attributes = Object.assign(new StrokeAttributes(), { BaseWidth: 8, TaperKind: kind });
    const expected = new InkStroke(attributes);
    expected.InkWashSeed = 137;
    let time = 0;
    for (let i = 0; i <= 32; i++) {
      const u = i / 32;
      time += 20 - 17 * u;
      expected.addPoint(6 + 84 * u, 16 + Math.sin(u * Math.PI * 2) * 6, .5, time);
    }
    expected.complete();
    assert.deepEqual(stroke.Points, expected.Points);
  }
});

test('live pen sample applies the actual nib, width and highlighter opacity', () => {
  const stroke = penPreviewStroke(6, 0xffffa300, false, 280, 88, 42, 1, true, 123);
  assert.equal(stroke.Points.length, 41);
  assert.equal(stroke.Attributes.Nib, PenNib.Ellipse45);
  assert.equal(stroke.Attributes.BaseWidth, 42);
  assert.equal(stroke.Attributes.IsHighlighter, true);
  assert.equal(stroke.Attributes.HighlighterAlpha, 123);
  assert.equal(stroke.Attributes.TaperKind, TaperKind.Calligraphy);
});
