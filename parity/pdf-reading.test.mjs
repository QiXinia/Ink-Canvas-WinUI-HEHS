import assert from 'node:assert/strict';
import test from 'node:test';
import { readFileSync } from 'node:fs';
import { InkPoint, InkStroke, StrokeAttributes } from '@inkcanvas/core';
import { PdfReadingLayout } from '../harmony/entry/src/main/ets/pages/PdfReadingLayout.ts';

const examples = JSON.parse(readFileSync(new URL('../shared/mobile/pdf-reading.json', import.meta.url), 'utf8'));

test('Android and Harmony use the same continuous PDF origins, seams and page ownership', () => {
  for (const item of examples.cases) {
    const layout = new PdfReadingLayout(item.heights.map(h => [examples.unitsPerPage, h]),
      item.columns, item.cover, item.gutter);
    assert.deepEqual([layout.width, layout.height], item.size);
    assert.deepEqual(layout.pages.map(box => [box.Left, box.Top]), item.origins);
    for (const [x, y, expected] of item.nearest) assert.equal(layout.nearest(x, y), expected);
    for (const path of item.paths) {
      const stroke = new InkStroke(new StrokeAttributes());
      stroke.restorePoints(path.points.map(([x, y], i) => new InkPoint(x, y, .2 + i * .3, 2 + 2 * i, 100 * i)));
      const fragments = layout.split(stroke, path.origin);
      assert.deepEqual(fragments.map(part => part.index), path.pages);
      for (let i = 1; i < fragments.length; i++) {
        const before = fragments[i - 1], after = fragments[i];
        const a = before.stroke.Points.at(-1), b = after.stroke.Points[0];
        const first = layout.pages[before.index], next = layout.pages[after.index];
        assert.ok(Math.abs(first.Left + a.X - next.Left - b.X) < .001);
        assert.ok(Math.abs(first.Top + a.Y - next.Top - b.Y) < .001);
        assert.equal(a.TimeMs, b.TimeMs);
        assert.equal(a.Pressure, b.Pressure);
        assert.equal(a.Width, b.Width);
      }
    }
  }
});
