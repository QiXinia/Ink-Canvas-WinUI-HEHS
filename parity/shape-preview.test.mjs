import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { ShapeKind } from '@inkcanvas/core';
import { shapePreview } from '../harmony/controls/src/main/ets/ShapePreview.ts';
import { SHAPE_MENU_ROWS, shapeTab, shapeNameKey, shapeTabRows, SHAPE_TAB_KEYS,
  QUICK_SHAPES, ShapePickerLayout, shapeGridRows, polygonGridRows } from '../harmony/controls/src/main/ets/ShapePickerCatalog.ts';

test('Windows shape sections keep every available shape in a unique five-column group', () => {
  const visible = SHAPE_TAB_KEYS.map((_, i) => shapeTabRows(i));
  assert.deepEqual(visible.map(section => section.flat().length), [11, 17, 8, 16, 14]);
  assert.deepEqual(visible.flat(2).map(e => e.Id).sort(), SHAPE_MENU_ROWS.flat().map(e => e.Id).sort());
  visible.forEach((rows, i) => {
    assert.ok(rows.every(row => row.length && row.length <= 5));
    for (const entry of rows.flat()) {
      assert.equal(shapeTab(entry.Kind), i);
      assert.equal(shapeNameKey(entry.Kind), entry.LabelKey);
    }
  });
  assert.equal(shapeTab(ShapeKind.Trapezoid), 1);
  assert.equal(shapeTab(ShapeKind.Cuboid), 3);
  assert.equal(shapeTab(-1), 0);
});

test('all 66 shape buttons have exclusive keys and fit their complete example inside the canvas', () => {
  const entries = SHAPE_MENU_ROWS.flat();
  assert.equal(entries.length, 66);
  assert.equal(new Set(entries.map(item => item.Id)).size, entries.length);
  assert.equal(new Set(entries.map(item => item.Kind)).size, entries.length);
  for (const entry of entries) {
    const points = shapePreview(entry.Kind, 40, 30).flat();
    assert.ok(points.length >= 2, entry.Id);
    for (const p of points) {
      assert.ok(p.X >= 2 && p.X <= 38 && p.Y >= 2 && p.Y <= 28, entry.Id);
    }
    assert.ok(Math.max(...points.map(p => p.X)) - Math.min(...points.map(p => p.X)) > 8, entry.Id);
  }
});

test('multi-stage figures preview the final shape and distinguish the two axes', () => {
  const preview = kind => shapePreview(kind, 40, 30);
  assert.equal(preview(ShapeKind.ParallelLine).length, 4);
  assert.ok(preview(ShapeKind.Cuboid).length > 4);
  assert.equal(preview(ShapeKind.RoundedRectangleRing).length, 2);
  assert.ok(preview(ShapeKind.Hyperbola).some(path => path.length > 12));
  assert.ok(preview(ShapeKind.HyperbolaWithAsymptotes).length > preview(ShapeKind.Hyperbola).length);
  assert.notDeepEqual(preview(ShapeKind.ParabolaRight), preview(ShapeKind.ParabolaUp));
  assert.notDeepEqual(preview(ShapeKind.CoordinateXOneWay), preview(ShapeKind.CoordinateYOneWay));
});

