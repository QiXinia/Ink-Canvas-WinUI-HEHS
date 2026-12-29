import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import test from 'node:test';
import { createContext, runInContext } from 'node:vm';
import { loadAdapter } from './node/arkts-adapter.mjs';

const pages = new URL('../harmony/entry/src/main/ets/pages/', import.meta.url);
const origin = 'https://board-pdf.inkcanvas.invalid/';
const reader = 'https://pdf.inkcanvas.invalid/';
const id = 'bdf9751d-27b6-4154-a217-597e925a5c6d';
const directory = '/app/files';
const path = `${directory}/courseware-${id}.pdf`;
const fileLength = 200 * 1024 * 1024;
const maxPage = 24 * 1024 * 1024;
const chunkSize = 196608;
const count = 2000;

const state = { handles: new Map(), reads: [], closed: [], opened: [] };
globalThis.harmonyBoardRangeFixture = state;
globalThis.$rawfile = name => name;
globalThis.WebResourceResponse = class {
  setResponseCode(code) { this.code = code; }
  setReasonMessage(reason) { this.reason = reason; }
  setResponseMimeType(type) { this.type = type; }
  setResponseEncoding(encoding) { this.encoding = encoding; }
  setResponseData(data) { this.data = data; }
  setResponseHeader(headers) { this.headers = headers; }
  setResponseIsReady(ready) { this.ready = ready; }
};
const kits = {
  '@kit.ArkWeb': `export const webview = { WebviewController: class {
    constructor() { this.execute = globalThis.harmonyBoardRangeFixture.execute; }
    runJavaScript(script) { return this.execute(script); }
  } };`,
  '@kit.CoreFileKit': `const state = globalThis.harmonyBoardRangeFixture;
    export const fileIo = {
      OpenMode: { READ_ONLY: 'r' }, WhenceType: { SEEK_SET: 'absolute' },
      lstatSync(path) {
        if (path !== state.path) throw Error('Invalid file');
        return { isFile: () => !state.symlink, ino: 11, size: state.length };
      },
      openSync(path, mode) {
        if (mode !== 'r') throw Error('Unexpected write');
        const file = { fd: state.opened.length + 1, position: 0 };
        state.opened.push(path);
        state.handles.set(file.fd, file);
        return file;
      },
      statSync(fd) { return { isFile: () => state.handles.has(fd), ino: state.changed ? 12 : 11, size: state.length }; },
      closeSync(file) {
        if (!state.handles.delete(file.fd)) throw Error('Already closed');
        state.closed.push(file.fd);
      },
      lseek(fd, position, mode) {
        if (mode !== 'absolute') throw Error('Unexpected seek');
        state.handles.get(fd).position = position;
        return position;
      },
      readSync(fd, destination) {
        const file = state.handles.get(fd);
        const length = Math.min(destination.byteLength, state.length - file.position, state.partial ?? Number.MAX_SAFE_INTEGER);
        state.reads.push([file.position, length]);
        const bytes = new Uint8Array(destination);
        if (state.fileContent) bytes.set(state.fileContent.subarray(file.position, file.position + length));
        else for (let index = 0; index < length; index++) bytes[index] = (file.position + index) % 251;
        file.position += length;
        return length;
      }
    };`,
  '@kit.ImageKit': 'export const image = {};',
  '@inkcanvas/platform': 'export const PdfOpenResult = {}; export class PdfPageSource {}'
};
const { BoardPdfRangeBridge, BOARD_PDF_URL } = await loadAdapter(new URL('BoardPdfRangeBridge.ets', pages), kits);
const { pdfReaderResource } = await loadAdapter(new URL('LocalPdfSource.ets', pages), kits);
const { PdfLocalRanges } = await loadAdapter(new URL('PdfLocalRanges.ets', pages), kits);

