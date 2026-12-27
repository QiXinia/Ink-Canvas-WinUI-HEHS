import assert from 'node:assert/strict';
import test from 'node:test';
import { PdfPageGeometry, pdfHighlight, pdfSearchIndex } from '@inkcanvas/core';
import { loadAdapter } from './node/arkts-adapter.mjs';

const { PdfPageSource } = await loadAdapter(
  new URL('../harmony/platform/src/main/ets/pdf/PdfPageSource.ets', import.meta.url), {
    '@kit.PDFKit': 'export const pdfService = { BoxType: { BOX_CROP: 1, BOX_MEDIA: 0 } };',
    '@kit.ImageKit': 'export const image = {};'
  });

function fixture() {
  const source = new PdfPageSource();
  const tasks = [];
  const doc = {
    released: 0,
    getPageCount: () => 3,
    getPage: () => ({
      getBox: () => ({ left: 10, bottom: 20, right: 110, top: 220 }),
      getRotation: () => 90,
      release() {}
    }),
    releaseDocument() { this.released++; },
    searchKey(term, callback) {
      const task = Promise.withResolvers();
      tasks.push({ ...task, term, callback });
      return task.promise;
    }
  };
  source.doc = doc;
  source.pageSize(0);
  return { source, tasks, doc };
}

test('search geometry respects crop, user unit and page rotation', () => {
  for (const rotation of [0, 90, 180, 270]) {
    const geometry = new PdfPageGeometry(10, 20, 110, 220, rotation, 2);
    const start = geometry.ToPdf({ X: geometry.DipWidth * .25, Y: geometry.DipHeight * .5 });
    const end = geometry.ToPdf({ X: geometry.DipWidth * .75, Y: geometry.DipHeight * .625 });
    const box = pdfHighlight(geometry, start.X, start.Y, end.X, end.Y);
    for (const [key, value] of Object.entries({ x: .25, y: .5, width: .5, height: .125 })) {
      assert.ok(Math.abs(box[key] - value) < 1e-8);
    }
    assert.equal(pdfHighlight(geometry, -10, -1, -4, -8), null);
    assert.equal(pdfHighlight(geometry, NaN, 1, 3, 5), null);
  }
});

test('missing CropBox uses MediaBox origin for rotated search and falls back to page dimensions', async () => {
  const { source, tasks, doc } = fixture();
  let released = 0;
  doc.getPage = page => ({
    getBox(type) {
      if (type === 1) throw new Error('missing crop');
      if (page === 1) return { left: 100, bottom: 50, top: 130, right: 300 };
      return { left: 0, bottom: 0, top: 0, right: 0 };
    },
    getRotation: () => 270,
    getWidth: () => 80, getHeight: () => 200, release() { released++; }
  });
  assert.deepEqual(source.pageSize(1), [80, 200]);
  assert.deepEqual(source.pageSize(2), [80, 200]);
  assert.equal(released, 2);
  const request = source.search('text');
  tasks[0].callback([
    { pageIndex: 1, contextString: 'text', rects: [{ left: 200, top: 130, right: 300, bottom: 90 }] },
    { pageIndex: 2, contextString: 'text', rects: [{ left: 100, top: 80, right: 200, bottom: 40 }] }
  ]);
  tasks[0].resolve();
  const results = await request;
  assert.equal(results.length, 2);
  for (const hit of results) {
    assert.equal(hit.boxes.length, 1);
    const [box] = hit.boxes;
    assert.equal(box.x + box.y, 0);
    assert.ok(Math.abs(box.width - .5) < 1e-8 && Math.abs(box.height - .5) < 1e-8);
  }
});

test('search wraps in both directions, including an empty or inactive result set', () => {
  assert.equal(pdfSearchIndex(-1, 0, 1), -1);
  assert.equal(pdfSearchIndex(-1, 3, -1), 2);
  assert.equal(pdfSearchIndex(0, 3, -1), 2);
  assert.equal(pdfSearchIndex(2, 3, 1), 0);
});

test('replacement search drains the prior native task and skips superseded terms', async () => {
  const { source, tasks } = fixture();
  const old = source.search('old');
  const skipped = source.search('skip');
  const current = source.search(' new ');
  assert.equal(tasks.length, 1);
  assert.equal(tasks[0].callback([]), true);
  tasks[0].resolve();
  assert.deepEqual(await old, []);
  assert.deepEqual(await skipped, []);
  assert.equal(tasks[1].term, 'new');
  const record = { pageIndex: 0, contextString: 'new', rects: [{ left: 10, top: 120, right: 60, bottom: 20 }] };
  assert.equal(tasks[1].callback([{ ...record, pageIndex: 3 }, record, record]), false);
  tasks[1].resolve();
  const hits = await current;
  assert.equal(hits.length, 2);
  const [box] = hits[0].boxes;
  assert.equal(box.x + box.y, 0);
  assert.ok(Math.abs(box.width - .5) < 1e-8 && Math.abs(box.height - .5) < 1e-8);
});

test('closing while searching releases the PDF once, after its final callback', async () => {
  const { source, tasks, doc } = fixture();
  const pending = source.search('pending');
  source.close();
  source.close();
  assert.equal(doc.released, 0);
  assert.equal(tasks[0].callback([]), true);
  tasks[0].resolve();
  assert.deepEqual(await pending, []);
  await Promise.resolve();
  assert.equal(doc.released, 1);
  assert.deepEqual(await source.search('closed'), []);
});

test('search caps expensive matches and recovers after an SDK error', async () => {
  const { source, tasks } = fixture();
  const error = source.search('error');
  tasks[0].reject(new Error('Kit error'));
  await assert.rejects(error, /Kit error/);
  const pending = source.search('word');
  const record = { pageIndex: 0, contextString: 'word', rects: [] };
  assert.equal(tasks[1].callback(Array(600).fill(record)), true);
  tasks[1].resolve();
  assert.equal((await pending).length, 500);
});

test('outline keeps nested headings below invalid parents and ignores out-of-range pages', () => {
  const { source, doc } = fixture();
  const node = (title, pageIndex, children = []) => ({
    getBookmarkInfo: () => ({ title }), getDestInfo: () => ({ pageIndex }),
    hasChild: () => !!children.length, getChildren: () => children
  });
  doc.getRootBookmarks = () => [node('group', -1, [node(' Lesson ', 2)]), node('missing', 3), node('Cover', 0)];
  assert.deepEqual(source.outline(), [{ title: 'Lesson', page: 2, depth: 1 }, { title: 'Cover', page: 0, depth: 0 }]);
});
