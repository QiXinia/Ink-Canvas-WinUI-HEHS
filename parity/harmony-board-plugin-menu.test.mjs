import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { mobileBoardLaunchers, mobileLayout, mobileMoreColumns, mobileMorePriority, mobileMoreRows }
  from '../harmony/controls/src/main/ets/MobileLayout.ts';

test('Harmony exposes geometry and physics directly in board More when their plugins are available', () => {
  assert.deepEqual(mobileBoardLaunchers('board', [], true), ['geometryConstruction', 'physicsLab']);
  assert.deepEqual(mobileBoardLaunchers('board', ['geometryConstruction'], true), ['physicsLab']);
  assert.deepEqual(mobileBoardLaunchers('board', ['physicsLab'], true), ['geometryConstruction']);
  assert.deepEqual(mobileBoardLaunchers('board', ['geometryConstruction'], false), []);
  assert.deepEqual(mobileBoardLaunchers('courseware', [], true), []);
  assert.deepEqual(mobileBoardLaunchers('annotate', [], true), []);
});

test('capture, document camera, video insertion and cloud viewing have distinct glyphs across menus', () => {
  const menu = readFileSync(new URL('../harmony/controls/src/main/ets/PhoneWorkspace.ets', import.meta.url), 'utf8');
  for (const [id, glyph] of [['paperScan', 'Camera'], ['visualizer', 'Video'], ['insertVideo', 'Play'],
    ['watchCloudPresentation', 'PlayCircle']]) {
    assert.match(menu, new RegExp(`new PhoneTool\\('${id}', t\\('[^']+'\\), WindowsGlyph\\.${glyph}\\)`));
  }
  const dock = readFileSync(new URL('../harmony/controls/src/main/ets/BoardDock.ets', import.meta.url), 'utf8');
  assert.match(dock, /Command\('insertVideo', t\('board.file.insertVideo'\), WindowsGlyph.Play/);
});

test('Harmony board More keeps lesson inputs and enabled presentation controls reachable on the first screen', () => {
  const available = ['undo', 'physicsLab', 'inkCast', 'paperScan', 'insertPdf', 'watchCloudPresentation',
    'visualizer', 'files', 'detachDesktopToolbar', 'geometryConstruction', 'insertImage'];
  const ordered = mobileMorePriority(available);
  assert.deepEqual(ordered, ['paperScan', 'visualizer', 'insertImage', 'insertPdf',
    'geometryConstruction', 'physicsLab', 'inkCast', 'watchCloudPresentation', 'files', 'detachDesktopToolbar']);
  assert.deepEqual(mobileMorePriority(['files', 'geometryConstruction', 'insertPdf', 'insertImage', 'paperScan']),
    ['paperScan', 'insertImage', 'insertPdf', 'geometryConstruction', 'files']);
  for (const width of [320, 360, 500, 1024]) assert.equal(mobileMoreColumns(width), 4);
  assert.equal(mobileMoreColumns(270), 3);
});

test('Harmony board More shortcuts use no rail slots in portrait, short landscape or tablet layouts', () => {
  for (const [width, height] of [[320, 660], [500, 320], [850, 1040]]) {
    const layout = mobileLayout(width, height, 'board', false);
    assert.ok(layout.tools.includes('more'));
    assert.ok(layout.tools.length <= layout.capacity);
    const pinned = mobileBoardLaunchers('board', [], true);
    assert.ok(pinned.every(id => !layout.tools.includes(id)));
    const scrollable = ['pen', 'paper', 'files', 'boardLibrary', 'tools', 'settings'];
    assert.equal(mobileMoreRows(scrollable, 2), 1);
  }
});