function session() {
  Object.assign(state, { path, length: fileLength, changed: false, symlink: false, partial: undefined,
    fileContent: undefined, opened: [], reads: [], closed: [], handles: new Map() });
  const calls = [];
  const clears = [];
  const chunks = [];
  const pdf = Buffer.alloc(chunkSize * 2 + 17, 59);
  pdf.write('%PDF-1.7\n');
  const replies = {
    active: true,
    open: { status: 'opened', count },
    page: { size: pdf.length },
    chunk: (offset, length) => pdf.subarray(offset, offset + length).toString('base64'),
    script: undefined
  };
  let serial = 0;
  let response;
  const sandbox = createContext({
    pdfReader: {
      start(command, document, args) {
        calls.push({ command, document, args: JSON.parse(JSON.stringify(args)) });
        response = command === 'openBoardRange' ? replies.open : command === 'boardPage' ? replies.page : true;
        return ++serial;
      },
      status(handle) { return handle === serial && response !== undefined ? 'ok' : 'error'; },
      take(handle, offset, length) {
        return handle === serial && response !== undefined ? JSON.stringify(response).slice(offset, offset + length) : '';
      },
      takeBytes(handle, offset, length) {
        chunks.push([offset, length]);
        return handle === serial && response !== undefined ? replies.chunk(offset, length) : '';
      },
      clear(handle) {
        clears.push(handle);
        if (handle === serial) response = undefined;
      }
    },
    pdfEditableInk: { buildBoardPage() {} }
  });
  sandbox.window = sandbox;
  state.execute = async script => {
    const injected = replies.script?.(script);
    return injected === undefined ? JSON.stringify(runInContext(script, sandbox)) ?? 'null' : injected;
  };
  const bridge = new BoardPdfRangeBridge();
  const open = (selection = [0, 1999], expected = count, length = fileLength, file = path) =>
    bridge.open(file, directory, selection, expected, length, () => replies.active);
  return { bridge, open, replies, calls, clears, chunks, pdf };
}

test('Harmony board PDF Web serves only its shell, shared worker files and its own bounded document ranges', async () => {
  const fixture = session();
  const { bridge, open, calls } = fixture;
  assert.equal(BOARD_PDF_URL, origin + 'board.html');
  assert.equal(bridge.resource(BOARD_PDF_URL, 'GET', true).data, 'pdf-fallback/board.html');
  for (const name of ['pdf-lib.min.js', 'pdf-editable-ink.js']) {
    const loaded = bridge.resource(origin + name, 'GET', false);
    assert.equal(loaded.data, 'courseware/' + name);
    assert.equal(loaded.type, 'text/javascript');
    assert.equal(pdfReaderResource(reader + name).code, 404);
  }
  assert.equal(pdfReaderResource(reader + 'reader.html').code, 200);
  assert.equal(pdfReaderResource(reader + 'board.html').code, 404);
  assert.equal(pdfReaderResource(BOARD_PDF_URL).code, 404);
  for (const name of ['reader.js', 'range-source.js', 'pdfjs/pdf.worker.min.mjs', 'pdfjs/wasm/qcms_bg.wasm']) {
    assert.equal(bridge.resource(origin + name, 'GET', false).data, 'pdf-fallback/' + name);
    assert.equal(bridge.resource(origin + name, 'GET', true).code, 404);
    assert.equal(bridge.resource(origin + name, 'POST', false).code, 404);
  }
  for (const name of ['board.html', 'reader.html', 'pdf-lib.min.js?x=1', '%70df-lib.min.js', '../courseware/pdf-lib.min.js',
    'pdfjs/../reader.js', 'pdfjs/x/async.js', 'renderer.js', 'limits.js#x', 'pdf-fallback/reader.js']) {
    assert.equal(bridge.resource(origin + name, 'GET', false).code, 404, name);
  }
  assert.equal(bridge.resource('https://somewhere.invalid/board.html', 'GET', true).code, 404);
  assert.equal(await open(), true);
  const { document, args } = calls[0];
  assert.deepEqual(args, { id: document, length: fileLength, indices: [0, 1999] });
  const route = origin + 'source/' + document + '/';
  const tail = bridge.resource(route + (fileLength - 2) + '/2', 'GET', false);
  assert.equal(tail.code, 200);
  assert.deepEqual([...new Uint8Array(tail.data)], [(fileLength - 2) % 251, (fileLength - 1) % 251]);
  state.partial = 3;
  assert.equal(bridge.resource(route + '16/8', 'GET', false).data.byteLength, 8);
  assert.deepEqual(state.reads, [[fileLength - 2, 2], [16, 3], [19, 3], [22, 2]]);
  for (const [suffix, code] of [['0/524289', 416], [`${fileLength}/1`, 416], ['00/1', 404], ['0/1?x=1', 404], ['-1/1', 404]]) {
    assert.equal(bridge.resource(route + suffix, 'GET', false).code, code);
  }
  assert.equal(bridge.resource(route + '0/1', 'POST', false).code, 404);
  assert.equal(bridge.resource(route + '0/1', 'GET', true).code, 404);
  assert.equal(bridge.resource(origin + `source/${id}/0/1`, 'GET', false).code, 404);
  assert.equal(bridge.resource(reader + `source/${document}/0/1`, 'GET', false).code, 404);
  assert.equal(new PdfLocalRanges().resource(route + '0/1'), null);
  bridge.close();
  bridge.close();
  assert.equal(bridge.resource(route + '0/1', 'GET', false).code, 404);
  assert.equal(state.handles.size, 0);
  assert.deepEqual(state.closed, [1]);
  assert.deepEqual(calls.at(-1), { command: 'close', document, args: null });
});

