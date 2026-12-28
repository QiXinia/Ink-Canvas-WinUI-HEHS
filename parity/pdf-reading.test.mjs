import assert from 'node:assert/strict';
import test from 'node:test';
import { readFileSync } from 'node:fs';
import { InkPoint, InkStroke, StrokeAttributes } from '@inkcanvas/core';
import { PdfReadingLayout } from '../harmony/entry/src/main/ets/pages/PdfReadingLayout.ts';
import { DocumentScroll } from '../harmony/entry/src/main/ets/pages/DocumentScroll.ts';

const examples = JSON.parse(readFileSync(new URL('../shared/mobile/pdf-reading.json', import.meta.url), 'utf8'));

test('continuous PDF prioritises visible sheets, then one full row ahead and behind even at page 2,000', () => {
  const pages = Array.from({ length: 2000 }, () => [700, 960]);
  const layout = new PdfReadingLayout(pages, 2, true, 36);
  const from = layout.pages[1002].Top;
  assert.deepEqual(layout.visible(from, from + 500), [1001, 1002]);
  assert.deepEqual(layout.renderOrder(from, from + 500, 1002, true), [1002, 1001, 1003, 1004, 999, 1000]);
  assert.deepEqual(layout.renderOrder(from, from + 500, 1001, false), [1001, 1002, 999, 1000, 1003, 1004]);
  assert.deepEqual(layout.visible(from - 25, from - 2), []);
  assert.deepEqual(layout.renderOrder(0, 800, 0, true), [0, 1, 2]);
  assert.deepEqual(layout.renderOrder(layout.height - 800, layout.height, 1999, true), [1999, 1997, 1998]);
  const single = new PdfReadingLayout(pages, 1, false, 36);
  const y = single.pages[1901].Bottom;
  assert.deepEqual(single.renderOrder(y - 100, y + 200, 1902, true), [1902, 1901, 1903, 1900]);
  assert.deepEqual(single.visible(single.height + 1, single.height + 500), []);
  assert.deepEqual(new PdfReadingLayout([], 1, false, 36).renderOrder(0, 100, 0, true), []);
});

test('momentum tracks elapsed time and cancels on a hold, pinch, new contact or frame stall', () => {
  function motion() {
    const scroll = new DocumentScroll();
    scroll.begin(0);
    for (let time = 10; time <= 80; time += 10) scroll.drag(-20, time);
    return scroll;
  }
  function travel(hz) {
    const scroll = motion();
    assert.equal(scroll.release(90), true);
    let delta = 0;
    for (let i = 0; i < hz / 2; i++) delta += scroll.next(1000 / hz);
    return delta;
  }
  assert.ok(travel(60) < -250);
  assert.ok(Math.abs(travel(60) - travel(120)) < .001);
  const s = motion();
  assert.equal(s.release(180), false);
  s.drag(12, 190);
  s.drag(16, 200);
  assert.equal(s.release(211), true);
  assert.ok(s.next(10) > 0);
  s.stop();
  s.drag(90, 220);
  assert.equal(s.release(222), false);
  assert.equal(s.next(15), 0);
  s.begin(225);
  s.drag(8, 230);
  s.drag(NaN, 244);
  assert.equal(s.release(245), false);
  for (const frame of [NaN, -1, 125]) {
    const stalled = motion();
    assert.ok(stalled.release(88));
    assert.equal(stalled.next(frame), 0);
    assert.equal(stalled.next(10), 0);
  }
  const contact = motion();
  assert.ok(contact.release(88));
  contact.begin(90);
  assert.equal(contact.next(10), 0);
});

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
