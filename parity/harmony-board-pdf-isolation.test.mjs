import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import test from 'node:test';
import { runInNewContext } from 'node:vm';
import { VerifiedBoardPdf } from '@inkcanvas/core';
import { loadAdapter } from './node/arkts-adapter.mjs';

const path = new URL('../harmony/entry/src/main/ets/pages/BoardPdfRuntime.ets', import.meta.url);
const ark = new URL('./node/arkts-shim.mjs', import.meta.url).href;
const limit = 24 * 1024 * 1024;
const input = '/private/source-200mib.pdf';
const cache = '/private/cache';

test('Harmony isolates only the selected pages of a large PDF with one source open per batch', async t => {
  t.mock.timers.enable({ apis: ['setInterval'] });
  const state = {
    opens: [], copied: [], closed: [], files: new Map(), tasks: [], cancel: [],
    annotated: new Set(), cropped: new Set(), oversized: new Set(), blocked: false,
    failWrite: new Set(), encrypted: false, count: 2000
  };
  globalThis.harmonyPdfIsolationFixture = state;
  try {
    const { isolateBoardPdfPages } = await loadAdapter(path, {
      '@kit.ArkTS': `export { util } from '${ark}';
        const state = globalThis.harmonyPdfIsolationFixture;
        let running;
        class Task {
          constructor(entry, ...args) { this.entry = entry; this.args = args; this.canceled = false; }
          static isCanceled() { return running.canceled; }
        }
        export const taskpool = {
          Task,
          execute(task) {
            state.tasks.push(task);
            const invoke = () => {
              running = task;
              try { return task.entry(...task.args); }
              finally { running = undefined; }
            };
            return state.blocked ? new Promise(resolve => { task.complete = () => resolve(invoke()); }) : invoke();
          },
          cancel(task) { task.canceled = true; state.cancel.push(task); }
        };`,
      '@kit.CoreFileKit': `const state = globalThis.harmonyPdfIsolationFixture;
        export const fileIo = {
          statSync(path) { const value = state.files.get(path); return { size: value.size }; },
          async unlink(path) { state.files.delete(path); }
        };`,
      '@kit.PDFKit': `const state = globalThis.harmonyPdfIsolationFixture;
        export const pdfService = {
          ParseResult: { PARSE_SUCCESS: 0 },
          BoxType: { BOX_MEDIA: 0, BOX_CROP: 1, BOX_BLEED: 2, BOX_TRIM: 3, BOX_ART: 4 },
          PdfDocument: class {
            loadDocument(path) {
              state.opens.push(path);
              this.input = path;
              if (path === '${input}') return 0;
              this.pages = ['seed'];
              return state.files.has(path) ? 0 : -1;
            }
            isEncrypted() { return state.encrypted; }
            getPageCount() { return this.pages?.length ?? state.count; }
            getPage(index) {
              return {
                getAnnotations: () => state.annotated.has(index) ? ['original annotation'] : [],
                getBox: kind => ({ left: kind === 1 && state.cropped.has(index) ? 12 : 0, top: 200, right: 100, bottom: 0 }),
                release: () => state.closed.push(index)
              };
            }
            insertPageFromDocument(source, index, count, offset) {
              if (source.input !== '${input}' || count !== 1 || offset !== 0) throw Error('Unexpected source or range');
              state.copied.push(index);
              this.pages.unshift(index);
              return { release() {} };
            }
            deletePage(index, count) { this.pages.splice(index, count); }
            saveDocument(path) {
              const page = this.pages[0];
              state.files.set(path, { pages: this.pages.slice(), size: state.oversized.has(page) ? ${limit} + 1 : 300 });
              return !state.failWrite.has(page);
            }
            releaseDocument() { state.closed.push(this.input); }
          }
        };`,
      '@inkcanvas/platform': `export async function writeDocumentBytes(path, bytes) {
        globalThis.harmonyPdfIsolationFixture.files.set(path, { size: bytes.length });
      }`,
      '@kit.ImageKit': 'export const image = {};',
      '@kit.BasicServicesKit': 'export const systemDateTime = {};',
      '@kit.PerformanceAnalysisKit': 'export const hilog = {};',
      'BuildProfile': 'export const DEBUG = false;'
    });

    const firstAndLast = await isolateBoardPdfPages(input, [1999, 0], cache, limit, () => true);
    assert.deepEqual(state.opens.filter(value => value === input), [input]);
    assert.deepEqual(state.copied, [1999, 0]);
    assert.deepEqual(state.files.get(firstAndLast.file(1999)).pages, [1999]);
    assert.deepEqual(state.files.get(firstAndLast.file(0)).pages, [0]);
    assert.equal(firstAndLast.file(1), undefined);
    assert.equal(state.files.size, 2);
    assert.ok(state.closed.includes(1999) && state.closed.includes(0) && state.closed.includes(input));
    await firstAndLast.close();
    await firstAndLast.close();
    assert.equal(state.files.size, 0);

    state.annotated.add(15);
    state.cropped.add(20);
    state.oversized.add(21);
    state.failWrite.add(22);
    for (const page of [15, 20, 21, 22, 2000]) {
      const mixed = await isolateBoardPdfPages(input, [page, 19], cache, limit, () => true);
      assert.equal(mixed.file(page), undefined, 'the rejected page must keep the image-only path');
      assert.deepEqual(state.files.get(mixed.file(19)).pages, [19]);
      assert.equal(state.files.size, 1);
      await mixed.close();
    }
    assert.ok(!state.copied.includes(15) && !state.copied.includes(20) && !state.copied.includes(2000));

    state.encrypted = true;
    assert.equal(await isolateBoardPdfPages(input, [5], cache, limit, () => true), null);
    assert.ok(!state.copied.includes(5));
    assert.equal(state.files.size, 0);
    state.encrypted = false;
    const before = state.tasks.length;
    assert.equal(await isolateBoardPdfPages(input, [2, 2], cache, limit, () => true), null);
    assert.equal(await isolateBoardPdfPages(input, [1, 2, 3], cache, limit, () => true), null);
    assert.equal(await isolateBoardPdfPages(input, [1], cache, 7, () => true), null);
    assert.equal(await isolateBoardPdfPages(input, [1], cache, limit, () => false), null);
    assert.equal(state.tasks.length, before);

    state.blocked = true;
    let active = true;
    const pending = isolateBoardPdfPages(input, [77, 1777], cache, limit, () => active);
    await Promise.resolve();
    assert.equal(state.files.size, 1, 'the native task still needs its seed');
    active = false;
    t.mock.timers.tick(80);
    assert.equal(state.cancel.length, 1);
    assert.equal(state.files.size, 1, 'cleanup waits until the canceled native task actually settles');
    state.cancel[0].complete();
    assert.equal(await pending, null);
    assert.ok(!state.copied.includes(77) && !state.copied.includes(1777));
    assert.equal(state.files.size, 0);
  } finally {
    delete globalThis.harmonyPdfIsolationFixture;
  }
});