test('Harmony board PDF rejects invalid selection, redirected files and unauthorized or inconsistent opens', async () => {
  const { bridge, open, replies, calls } = session();
  for (const invalid of [[], [0, 0], [-1], [2000], [1.2], [Infinity]]) assert.equal(await open(invalid), false);
  assert.equal(await open([0], count + 1), false);
  assert.equal(await open([0], count, 216 * 1024 * 1024 + 1), false);
  assert.equal(await open([0], count, fileLength, directory + '/outside.pdf'), false);
  assert.equal(state.opened.length, 0);
  state.symlink = true;
  assert.equal(await open(), false);
  assert.equal(state.opened.length, 0);
  state.symlink = false;
  state.changed = true;
  assert.equal(await open(), false);
  state.changed = false;
  assert.equal(await open([0], count, fileLength - 1), false);
  assert.ok(!calls.some(call => call.command === 'openBoardRange'));
  for (const reply of [{ status: 'password' }, { status: 'restricted' }, { status: 'opened', count: '2000' },
    { status: 'opened', count: 1999 }, { status: 'opened', count, padding: 'x'.repeat(512) }, null]) {
    replies.open = reply;
    assert.equal(await open(), false);
    assert.equal(await bridge.page(0, 0, maxPage), null);
    assert.equal(state.handles.size, 0);
    const opened = calls.findLast(call => call.command === 'openBoardRange');
    assert.equal(bridge.resource(origin + `source/${opened.document}/0/8`, 'GET', false).code, 404);
  }
  assert.equal(state.opened.length, state.closed.length);
});

test('Harmony board PDF authorizes one page per request and transfers only its complete bounded chunks', async () => {
  const { bridge, open, replies, calls, clears, chunks, pdf } = session();
  try {
    assert.equal(await open(), true);
    for (const options of [[5, 0, maxPage], [0, 4, maxPage], [0, 1.5, maxPage], [0, 0, maxPage + 1], [0, 0, 0]]) {
      assert.equal(await bridge.page(...options), null);
    }
    assert.ok(!calls.some(call => call.command === 'boardPage'));
    for (const size of [0, -1, null, true, '9', 100000000, 8.5]) {
      replies.page = { size };
      assert.equal(await bridge.page(0, 0, maxPage), null);
    }
    replies.page = { size: pdf.length };
    assert.equal(await bridge.page(0, 0, pdf.length - 1), null);
    const first = await bridge.page(1999, 3, maxPage);
    assert.deepEqual(calls.at(-1).args, { index: 1999, turns: 3, limit: maxPage });
    assert.equal(await bridge.page(0, 1, maxPage), null);
    assert.equal(await bridge.take({ size: first.size }), null);
    bridge.release(first);
    assert.equal(await bridge.take(first), null);
    assert.deepEqual(chunks, [], 'a valid native payload skips the range transfer');
    const handle = await bridge.page(0, 1, maxPage);
    assert.deepEqual(await bridge.take(handle), new Uint8Array(pdf));
    assert.deepEqual(chunks, [[0, chunkSize], [chunkSize, chunkSize], [chunkSize * 2, 17]]);
    assert.ok(clears.at(-1) > 0);
    assert.equal(await bridge.take(handle), null);
    for (const damaged of ['garbage', '!'.repeat(Math.ceil(chunkSize / 3) * 4), 'A'.repeat(Math.ceil(chunkSize / 3) * 4 - 2) + '==']) {
      replies.chunk = () => damaged;
      assert.equal(await bridge.take(await bridge.page(0, 0, maxPage)), null);
    }
  } finally {
    bridge.close();
  }
});