test('Windows catalogue names, storage IDs and Android labels map to the same 66 entries', () => {
  const read = file => readFileSync(new URL('../' + file, import.meta.url), 'utf8').replaceAll('\r', '');
  const desktop = read('src/InkCanvas.Controls/Controls/ShapePreview.cs');
  const basic = desktop.split('ShapeMenuCategory[] Categories =')[1].split('ShapeMenuItem[][] Rows =')[0];
  const extensions = desktop.split('ShapeMenuItem[] BasicExpansionItems =')[1].split('];')[0];
  const labels = Array.from((basic + extensions).matchAll(/Item\(ShapeKind\.(\w+), "(controls\.shape\.\w+)"/g), m => [m[1], m[2]]);
  labels.push(['Polygon', 'controls.shapeMenu.polygons']);
  const all = SHAPE_MENU_ROWS.flat();
  assert.deepEqual(all.map(item => [item.Id, item.LabelKey]), labels);
  const kinds = read('src/InkCanvas.Core/Shapes/ShapeGenerator.cs').split('enum ShapeKind')[1].split('}')[0]
    .replace(/\/\/.*$/gm, '').match(/[A-Za-z_]\w*/g);
  for (const item of all) assert.equal(kinds[item.Kind], item.Id);
  const android = read('android/app/src/main/java/hehs/inkcanvas/qiqi/board/BoardModel.kt')
    .split('enum class InkTool(')[1].split('\n}')[0];
  const keys = [...android.matchAll(/\b[A-Z_0-9]+\("(\w+)"\)/g)].map(m => m[1]);
  const labelOf = item => item.Id === 'Polygon' ? 'polygon' : item.LabelKey.slice('controls.shape.'.length);
  assert.deepEqual(keys.sort(), all.map(labelOf).sort());
  const tools = new Map([...android.matchAll(/\b([A-Z_0-9]+)\("(\w+)"\)/g)].map(m => [m[1], m[2]]));
  const menu = read('android/app/src/main/java/hehs/inkcanvas/qiqi/BoardMenus.kt');
  const sections = menu.split('private enum class ShapeCategory')[1].split('\n    }')[0];
  const toolKeys = line => [...line.matchAll(/InkTool\.([A-Z_0-9]+)/g)].map(m => tools.get(m[1]));
  const categories = [...sections.matchAll(/\b[A-Z]+\("(controls\.shapeMenu\.[\w.]+)",([^)]+)\)/g)];
  assert.deepEqual(categories.map(m => m[1]), SHAPE_TAB_KEYS);
  assert.deepEqual(categories.map(m => toolKeys(m[2])),
    SHAPE_TAB_KEYS.map((_, i) => shapeTabRows(i).flat().map(labelOf)));
  assert.deepEqual(toolKeys(menu.split('val favorites = arrayOf(')[1].split(')')[0]),
    QUICK_SHAPES.map(kind => labelOf(all.find(item => item.Kind === kind))));
  const androidStorage = read('android/app/src/main/java/hehs/inkcanvas/qiqi/board/BoardShapes.kt')
    .split('val windowsShapeLabels = listOf(')[1].split(')')[0];
  const expected = all.slice().sort((a, b) => a.Kind - b.Kind).map(labelOf);
  assert.deepEqual([...androidStorage.matchAll(/"(\w+)"/g)].map(m => m[1]), expected);
});

test('the two-row quick grid and detailed library reflow without losing or reordering any item', () => {
  for (const width of [240, 280, 320, 360, 400, 600, 800, 1120, 1440]) {
    for (const height of [170, 240, 380, 640, 900]) {
      const quick = new ShapePickerLayout(width, height, 1, false, false, true);
      const common = shapeGridRows(-1, quick.columns);
      assert.deepEqual(common.flat().map(item => item.Kind), QUICK_SHAPES);
      if (width >= 320) assert.equal(common.length, 2);
      assert.equal(new Set(QUICK_SHAPES).size, 12);
      for (const library of [false, true]) {
        const size = new ShapePickerLayout(width, height, 1, library, false);
        assert.ok(size.width <= width && size.maxBodyHeight <= height && size.libraryHeight <= height);
        assert.ok(size.itemWidth >= 40);
        for (let tab = 0; tab < 5; tab++) {
          const grid = shapeGridRows(tab, size.columns);
          assert.deepEqual(grid.flat(), shapeTabRows(tab).flat());
          assert.ok(grid.every(row => row.length > 0 && row.length <= size.columns));
        }
        assert.deepEqual(polygonGridRows(size.columns).flat(), Array.from({ length: 14 }, (_, i) => i + 3));
      }
    }
  }
});

test('width controls are confined to the library and fit next to the swatches or on their own row', () => {
  for (const width of [240, 280, 320, 360, 490, 610, 612, 650, 800, 1120, 1440]) {
    for (const height of [170, 240, 293, 294, 380, 439, 440, 640, 900]) {
      const quick = new ShapePickerLayout(width, height, 1, false, false, true);
      assert.equal(quick.widthSlider, 0);
      assert.equal(quick.extraWidthRow, false);
      for (const polygons of [true, false]) {
        const size = new ShapePickerLayout(width, height, 1, true, polygons);
        const reserved = 54 + (polygons ? 0 : 50) + (size.inlineStyles ? 50 : 0) + (size.extraWidthRow ? 44 : 0);
        assert.ok(reserved + size.libraryHeight <= height);
        if (size.extraWidthRow) {
          assert.ok(size.widthSlider <= size.width - 24);
          assert.ok(height >= 440);
        } else if (size.widthSlider > 0) {
          assert.ok(size.widthSlider >= 110);
          assert.ok(size.widthSlider + (size.swatchCount + 3) * 44 + 15 < size.width);
        }
        if (height >= 440) assert.ok(size.widthSlider > 0);
      }
    }
  }
});
