import assert from 'node:assert/strict';
import test from 'node:test';
import { readFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';
import { loadAdapter } from './node/arkts-adapter.mjs';

// Exercise the actual attachment reader. Only the native file, image and PDF APIs are doubled.
const state = globalThis.attachmentTest = {
  OpenMode: { READ_ONLY: 1 },
  async open(uri) { this.closed = false; this.offset = 0; return { fd: 5, uri }; },
  async stat() { return { size: this.size ?? this.bytes.length }; },
  async read(fd, buffer, options) {
    const amount = Math.min(this.bytes.length - this.offset, options?.length ?? buffer.byteLength, this.chunk ?? Infinity);
    new Uint8Array(buffer).set(this.bytes.subarray(this.offset, this.offset + amount));
    this.offset += amount;
    return amount;
  },
  async copyFile(fd, path) {
    assert.equal(fd, 5);
    assert.match(path, /^cache\/assistant-[\da-f-]+\.pdf$/);
    this.temp = path;
  },
  accessSync(path) { return path === this.temp; },
  async unlink(path) { assert.equal(path, this.temp); this.temp = null; },
  async close() { this.closed = true; },
  ParseResult: { PARSE_SUCCESS: 0 },
  PdfDocument: class {
    loadDocument(path) {
      assert.equal(path, state.temp);
      state.released = [];
      return state.invalid ? 1 : 0;
    }
    getPageCount() { return state.pages.length; }
    getPage(i) {
      return { getTextContent() {
        const page = state.pages[i];
        if (page instanceof Error) throw page;
        return page;
      }, release() { state.released.push(i); } };
    }
    releaseDocument() { state.released.push('document'); }
  },
  PropertyKey: { ORIENTATION: 'Orientation' },
  createImageSource() {
    state.released = [];
    return {
      async getImageInfo() { return { size: { width: 3200, height: 1800 } }; },
      async getImageProperty(prop) {
        assert.equal(prop, 'Orientation');
        return state.exif || '1';
      },
      async createPixelMap(options) {
        assert.deepEqual(options.desiredSize, { width: 1600, height: 900 });
        assert.equal(options.editable, true);
        return {
          async rotate(angle) { state.released.push('rotate ' + angle); },
          async flip(x, y) { state.released.push('flip ' + x + ' ' + y); },
          async release() { state.released.push('pixels'); }
        };
      },
      async release() { state.released.push('source'); }
    };
  },
  createImagePacker() {
    return {
      async packToData(_, options) {
        assert.equal(options.format, 'image/jpeg');
        return state.jpeg.buffer;
      },
      async release() { state.released.push('packer'); }
    };
  }
};
globalThis.canIUse = name => name === 'SystemCapability.OfficeService.PDFService.Core';
const kits = {
  '@kit.CoreFileKit': 'export const fileIo = globalThis.attachmentTest;',
  '@kit.MediaKit': 'export const media = {};',
  '@kit.ImageKit': 'export const image = globalThis.attachmentTest;',
  '@kit.PDFKit': 'export const pdfService = globalThis.attachmentTest;',
  '@kit.ArkTS': 'export { util } from "' + new URL('./node/arkts-shim.mjs', import.meta.url).href + '"; export const xml = {};',
  '@inkcanvas/platform': 'export { readDocumentBuffer } from "' +
    new URL('../harmony/platform/src/main/ets/storage/DocumentIO.ts', import.meta.url).href + '"; export const coursewareFileName = x => x; export const uprightPhoto = globalThis.attachmentMedia.uprightPhoto;'
};
globalThis.attachmentMedia = await loadAdapter(
  new URL('../harmony/platform/src/main/ets/media/BoardMedia.ets', import.meta.url), kits);
const pages = new URL('../harmony/entry/src/main/ets/pages/', import.meta.url);
const { readAssistantFile, ASSISTANT_SUFFIXES } = await loadAdapter(new URL('AssistantFiles.ets', pages), kits);
const engine = readFileSync(new URL('../../resources/rawfile/courseware/office-attachments.js', pages), 'utf8');

test.beforeEach(() => {
  state.size = undefined;
  state.exif = '';
  state.bytes = new TextEncoder().encode('课堂 / 中英文\n');
  state.chunk = undefined;
  state.invalid = false;
});

test('reads complete UTF-8 across short reads and rejects premature EOF, binary and empty files', async () => {
  state.chunk = 2;
  assert.deepEqual(await readAssistantFile('课题.MD', 'cache'), { Name: '课题.MD', Text: '课堂 / 中英文\n' });
  assert.ok(state.closed);
  state.size = state.bytes.length + 1;
  await assert.rejects(readAssistantFile('notes.md', 'cache'), /attachmentIncomplete/);
  state.size = undefined;
  for (const bad of [Uint8Array.of(255), Uint8Array.of(65, 0, 1), new Uint8Array(), Uint8Array.of(32, 10)]) {
    state.bytes = bad;
    await assert.rejects(readAssistantFile('empty.txt', 'cache'));
    assert.ok(state.closed);
  }
});

test('rejects oversized or unsupported input before reading, always closes file handles', async () => {
  for (const [name, size] of [['a.json', 131073], ['a.pdf', 20 * 1024 * 1024 + 1], ['a.bin', 1]]) {
    state.size = size;
    await assert.rejects(readAssistantFile(name, 'cache'));
    assert.equal(state.offset, 0);
    assert.ok(state.closed);
  }
});

test('PDF extraction skips blank pages and cleans up all native objects on success and failure', async () => {
  state.pages = ['first', ' ', 'third'];
  const file = await readAssistantFile('class.pdf', 'cache');
  assert.equal(file.Text, 'modules.pdf.view.pageLabel\nfirst\nmodules.pdf.view.pageLabel\nthird');
  assert.deepEqual(state.released, [0, 1, 2, 'document']);
  assert.ok(state.closed && !state.temp);
  for (const [invalid, pages, released] of [
    [true, [], []], [false, Array(501), []], [false, ['  '], [0]],
    [false, ['first', new Error('Page failed')], [0, 1]], [false, ['A'.repeat(100001)], [0]]
  ]) {
    state.invalid = invalid;
    state.pages = pages;
    await assert.rejects(readAssistantFile('class.pdf', 'cache'));
    assert.deepEqual(state.released, [...released, 'document']);
    assert.ok(state.closed && !state.temp);
  }
});

test('images are downscaled, re-encoded and released even if compressed size exceeds the budget', async () => {
  state.jpeg = Uint8Array.of(1, 2, 3);
  assert.deepEqual(await readAssistantFile('photo.PNG', 'cache'), { Name: 'photo.PNG', Text: '', ImageBase64: 'AQID' });
  assert.deepEqual(state.released, ['packer', 'pixels', 'source']);
  state.jpeg = new Uint8Array(2 * 1024 * 1024 + 1);
  await assert.rejects(readAssistantFile('photo.png', 'cache'));
  assert.deepEqual(state.released, ['packer', 'pixels', 'source']);
  assert.ok(state.closed);
});

test('assistant photos and board photos share mirrored EXIF normalization before re-encoding', async () => {
  state.exif = 'right-bottom';
  state.jpeg = Uint8Array.of(1, 2, 3);
  await readAssistantFile('phone.jpg', 'cache');
  assert.deepEqual(state.released, ['flip true false', 'rotate 90', 'packer', 'pixels', 'source']);
});

test('all Office and slideshow extensions dispatch to the shared attachment reader', async () => {
  for (const kind of ['doc', 'docx', 'ppt', 'pptx', 'pps', 'ppsx', 'xlsx']) {
    const name = '课件.' + kind.toUpperCase();
    assert.ok(ASSISTANT_SUFFIXES.split(',').includes('.' + kind));
    const file = await readAssistantFile(name, 'cache', async (path, type) => {
      assert.equal(path, name);
      assert.equal(type, kind);
      return '课堂';
    });
    assert.equal(file.Text, '课堂');
    assert.ok(state.closed);
  }
  await assert.rejects(readAssistantFile('a.doc', 'cache', async () => ' '.repeat(40)));
  await assert.rejects(readAssistantFile('a.pptx', 'cache', async () => 'x'.repeat(100001)));
  assert.ok(state.closed);
});

test('XLSX retains gaps, boolean cells and inline runs while excluding phonetic guides', async () => {
  function add(parent, name, text = '') {
    const node = { localName: name, children: [], attributes: new Map(), textContent: text,
      getAttribute(name) { return this.attributes.get(name) ?? null; } };
    parent?.children.push(node);
    return node;
  }
  function cell(row, address, type, value) {
    const node = add(row, 'c');
    node.attributes.set('r', address);
    node.attributes.set('t', type);
    if (value !== undefined) add(node, 'v', value);
    return node;
  }
  const book = add(null, 'workbook');
  const sheet = add(add(book, 'sheets'), 'sheet');
  sheet.attributes.set('r:id', 'page1');
  const shared = add(null, 'sst');
  add(add(shared, 'si'), 't', '第一列');
  const page = add(null, 'worksheet');
  const row = add(add(page, 'sheetData'), 'row');
  const window = {};
  const officeContent = {
    read: async (_, key) => ({ documentElement: key === 'xl/workbook.xml' ? book :
      key === 'xl/sharedStrings.xml' ? shared : page }),
    relations: async () => new Map([['page1', { target: 'sheet.xml', type: '/worksheet' }]])
  };
  runInNewContext(engine, { window, officeContent });
  const extract = () => window.officeAttachmentText({}, 'xlsx', () => true);
  cell(row, 'A2', 's', '0');
  const inline = add(cell(row, 'C2', 'inlineStr'), 'is');
  add(add(inline, 'r'), 't', '课');
  add(add(inline, 'rPh'), 't', 'kè');
  add(add(inline, 'r'), 't', '题');
  cell(row, 'D2', 'b', '1');
  cell(row, 'E2', 'n', '3.5');
  assert.equal(await extract(), '第一列\t\t课题\tTRUE\t3.5');
  const title = shared.children.pop();
  await assert.rejects(extract());
  shared.children.push(title);
  cell(row, 'XFE2', 'n', '1');
  await assert.rejects(extract());
});