test('Harmony board PDF close revokes ranges immediately and discards late Web replies', async () => {
  for (const stage of ['open', 'page', 'take']) {
    const { bridge, open, calls, replies } = session();
    try {
      if (stage !== 'open') assert.equal(await open(), true);
      const seen = Promise.withResolvers();
      const delayed = Promise.withResolvers();
      const inject = matcher => { replies.script = script => {
        if (!matcher(script)) return undefined;
        seen.resolve();
        return delayed.promise;
      }; };
      let work;
      if (stage === 'take') {
        const page = await bridge.page(0, 0, maxPage);
        inject(script => script.startsWith('pdfReader.takeBytes'));
        work = bridge.take(page);
      } else {
        inject(script => script.startsWith('pdfReader.status'));
        work = stage === 'open' ? open() : bridge.page(0, 0, maxPage);
      }
      await seen.promise;
      const token = calls[0].document;
      assert.equal(bridge.resource(origin + `source/${token}/0/8`, 'GET', false).code, 200);
      replies.active = false;
      assert.equal(bridge.resource(origin + `source/${token}/0/8`, 'GET', false).code, 404);
      bridge.close();
      assert.equal(bridge.resource(origin + `source/${token}/0/8`, 'GET', false).code, 404);
      assert.equal(state.handles.size, 0);
      delayed.resolve('"ok"');
      assert.equal(await work, stage === 'open' ? false : null);
      replies.active = true;
      replies.script = undefined;
      assert.equal(await open([1999]), true);
      assert.notEqual(calls.at(-1).document, token);
      assert.equal(await bridge.page(0, 0, maxPage), null);
    } finally {
      bridge.close();
    }
  }
});

