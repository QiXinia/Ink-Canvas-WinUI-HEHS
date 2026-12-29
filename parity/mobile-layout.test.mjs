import test from 'node:test';
import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import { stripTypeScriptTypes } from 'node:module';
import { runInNewContext } from 'node:vm';
import { placeToolbar } from '../harmony/core/src/main/ets/selection/LayoutHelpers.ts';
import { boardDockLayout, boardViewport, mobileLayout, mobilePages, documentViewport, phoneNavigation,
  selectionSpace, selectionActions, mobileToolSection, mobileMoreRows } from '../harmony/controls/src/main/ets/MobileLayout.ts';
import { WindowsGlyph } from '../harmony/controls/src/main/ets/WindowsGlyphs.ts';
import { supportsWritingBar, writingHeader, writingViewport, writingRailWidth,
  writingSizes, writingColors } from '../harmony/controls/src/main/ets/TabletLayout.ts';

test('tablet writing chrome reserves only visible bars and the same page rail for ink and paper', () => {
  for (const [w, h] of [[650, 480], [768, 1024], [1024, 768], [1440, 960], [1600, 900]]) {
    assert.equal(supportsWritingBar(w, h), true);
    for (const board of [false, true]) for (const focus of [false, true]) {
      for (const expanded of [false, true]) for (const pages of [false, true]) {
        const view = writingViewport(w, h, board, focus, expanded, pages);
        assert.equal(view.top, writingHeader(board, focus, expanded) + 62);
        assert.equal(view.width + (pages && !focus ? writingRailWidth(w) : 0), w);
        assert.equal(view.centerX * 2, view.width);
        assert.equal((view.centerY - view.top) * 2, view.height);
        assert.equal(view.height + view.top + 8, h);
        assert.ok(view.height >= 310 && view.width >= 524);
        if (focus) assert.equal(view.top, 62);
      }
    }
    assert.ok(writingColors(w) >= 3 && writingColors(w) <= 7);
  }
  for (const [w,h] of [[649, 1080], [1200, 479], [360, 760], [832, 394]]) {
    assert.equal(supportsWritingBar(w, h), false);
  }
  assert.deepEqual(writingSizes(false, false), [2, 5, 10]);
  assert.deepEqual(writingSizes(false, true), [10, 30, 60]);
  assert.deepEqual(writingSizes(true, true), [18, 36, 64]);
});

test('residual toolbar commands have stable homes in all three More sections or the common footer', () => {
  for (const id of ['files', 'insertImage', 'saveAnnotatedPdf']) assert.equal(mobileToolSection(id), 'quick');
  for (const id of ['layers', 'pages', 'boardNavigator', 'boardSide', 'fitPage', 'cover']) assert.equal(mobileToolSection(id), 'view');
  for (const id of ['inkCast', 'geometryConstruction', 'aiLibrary', 'pen', 'laser']) assert.equal(mobileToolSection(id), 'extensions');
  for (const id of ['tools', 'settings', 'toggleCollapse']) assert.equal(mobileToolSection(id), 'footer');
  const ids = ['settings', 'tools', 'toggleCollapse', 'files', 'layers', 'boardSide', 'pages', 'laser'];
  assert.equal(mobileMoreRows(ids, 2), 2);
  assert.equal(mobileMoreRows(ids, 1), 3);
  assert.equal(mobileMoreRows(['laser', 'files', 'tools', 'settings'], 2), 1);
});

test('HarmonyOS and Kotlin use the same breakpoints, margins and button capacities', () => {
  const { windows } = JSON.parse(readFileSync(new URL('../shared/mobile/layout.json', import.meta.url)));
  for (const [w, h, ...expected] of windows) {
    const layout = mobileLayout(w, h, 'board', false);
    assert.deepEqual([layout.windowMode, layout.margin, layout.button, layout.capacity], expected, w + 'x' + h);
    assert.equal(layout.compact, ['PHONE', 'SIDE'].includes(expected[0]));
  }
});

test('the tablet board leaves two identical side spaces, a centered counter and one unobstructed writing row', () => {
  for (const scale of [0.5, 0.75, 1, 1.1, 1.25, 1.5, 2]) for (let width = 650; width <= 1800; width++) {
    const { cell, labelWidth, capacity, settings, zoomButtons, swatches } = boardDockLayout(width, scale);
    const center = cell * 3 + 84;
    const left = cell * 3 + 12 + (swatches ? 22 + cell * swatches : 0);
    const right = 72 + cell * (2 + Number(settings) + 2 * Number(zoomButtons));
    assert.ok(left + 12 <= (width - 24 - center) / 2);
    assert.ok(right + 12 <= (width - 24 - center) / 2);
    assert.ok(cell >= 48 && capacity >= 12 && cell * Math.min(capacity, 17) + 38 <= width - 24);
    assert.ok(labelWidth >= cell && labelWidth * Math.min(capacity, 17) + 38 <= width - 24);
    const area = boardViewport(width, 480, false, scale);
    assert.ok(area.top >= cell + 24 && area.top + area.height <= 480 - cell - 34);
    const menu = selectionSpace(width, 480, false, false, false, area);
    assert.ok(menu.work[1] >= area.top && menu.work[3] <= area.top + area.height);
  }
  assert.equal(boardDockLayout(960, 1).swatches, 3);
  assert.equal(boardDockLayout(1100, 1).swatches, 4);
  assert.equal(boardDockLayout(1200, 1).labelWidth, 66);
  const side = boardViewport(720, 320, false, 1);
  assert.ok(side.width < 660 && side.centerX < 330 && side.top >= 58);
});

