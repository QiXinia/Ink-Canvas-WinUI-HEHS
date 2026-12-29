import assert from 'node:assert/strict';
import test from 'node:test';
import { BoardPdfTileRetries, boardPdfRetryKey, validBoardPdfTile } from '../harmony/entry/src/main/ets/pages/BoardPdfViewport.ts';
import { loadAdapter } from './node/arkts-adapter.mjs';

const crop = { left: 0, top: 0, right: 1, bottom: 1, width: 1024, height: 1024 };

test('Harmony PDF retry budgets are specific to the page, its crop and raster scale and expire', () => {
  const state = new BoardPdfTileRetries();
  const key = boardPdfRetryKey('first-image', 'pdf', crop);
  assert.equal(key, boardPdfRetryKey('first-image', 'pdf', { ...crop, width: 1010 }));
  state.failed(key, 0);
  assert.equal(state.delay(key, 349), 1);
  assert.equal(state.delay(key, 350), 0);
  state.failed(key, 350);
  assert.equal(state.delay(key, 1349), 1);
  state.failed(key, 1350);
  assert.equal(state.delay(key, 1351), Infinity);
  for (const distinct of [boardPdfRetryKey('duplicate-image', 'pdf', crop), boardPdfRetryKey('first-image', 'other', crop),
    boardPdfRetryKey('first-image', 'pdf', { ...crop, left: 0.25 }),
    boardPdfRetryKey('first-image', 'pdf', { ...crop, width: 1600, height: 1600 })]) {
    assert.notEqual(distinct, key);
    assert.equal(state.delay(distinct, 1351), 0);
  }
  assert.equal(state.delay(key, 16350), 0);
  state.failed(key, 16350);
  state.succeeded(key);
  assert.equal(state.delay(key, 16351), 0);
  state.failed(key, 16351);
  for (let i = 0; i < 64; i++) state.failed(`page-${i}`, 16352);
  assert.equal(state.delay(key, 16352), 0);
  state.clear();
  assert.equal(state.delay('page-63', 16352), 0);
});

test('Harmony PDF viewport demands reject scaled crops outside the edge and pixel budgets', () => {
  assert.equal(validBoardPdfTile(crop), true);
  assert.equal(validBoardPdfTile({ ...crop, width: 2048, height: 2048 }), true);
  for (const invalid of [{ width: 2049, height: 2048 }, { width: 3073, height: 2 }, { left: -0.01 },
    { right: 1.01 }, { top: NaN }, { width: 240.5 }, { height: Infinity }, { left: 0.99999 }]) {
    assert.equal(validBoardPdfTile({ ...crop, ...invalid }), false);
  }
});

const adapter = new URL('../harmony/entry/src/main/ets/pages/BoardPdfRuntime.ets', import.meta.url);
const core = new URL('./node/core-shim.ts', import.meta.url).href;

