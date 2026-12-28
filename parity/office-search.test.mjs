import test from 'node:test';
import assert from 'node:assert/strict';
import {
  nativeSlideExcerpt, parseOfficeMatches
} from '../harmony/entry/src/main/ets/pages/OfficeSearch.ts';
import { documentPageIndex } from '../harmony/core/src/main/ets/document/DocumentPage.ts';

test('PDF and Office page fields accept localized digits and reject out-of-range input', () => {
  for (const value of ['12', '１２', '١٢', '۱۲', '१२', '๑๒']) assert.equal(documentPageIndex(value, 12), 11);
  assert.equal(documentPageIndex('２０００', 2000), 1999);
  assert.equal(documentPageIndex('2001', 2000), -1);
  assert.equal(documentPageIndex('1', 0), -1);
  assert.equal(documentPageIndex('1', Number.NaN), -1);
  for (const invalid of ['', '0', '13', '2-1', '1.5', '٢a', '−1', '1e1']) {
    assert.equal(documentPageIndex(invalid, 12), -1, invalid);
  }
});

test('the native slide fallback uses the same whitespace and width matching as ArkWeb', () => {
  assert.equal(nativeSlideExcerpt(['ＬＥＳＳＯＮ', '   3'], 'Lesson  3'), 'LESSON 3');
  const result = nativeSlideExcerpt(['a'.repeat(512), '数据可视化', 'b'.repeat(512)], ' 数据可视化 ');
  assert.ok(result.startsWith('…') && result.endsWith('…') && result.includes('数据可视化'));
  assert.equal(nativeSlideExcerpt(['lesson 1'], ' '), '');
  assert.equal(nativeSlideExcerpt(['lesson 1'], 'lesson 2'), '');
});

test('only ordered, bounded, in-batch results are accepted from the Office reader', () => {
  assert.deepEqual(parseOfficeMatches('[[3,"A"],[7,"B"]]', 3, 5),
    [{ page: 3, excerpt: 'A' }, { page: 7, excerpt: 'B' }]);
  for (const rows of [[[2, 'x']], [[8, 'x']], [[4, 'x'], [4, 'x']], [[4, null]], [[4, 'a'.repeat(221)]]]) {
    assert.throws(() => parseOfficeMatches(JSON.stringify(rows), 3, 5));
  }
});
