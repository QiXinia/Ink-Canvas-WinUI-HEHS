import test from 'node:test';
import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import { placeToolbar } from '../harmony/core/src/main/ets/selection/LayoutHelpers.ts';
import { mobileLayout, mobilePages, documentViewport, phoneNavigation, selectionSpace, selectionActions } from '../harmony/controls/src/main/ets/MobileLayout.ts';

test('HarmonyOS and Kotlin use the same breakpoints, margins and button capacities', () => {
  const { windows } = JSON.parse(readFileSync(new URL('../shared/mobile/layout.json', import.meta.url)));
  for (const [w, h, ...expected] of windows) {
    const layout = mobileLayout(w, h, 'board', false);
    assert.deepEqual([layout.windowMode, layout.margin, layout.button, layout.capacity], expected, w + 'x' + h);
    assert.equal(layout.compact, ['PHONE', 'SIDE'].includes(expected[0]));
  }
});

test('phone and split windows always fit the primary rail at 48 vp per target', () => {
  for (const [w, h] of [[240, 218], [240, 420], [320, 240], [320, 690], [360, 768], [412, 850], [480, 640], [640, 410], [800, 390], [600, 900]]) {
    const bar = mobileLayout(w, h, 'board', false);
    assert.equal(bar.compact, true);
    assert.equal(bar.side, w > h && h < 480);
    assert.ok(bar.tools.length * 48 + 12 + 2 * bar.margin <= (bar.side ? h : w));
    assert.ok(['pen', 'eraser', 'undo', 'more'].every(id => bar.tools.includes(id)));
    assert.equal(new Set(bar.tools).size, bar.tools.length);
  }
});

test('fixed navigation and selection actions avoid rails even after rotation or a PDF search', () => {
  for (const [w, h] of [[200, 184], [225, 215], [240, 232], [240, 360], [288, 228], [320, 240], [320, 640], [345, 530], [370, 800], [412, 892], [650, 428], [820, 392],
    [360, 283], [600, 780], [960, 600]]) {
    const layout = mobileLayout(w, h, 'board', false);
    for (const mode of ['board', 'courseware']) {
      if (layout.compact) {
        const nav = phoneNavigation(w, h, mode);
        const available = w - (layout.side ? 68 + layout.margin : layout.margin * 2);
        const actions = [nav.next, nav.previous, nav.endAction, nav.share, nav.open].filter(Boolean);
        const width = 49 * actions.length + 10 + nav.counter;
        assert.ok(nav.counter >= (w >= 320 ? 62 : 48) && width <= available, mode + ' ' + w + 'x' + h);
        if (w >= 240) assert.ok(nav.previous && nav.next);
        if (w >= 320) assert.ok(nav.endAction);
        if (mode === 'courseware') assert.equal(nav.open, false);
      }
    }
    for (const folded of [false, true]) for (const search of [false, true]) {
      const space = selectionSpace(w, h, false, folded, search);
      const view = documentViewport(w, h, false, folded, search);
      const menu = selectionActions(space.width);
      const count = 2 + Number(menu.clone) + Number(menu.colors) + Number(menu.remove) + 2 * Number(menu.widths);
      assert.ok(count * 48 + 8 <= space.width);
      for (const rect of [[0, 0, 33, 31], [w - 40, h - 38, w, h], [0, 0, w, h]]) {
        const [l, t, r, b] = placeToolbar(space.work, rect, [0, 0, 0, 0], space.width, space.height, 10);
        assert.ok(l >= 0 && t >= view.top && r <= view.width && b <= view.top + view.height);
        assert.equal(r - l, space.width);
        assert.ok(Math.abs(b - t - 56) < 1e-9);
      }
    }
  }
});

test('temporary keyboard insets preserve an overflow menu and narrow windows use one column', () => {
  for (let h = 108; h < 240; h += 4) {
    const layout = mobileLayout(285, h, 'courseware', false);
    assert.equal(layout.columns, 1);
    assert.equal(layout.tools.at(-1), 'more');
    assert.ok(layout.tools.length <= layout.capacity);
    assert.deepEqual(layout.tools, ['pen', 'eraser', 'undo'].slice(0, layout.capacity - 1).concat('more'));
  }
  assert.equal(selectionActions(199).colors, false);
  assert.equal(selectionActions(200).colors, true);
  assert.equal(selectionActions(248).remove, true);
  assert.equal(selectionActions(344).widths, true);
});

test('scan, PDF search and Office text occupy the same slot as the document changes', () => {
  const tools = (mode, pdf) => mobileLayout(360, 800, mode, pdf).tools;
  const slot = tools('board', false).indexOf('paperScan');
  assert.ok(slot > 0);
  assert.equal(tools('courseware', true)[slot], 'search');
  assert.equal(tools('courseware', false)[slot], 'text');
  for (const [w, h] of [[650, 480], [720, 960], [1024, 600], [1440, 900]]) {
    assert.equal(mobileLayout(w, h, 'board', false).compact, false);
  }
  assert.deepEqual(mobilePages(3), [0, 1, 2]);
  assert.equal(mobilePages(1000).length, 99);
});

test('page images and handwritten overlays share the unobscured preview area in portrait, landscape and fullscreen', () => {
  for (const [width, height] of [[360, 780], [320, 240], [780, 360], [1024, 768]]) {
    const view = documentViewport(width, height, false, false, false);
    const layout = mobileLayout(width, height, 'courseware', true);
    assert.equal(view.centerX, view.width / 2);
    assert.equal(view.centerY, view.top + view.height / 2);
    if (layout.compact && layout.side) assert.ok(view.width + 60 + layout.margin <= width);
    if (layout.compact && !layout.side) assert.ok(view.top + view.height + 60 + layout.margin <= height);
    assert.ok(documentViewport(width, height, false, false, true).top >= view.top);
    const full = documentViewport(width, height, true, false, false);
    assert.deepEqual([full.width, full.height, full.top], [width, height, 0]);
  }
});