test('Harmony renders a healthy PDF while failed and timed-out tiles retain preview, releases late pixels and cancels on page exit', async context => {
  context.mock.timers.enable({ apis: ['setTimeout'] });
  const state = { now: 0, tasks: [], canceled: [], unlinked: [], stages: [], renderPlan: [] };
  globalThis.harmonyPdfRetryFixture = state;
  try {
    const { BoardPdfTileCache } = await loadAdapter(adapter, {
      '@inkcanvas/core': `export * from '${core}';`,
      '@inkcanvas/platform': 'export const writeDocumentBytes = () => {};',
      '@kit.ArkTS': `const state = globalThis.harmonyPdfRetryFixture;
        class Task {
          constructor(_entry, path, buffer, ...crop) { this.path = path; this.buffer = buffer; this.crop = crop; }
          setTransferList(parts) { this.parts = parts; }
        }
        export const util = { generateRandomUUID: () => String(state.tasks.length + 1) };
        export const taskpool = { Task, cancel: task => state.canceled.push(task), execute(task) {
          assertOwned(task);
          state.tasks.push(task);
          return new Promise((resolve, reject) => Object.assign(task, { resolve, reject }));
        } };
        function assertOwned(task) {
          if (task.parts.length !== 1 || task.parts[0] !== task.buffer) throw Error('Expected a detached copy');
        }`,
      '@kit.CoreFileKit': 'export const fileIo = { unlink: async path => globalThis.harmonyPdfRetryFixture.unlinked.push(path) };',
      '@kit.PDFKit': 'export const pdfService = {};',
      '@kit.ImageKit': 'export const image = {};',
      '@kit.PerformanceAnalysisKit': `export const hilog = { info(_domain, _tag, _message, stage) {
        globalThis.harmonyPdfRetryFixture.stages.push(stage);
      } };`,
      '@kit.BasicServicesKit': 'export const systemDateTime = { TimeType: { ACTIVE: 0 }, getUptime: () => globalThis.harmonyPdfRetryFixture.now * 1e6 };',
      'BuildProfile': 'export const DEBUG = true;'
    });
    const cache = new BoardPdfTileCache();
    const source = { Sha256: 'shared', Bytes: new Uint8Array([1, 2, 3]) };
    const result = [];
    const draw = () => {
      cache.begin();
      result.splice(0, result.length, ...state.renderPlan.map(([id, demand]) => cache.tile(id, source, demand)));
      cache.end();
    };
    cache.initialize('/test-private', draw, () => true);
    async function advance(ms) {
      state.now += ms;
      context.mock.timers.tick(ms);
      for (let i = 0; i < 12; i++) await Promise.resolve();
    }
    function pixel(width = 1024, height = width) {
      return { released: 0, getImageInfoSync: () => ({ size: { width, height } }), async release() { this.released++; } };
    }

    state.renderPlan = [['failed', crop], ['copy-of-same-pdf', crop]];
    draw();
    await advance(140);
    state.tasks[0].resolve(null);
    await advance(0);
    await advance(140);
    const usable = pixel();
    state.tasks[1].resolve(usable);
    await advance(0);
    assert.equal(result[0], null);
    assert.equal(result[1]?.pixels, usable);

    await advance(210);
    await advance(140);
    state.tasks[2].resolve(null);
    await advance(0);
    await advance(1000);
    await advance(140);
    state.tasks[3].resolve(null);
    await advance(0);
    await advance(2000);
    assert.equal(state.tasks.length, 4);

    // The exhausted tile can still render after zooming to a different raster scale.
    const zoom = { ...crop, width: 1600, height: 1600 };
    state.renderPlan = [['failed', zoom], ['copy-of-same-pdf', crop], ['other-page', crop]];
    draw();
    await advance(140);
    assert.deepEqual(state.tasks[4].crop.slice(4, 6), [1600, 1600]);
    await advance(4000);
    assert.equal(state.canceled[0], state.tasks[4]);
    assert.ok(state.stages.includes('tile-timeout'));
    assert.ok(!state.unlinked.includes(state.tasks[4].path));
    await advance(140);
    const other = pixel();
    state.tasks[5].resolve(other);
    await advance(0);
    assert.equal(result[2]?.pixels, other);
    assert.equal(result[1]?.pixels, usable);
    const late = pixel(1600);
    state.tasks[4].resolve(late);
    await advance(0);
    await advance(1);
    assert.equal(late.released, 1);
    assert.ok(state.unlinked.includes(state.tasks[4].path));
    assert.equal(result[0], null);

    state.renderPlan = [['before-exit', crop]];
    draw();
    await advance(140);
    state.renderPlan = [];
    cache.reset();
    assert.equal(state.canceled.at(-1), state.tasks[6]);
    const afterExit = pixel();
    state.tasks[6].resolve(afterExit);
    await advance(0);
    await advance(1);
    assert.equal(afterExit.released, 1);
    assert.equal(usable.released, 1);
    assert.equal(other.released, 1);
    assert.deepEqual([...source.Bytes], [1, 2, 3]);

    state.renderPlan = [['stuck-first', crop]];
    draw();
    await advance(140);
    await advance(4000);
    state.renderPlan = [['stuck-second', crop]];
    draw();
    await advance(140);
    await advance(4000);
    state.renderPlan = [['next-visible', crop]];
    draw();
    await advance(2000);
    assert.equal(state.tasks.length, 9);
    assert.equal(state.canceled.at(-1), state.tasks[8]);
    state.tasks[7].resolve(null);
    await advance(0);
    await advance(140);
    const nextVisible = pixel();
    state.tasks[9].resolve(nextVisible);
    await advance(0);
    assert.equal(result[0]?.pixels, nextVisible);
    state.tasks[8].resolve(null);
    await advance(0);
    state.renderPlan = [];
    cache.reset();
    await advance(1);
    assert.equal(nextVisible.released, 1);

    let hasNative = false;
    let supportedByWeb = true;
    let webResets = 0;
    const web = [];
    const fallback = {
      canRender: () => supportedByWeb,
      render(pdf, tile) {
        assert.equal(pdf, source);
        return new Promise(resolve => web.push({ tile, resolve }));
      },
      reset() { webResets++; }
    };
    cache.initialize('/test-private', draw, () => true, () => hasNative, fallback);
    state.renderPlan = [['without-kit', crop]];
    draw();
    await advance(140);
    assert.equal(state.tasks.length, 10);
    assert.equal(web.length, 1);
    const webOnly = pixel();
    web[0].resolve(webOnly);
    await advance(0);
    assert.equal(result[0]?.pixels, webOnly);

    hasNative = true;
    state.renderPlan = [['native-ok', crop]];
    draw();
    await advance(140);
    const nativeOnly = pixel();
    state.tasks[10].resolve(nativeOnly);
    await advance(0);
    assert.equal(web.length, 1);
    assert.equal(result[0]?.pixels, nativeOnly);

    state.renderPlan = [['bad-native-size', crop]];
    draw();
    await advance(140);
    const badNative = pixel(64, 100);
    state.tasks[11].resolve(badNative);
    await advance(1);
    assert.equal(web.length, 2);
    const recovered = pixel();
    web[1].resolve(recovered);
    await advance(1);
    assert.equal(result[0]?.pixels, recovered);
    assert.equal(badNative.released, 1);

    state.renderPlan = [['more-zoom', zoom]];
    draw();
    await advance(140);
    assert.equal(state.tasks.length, 12, 'the same failing native source cools down while Web renders new zoom');
    assert.equal(web.length, 3);
    state.renderPlan = [['more-zoom', { ...zoom, left: .25 }]];
    draw();
    assert.equal(webResets, 1);
    const staleZoom = pixel(1600);
    web[2].resolve(staleZoom);
    await advance(1);
    await advance(140);
    assert.equal(web[3].tile.left, .25);
    assert.equal(result[0], null);
    assert.equal(staleZoom.released, 1);
    const currentZoom = pixel(1600);
    web[3].resolve(currentZoom);
    await advance(1);
    assert.equal(result[0]?.pixels, currentZoom);

    state.renderPlan = [];
    cache.reset();
    draw();
    await advance(1);
    assert.equal(currentZoom.released, 1);
    await advance(15000);
    state.renderPlan = [['native-timeout', crop]];
    draw();
    await advance(140);
    await advance(4000);
    assert.equal(web.length, 5, 'a hung native task does not block the Web tile');
    const beforePageFlip = pixel();
    web[4].resolve(beforePageFlip);
    await advance(0);
    assert.equal(result[0]?.pixels, beforePageFlip);
    const hungNative = pixel();
    state.tasks[12].resolve(hungNative);
    await advance(1);
    await advance(1);
    assert.equal(hungNative.released, 1);
    assert.equal(result[0]?.pixels, beforePageFlip, 'a late native tile cannot displace the accepted Web tile');
    assert.ok(state.stages.includes('tile-web-requested') && state.stages.includes('tile-web-returned'));
    cache.reset();
    await advance(1);
    assert.equal(beforePageFlip.released, 1);

    hasNative = false;
    state.renderPlan = [['strict-source-error', crop]];
    draw();
    await advance(140);
    assert.equal(web.length, 6);
    supportedByWeb = false;
    web[5].resolve(null);
    await advance(0);
    await advance(20000);
    state.renderPlan = [['strict-source-error', zoom]];
    draw();
    await advance(2000);
    assert.equal(result[0], null);
    assert.equal(web.length, 6, 'a deterministic Web failure leaves the preview without restarting the renderer');
    hasNative = true;
    draw();
    await advance(140);
    const validNative = pixel(1600);
    state.tasks[13].resolve(validNative);
    await advance(0);
    assert.equal(result[0]?.pixels, validNative, 'a PDF.js resource limit does not disable a valid native tile');
    cache.reset();
    await advance(1);
    assert.equal(validNative.released, 1);
  } finally { delete globalThis.harmonyPdfRetryFixture; }
});