test('a read-only PDF uses phone slots for reading instead of disabled ink commands', () => {
  for (const [width, height] of [[240, 300], [320, 640], [360, 820], [760, 340], [425, 700]]) {
    const view = mobileLayout(width, height, 'courseware', true, false);
    assert.ok(view.tools.length <= view.capacity && view.tools.includes('search') && view.tools.includes('more'));
    assert.ok(!view.tools.some(id => ['pen', 'eraser', 'select', 'redo', 'undo'].includes(id)));
    if (view.capacity >= 6) assert.ok(view.tools.includes('zoomIn') && view.tools.includes('zoomOut'));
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
        const width = 49 * (actions.length + 1) + 10 + nav.counter; // includes leading Back
        assert.ok(nav.counter >= 48 && width <= available, mode + ' ' + w + 'x' + h);
        if (available >= 205) assert.ok(nav.previous && nav.next);
        if (mode === 'board' && available >= 254) assert.ok(nav.endAction);
        if (mode === 'courseware') assert.ok(!nav.open && !nav.endAction);
      }
    }
    for (const folded of [false, true]) for (const search of [false, true]) {
      const space = selectionSpace(w, h, false, folded, search);
      const view = documentViewport(w, h, false, folded, search);
      const menu = selectionActions(space.width);
      const count = 2 + [menu.clone, menu.remove, menu.style, menu.transform, menu.layers, menu.close].filter(Boolean).length;
      assert.ok(menu.cell >= 44 && count * menu.cell + 8 <= space.width);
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
  assert.equal(selectionActions(183).transform, false);
  assert.equal(selectionActions(184).transform, true);
  assert.equal(selectionActions(228).layers, true);
  assert.equal(selectionActions(308).style, true);
  assert.equal(selectionActions(344).clone, true);
  assert.equal(selectionActions(360).remove, true);
});

test('narrow boards prioritize drawing, while search and text retain the phone capture slot', () => {
  const tools = (mode, pdf) => mobileLayout(360, 800, mode, pdf).tools;
  const slot = tools('annotate', false).indexOf('paperScan');
  assert.equal(tools('board', false)[slot], 'shapes');
  assert.ok(mobileLayout(320, 660, 'board', false).tools.includes('shapes'));
  assert.ok(tools('courseware', true).includes('shapes'));
  assert.ok(!mobileLayout(420, 840, 'courseware', true, false).tools.includes('shapes'));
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

test('every Harmony tablet tool menu entry resolves to a glyph instead of a label initial', () => {
  const page = readFileSync(new URL('../harmony/entry/src/main/ets/pages/Index.ets', import.meta.url), 'utf8').replaceAll('\r', '');
  const icons = readFileSync(new URL('../harmony/controls/src/main/ets/IconGlyph.ets', import.meta.url), 'utf8').replaceAll('\r', '');
  const functionSource = name => {
    const start = icons.indexOf('function ' + name + '(');
    assert.notEqual(start, -1, name);
    return icons.slice(start, icons.indexOf('\n}', start) + 2);
  };
  const symbols = new Set([...icons.matchAll(/\{ symbol: '([^']+)', fluentCp: 0x[\da-f]+ \}/gi)].map(match => match[1]));
  for (const match of icons.matchAll(/\$r\('sys\.symbol\.([^']+)'\)/g)) symbols.add(match[1]);
  const source = [functionSource('symbolForTool'), functionSource('fluentCodepointForTool')].join('\n');
  const mapping = runInNewContext(stripTypeScriptTypes(source, { mode: 'transform' }) +
    '\n({ symbolForTool, fluentCodepointForTool })', { WindowsGlyph });
  const entries = new Set([...page.matchAll(/this\.ToolEntry\([\s\S]*?,\s*'([A-Za-z]+)'\)/g)].map(match => match[1]));
  assert.ok(entries.has('saveAnnotatedPdf') && entries.has('shareCanvas'));
  const unresolved = [...entries].filter(id => !mapping.fluentCodepointForTool(id) && !symbols.has(mapping.symbolForTool(id)));
  assert.deepEqual(unresolved, []);
});
