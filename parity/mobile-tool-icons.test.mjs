import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { buildGlyphCatalog, SRC_PATH } from '../tools/extract-glyphs.mjs';
import { WindowsGlyph } from '../harmony/controls/src/main/ets/WindowsGlyphs.ts';

const read = path => readFileSync(new URL(path, import.meta.url), 'utf8');
const source = readFileSync(SRC_PATH, 'utf8');
const iconMap = () => JSON.parse(read('icon-map.json'));

test('Both mobile hosts resolve the Windows selection, whiteboard and zoom commands to the original outlines', () => {
  const catalog = iconMap();
  const commands = buildGlyphCatalog(source, catalog);
  assert.deepEqual(commands, JSON.parse(read('glyphs.json')).glyphs);
  const byName = new Map(commands.map(row => [row.name, row]));
  for (const [name, alias, outline, ark] of [
    ['Select', 'SelectAll', 'select_object', WindowsGlyph.SelectWpf],
    ['SelectWpf', 'StorageOptical', 'select_object', WindowsGlyph.SelectWpf],
    ['Board', 'TVMonitor', 'whiteboard', WindowsGlyph.BoardWpf],
    ['BoardWpf', 'Handwriting', 'whiteboard', WindowsGlyph.BoardWpf],
    ['GestureZoom', 'ZoomIn', 'zoom_in', WindowsGlyph.ZoomIn],
  ]) {
    const command = byName.get(name);
    const legacy = catalog.segoe.find(row => row.name === alias);
    assert.equal(command.char.codePointAt(0), ark, name);
    assert.equal(command.fluentName, outline, name);
    assert.equal(command.segoeCodepoint, legacy.segoeCodepoint, name);
    assert.equal(command.codepoint, legacy.fluentCodepoint);
    assert.equal(command.codepoint, legacy.fluentRegularCodepoint);
    // An ArkUI symbol lookup can occur when the original Segoe ID is absent.
    const symbol = catalog.symbols.find(row => row.symbol === legacy.symbol);
    if (name !== 'GestureZoom') {
      assert.equal(symbol.fluentName, outline, name);
      assert.equal(symbol.fluentRegularCodepoint, command.codepoint);
      assert.equal(symbol.fluentCodepoint, command.codepoint);
    }
  }
});

test('Layer commands resolve to four distinct Fluent Position icons in the desktop and mobile catalogs', () => {
  const controls = read('../src/InkCanvas.Controls/Controls/SelectionToolbar.cs');
  const icons = new Map(buildGlyphCatalog(source, iconMap()).map(g => [g.name, g.char.codePointAt(0)]));
  for (const [operation, name, code] of [
    ['BringToFront', 'PositionToFront', 0xE9C1],
    ['MoveForward', 'PositionForward', 0xE9BD],
    ['MoveBackward', 'PositionBackward', 0xE9BB],
    ['SendToBack', 'PositionToBack', 0xE9BF],
  ]) {
    assert.equal(icons.get(name), code, name);
    assert.ok(controls.includes(`Glyphs.${name}, LayerAction.${operation}`), operation);
  }
});

test('A different valid glyph, a missing alias and a mismatched Regular face are detected before packaging', () => {
  const stale = iconMap();
  const target = stale.segoe.find(row => row.name === 'SelectAll');
  const original = target.fluentCodepoint;
  target.fluentRegularCodepoint = 'U+F7A4';
  assert.throws(() => buildGlyphCatalog(source, stale), /Regular and Filled IDs differ for SelectAll/);
  target.fluentCodepoint = target.fluentRegularCodepoint;
  assert.throws(() => buildGlyphCatalog(source, stale), /Select.*SelectAll/);
  target.fluentCodepoint = target.fluentRegularCodepoint = original;
  stale.segoe.push({ ...target });
  assert.throws(() => buildGlyphCatalog(source, stale), /Duplicate icon mapping/);
  stale.segoe = stale.segoe.filter(row => row.name !== 'SelectAll');
  assert.throws(() => buildGlyphCatalog(source, stale), /Missing mobile alias SelectAll/);
});