test('Harmony production bridge with its bundled PDF.js rejects unsafe original pages before any bytes cross', async () => {
  const assets = '../harmony/entry/src/main/resources/rawfile/';
  const require = createRequire(import.meta.url);
  const saved = Object.fromEntries(['PDFLib', 'pdfEditableInk', 'pdfReader', 'window', 'location', 'DOMMatrix', 'ImageData', 'Path2D', 'fetch']
    .map(name => [name, globalThis[name]]));
  globalThis.PDFLib = require(assets + 'courseware/pdf-lib.min.js');
  globalThis.window = globalThis;
  globalThis.location = new URL(BOARD_PDF_URL);
  // This vector-only test does not render canvases or use browser geometry classes.
  globalThis.DOMMatrix = class {};
  globalThis.ImageData = class {};
  globalThis.Path2D = class {};
  require(assets + 'courseware/pdf-editable-ink.js');
  const raw = new URL(assets + 'pdf-fallback/', import.meta.url);
  try {
    const { GlobalWorkerOptions } = await import(new URL('pdfjs/pdf.min.mjs', raw).href);
    await import(new URL('reader.js', raw).href);
    GlobalWorkerOptions.workerSrc = new URL('pdfjs/pdf.worker.min.mjs', raw).href;
    const browser = createContext({ pdfReader: globalThis.pdfReader, pdfEditableInk: globalThis.pdfEditableInk });
    browser.window = browser;
    const { PDFDocument, PDFString, PDFHexString, PDFName, degrees } = globalThis.PDFLib;
    const key = name => PDFName.of(name);
    const cases = new Map([
      ['ordinary', () => {}],
      ...['CropBox', 'BleedBox', 'TrimBox', 'ArtBox'].map(name => [name,
        (doc, page) => page.set(key(name), doc.context.obj([10, 0, 540, 660]))]),
      ['annotation', (doc, page) => page.set(key('Annots'), doc.context.obj([doc.context.register(doc.context.obj({
        Type: 'Annot', Subtype: 'Text', Rect: [50, 0, 60, 10], Contents: PDFString.of('Synthetic annotation')
      }))]))],
      ['action', (doc, page) => page.set(key('AA'), doc.context.obj({ O: { S: 'Named', N: 'NextPage' } }))],
      ['optional document layers', doc => doc.catalog.set(key('OCProperties'), doc.context.obj({ OCGs: [] }))],
      ['optional page resources', (doc, page) => page.Resources().set(key('Properties'),
        doc.context.obj({ Layer: { Type: 'OCG' } }))],
      ['signed', doc => {
        const signature = doc.context.register(doc.context.obj({ Type: 'Sig', Filter: 'Adobe.PPKLite',
          SubFilter: 'adbe.pkcs7.detached', ByteRange: [0, 12, 14, 16], Contents: PDFHexString.of('001234') }));
        const field = doc.context.register(doc.context.obj({ FT: 'Sig', T: PDFString.of('Signature1'), V: signature }));
        doc.catalog.set(key('AcroForm'), doc.context.obj({ SigFlags: 3, Fields: [field] }));
        doc.catalog.set(key('Perms'), doc.context.obj({ DocMDP: signature }));
      }]
    ]);
    for (const [label, change] of cases) {
      const document = await PDFDocument.create();
      const excluded = document.addPage();
      excluded.node.set(key('Contents'), document.context.register(document.context.stream('% excluded marker\n')));
      const requested = document.addPage([540, 660]);
      requested.setRotation(degrees(90));
      requested.drawText('Authorized vector page', { x: 52, y: 452, size: 28 });
      change(document, requested.node);
      session();
      state.fileContent = await document.save({ updateFieldAppearances: false });
      state.length = state.fileContent.length;
      state.execute = async script => JSON.stringify(runInContext(script, browser)) ?? 'null';
      const bridge = new BoardPdfRangeBridge();
      globalThis.fetch = async (url, init) => {
        const reply = bridge.resource(url.href, init.method ?? 'GET', false);
        return new Response(reply.data, { status: reply.code });
      };
      try {
        assert.equal(await bridge.open(path, directory, [1], 2, state.length, () => true), label !== 'signed', label);
        assert.equal(await bridge.page(0, 0, maxPage), null, label);
        const result = await bridge.page(1, 1, maxPage);
        if (label === 'ordinary') {
          const bytes = await bridge.take(result);
          assert.ok((await globalThis.pdfEditableInk.validateBoardPage(bytes)).ok);
          assert.ok(!Buffer.from(bytes).includes('excluded marker'));
          const page = await PDFDocument.load(bytes, { updateMetadata: false });
          assert.equal(page.getPageCount(), 1);
          assert.equal(page.getPage(0).getRotation().angle, 180);
        } else {
          assert.equal(result, null, label);
        }
      } finally {
        bridge.close();
      }
      assert.equal(state.handles.size, 0, label);
      assert.ok(state.reads.every(([, length]) => length <= 512 * 1024), label);
    }
  } finally {
    for (const [name, value] of Object.entries(saved)) {
      if (value === undefined) delete globalThis[name];
      else globalThis[name] = value;
    }
  }
});

test('Harmony production mounts the board-only PDF shell only inside large PDF import', () => {
  const index = readFileSync(new URL('Index.ets', pages), 'utf8');
  assert.match(index, /if \(this\.boardPdfRangeMounted\) \{\s+Web\(\{ src: BOARD_PDF_URL/);
  assert.match(index, /if \(size > MAX_DOCUMENT\)[\s\S]*?this\.boardPdfRangeBridge\.open\(/);
  assert.match(index, /event\.request\.getRequestMethod\(\), event\.request\.isMainFrame\(\)/);
  assert.match(index, /this\.boardPdfRangeBridge\.page\(page, 0, limit\)/);
  assert.match(index, /private cancelPdfImport\(\)[\s\S]*?this\.boardPdfRangeBridge\.close\(\)/);
  assert.match(index, /private async releaseBoardPdfBridge\(\)[\s\S]*?this\.boardPdfRangeBridge\.close\(\)/);
});
