import { test } from 'node:test';
import assert from 'node:assert/strict';
import {
  fullSheet, moveCorner, pickCorner, validSheet, scanPagesFit, reorderScan, SCAN_PAGE_LIMIT,
  saveScanPage, comparisonPages, selectComparisonPage
} from '../harmony/entry/src/main/ets/pages/PaperScanModel.ts';

test('scan editor hit targets follow the preview, clamp to the image and reject crossed edges', () => {
  const full = fullSheet();
  assert.equal(pickCorner(full, 401, 596, 400, 600), 2);
  assert.equal(pickCorner(full, 200, 300, 400, 600), -1);
  const moved = moveCorner(full, 0, 60, 40, 600, 400, false);
  assert.deepEqual(moved, [0.1, 0.1, 1, 0, 1, 1, 0, 1]);
  assert.deepEqual(moveCorner(moved, 0, -10, -20, 600, 400, false), full);
  assert.equal(moveCorner(moved, 0, 520, 320, 600, 400, false), moved);
  assert.equal(validSheet(moveCorner(moved, 0, 520, 320, 600, 400, true)), false);
  assert.equal(validSheet([0, 0, 1, 0, 1, NaN, 0, 1]), false);
  assert.deepEqual(full, fullSheet());
});

const page = n => ({ width: 400, height: 600, corners: fullSheet(), encoded: '/9j/' + n });
test('gallery capacity and format are checked before inserting or exporting a batch', () => {
  const limit = Array.from({ length: SCAN_PAGE_LIMIT }, (_, i) => page(i));
  assert.equal(scanPagesFit(limit), true);
  assert.equal(scanPagesFit([...limit, page(0)]), false);
  assert.equal(scanPagesFit([]), false);
  assert.equal(scanPagesFit([{ ...page(0), encoded: 'data:bad' }]), false);
  assert.equal(scanPagesFit([{ ...page(0), height: 1921 }]), false);
  const large = { ...page(0), encoded: '/9j/' + 'A'.repeat(7 * 1024 * 1024) };
  assert.equal(scanPagesFit(Array(6).fill(large)), false);
  assert.equal(scanPagesFit(Array(5).fill(large)), true);
});

test('moving a scan keeps every other page in order, including repeated pictures', () => {
  const pages = [page(0), page(1), page(2), page(0)];
  const moved = reorderScan(pages, 2, 0);
  assert.deepEqual(moved, [page(2), page(0), page(1), page(0)]);
  assert.deepEqual(reorderScan(moved, 0, 2), pages);
  assert.equal(reorderScan(pages, -1, 1), pages);
  assert.equal(reorderScan(pages, 2, 4), pages);
});

test('correcting a saved page can replace it at full capacity without overwriting adjacent scans', () => {
  const pages = Array.from({ length: SCAN_PAGE_LIMIT }, (_, i) => page(i));
  const fixed = page(93);
  const replaced = saveScanPage(pages, fixed, 6);
  assert.equal(replaced.length, SCAN_PAGE_LIMIT);
  assert.equal(replaced[6], fixed);
  assert.deepEqual(pages[6], page(6));
  assert.deepEqual(replaced.filter((_, i) => i !== 6), pages.filter((_, i) => i !== 6));
  assert.equal(saveScanPage(pages, fixed, -1), null);
  assert.equal(saveScanPage(pages, fixed, pages.length), null);
  assert.equal(saveScanPage(pages, { ...fixed, encoded: '' }, 2), null);
  assert.deepEqual(saveScanPage([], fixed, -1), [fixed]);
});

test('two- and four-way comparisons order the active page first and swap existing picks', () => {
  assert.deepEqual(comparisonPages(5, 3, 4), [3, 4, 0, 1]);
  assert.deepEqual(comparisonPages(2, -1, 2), [0, 1]);
  assert.deepEqual(comparisonPages(3, 0, 4), []);
  assert.deepEqual(comparisonPages(5, 1, 3), []);
  const current = [3, 4, 0, 1];
  assert.deepEqual(selectComparisonPage(current, 1, 1, 5), [3, 1, 0, 4]);
  assert.deepEqual(selectComparisonPage(current, 1, 2, 5), [3, 2, 0, 1]);
  assert.equal(selectComparisonPage(current, -1, 3, 5), current);
  assert.equal(selectComparisonPage(current, 2, 5, 5), current);
  assert.deepEqual(current, [3, 4, 0, 1]);
});