test('Harmony hands only isolated pages to the vector bridge and reports raster fallback after a successful insert', async () => {
  const index = readFileSync(new URL('../harmony/entry/src/main/ets/pages/Index.ets', import.meta.url), 'utf8').replaceAll('\r', '');
  const methods = ['prepareVectorBoardPages', 'vectorBoardPage', 'releaseBoardPdfBridge', 'importPdfPages']
    .map(name => {
      const start = index.search(new RegExp('^  private async ' + name + '\\(', 'm'));
      return index.slice(start, index.indexOf('\n  }', start) + 4);
    });
  const source = stripTypeScriptTypes('class Page {\n' + methods.join('\n') + '\n}', { mode: 'transform' });
  const candidate = new Uint8Array(Buffer.from('%PDF-1.4\n% sanitized single page fixture\n%%EOF\n'));
  const baseline = { ink: 'original editable strokes' };
  const selected = [1999, 17];
  const copy = '/private/cache/selected.pdf';
  for (const action of ['insert', 'cancel', 'readonly', 'password']) {
    const events = [];
    let closed = false;
    const page = runInNewContext(source + '\nnew Page()', {
      MAX_DOCUMENT: 48 * 1024 * 1024, MAX_PDF_DOCUMENT: 216 * 1024 * 1024,
      MAX_BOARD_PDF_BYTES: 200 * 1024 * 1024, MAX_BOARD_PDF_TRANSFER: limit, BOARD_PDF_ISOLATION_BATCH: 2,
      BoardDocument: { MAX_PAGES: 4 }, Uint8Array, VerifiedBoardPdf,
      fileIo: { stat: async () => ({ size: 200 * 1024 * 1024 }) },
      getContext: () => ({ cacheDir: cache }),
      async isolateBoardPdfPages(source, indices, dir, bytes, active) {
        events.push('native');
        assert.equal(source, input);
        assert.deepEqual(Array.from(indices), selected);
        assert.equal(dir, cache);
        assert.equal(bytes, limit);
        if (action === 'cancel') page.pdfImportCancelled = true;
        assert.equal(active(), action !== 'cancel');
        return { file: index => index === 1999 ? copy : undefined, async close() { closed = true; } };
      },
      pdfBoardTransform: () => ({}),
      pdfBoardPage: (document, _size, _xform, image, _title, _uuid, source) =>
        ({ document, Images: [{ image, PdfSource: source }] }),
      documentDataSha256: bytes => createHash('sha256').update(bytes).digest('hex'),
      t: (key, ...params) => [key, ...params],
      promptAction: { showToast: ({ message }) => events.push(message) },
      util: { Base64Helper: class { encodeToStringSync(bytes) { return Buffer.from(bytes).toString('base64'); } } },
      setTimeout: resolve => queueMicrotask(resolve)
    });
    Object.assign(page, {
      mode: 'courseware', coursewareKind: 'pdf', coursewareSourcePath: input, coursewareCount: 2000,
      pdfOrganizerImportOnly: true, openedPdfPassword: action === 'password' ? 'test-fixture' : '',
      pdfPageSizes: Array.from({ length: 2000 }, () => [300, 180]),
      pdfSource: { canCopy: action !== 'readonly', allowsRecovery: () => true },
      board: { PageCount: 1, insertPagesAfterCurrent(pages) {
        events.push('insert');
        assert.equal(pages.length, 2);
        assert.equal(pages[0].document, baseline);
        assert.equal(pages[1].document, baseline);
        assert.ok(pages[0].Images[0].image && pages[1].Images[0].image);
        assert.equal(Boolean(pages[0].Images[0].PdfSource), action === 'insert');
        assert.equal(pages[1].Images[0].PdfSource, undefined);
        return true;
      } },
      controller: { ActiveStroke: null, FlushTouchLift() {} },
      courseware: { pageDocument: () => baseline },
      isWord: () => false, isPresentation: () => false, autoSaveCourseware: () => false,
      boardArea: () => ({}), remainingBoardBytes: () => 100 * 1024 * 1024,
      collectBoardPdfSources: () => new Map(),
      renderBoardPdfImage: async () => Uint8Array.of(255, 216, 255, 217),
      exitCourseware: () => events.push('exit'), traceBoardPdfImport() {},
      boardPdfBridge: {
        async prepareBoardPdfPages(file, pages) {
          assert.equal(file, copy);
          assert.deepEqual(Array.from(pages), [0]);
          events.push('bridge');
          return true;
        },
        async takeBoardPdfPage(index, bytes) {
          assert.equal(index, 0);
          assert.equal(bytes, limit);
          return candidate;
        },
        async validateBoardPdfPage(bytes) { assert.equal(bytes, candidate); return true; },
        async discard() {}
      }
    });
    await page.importPdfPages(selected, []);
    if (action === 'insert') {
      assert.deepEqual(events, ['native', 'bridge', 'insert', 'exit', ['board.file.pdfImageFallback', 1]]);
      assert.equal(closed, true);
    } else if (action === 'cancel') {
      assert.deepEqual(events, ['native']);
      assert.equal(closed, true);
    } else if (action === 'readonly') {
      assert.deepEqual(events, [['modules.pdf.status.readOnly']]);
    } else {
      assert.deepEqual(events, ['insert', 'exit', ['board.file.pdfImageFallback', 2]]);
    }
  }
});
