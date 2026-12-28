import assert from 'node:assert/strict';
import test from 'node:test';
import { mobileBoardLaunchers, mobileLayout, mobileMoreRows }
  from '../harmony/controls/src/main/ets/MobileLayout.ts';

test('Harmony exposes geometry and physics directly in board More when their plugins are available', () => {
  assert.deepEqual(mobileBoardLaunchers('board', [], true), ['geometryConstruction', 'physicsLab']);
  assert.deepEqual(mobileBoardLaunchers('board', ['geometryConstruction'], true), ['physicsLab']);
  assert.deepEqual(mobileBoardLaunchers('board', ['physicsLab'], true), ['geometryConstruction']);
  assert.deepEqual(mobileBoardLaunchers('board', ['geometryConstruction'], false), []);
  assert.deepEqual(mobileBoardLaunchers('courseware', [], true), []);
  assert.deepEqual(mobileBoardLaunchers('annotate', [], true), []);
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
