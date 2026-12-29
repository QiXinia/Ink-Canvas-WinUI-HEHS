import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import test from 'node:test';

const require = createRequire(import.meta.url);
const base = '../harmony/entry/src/main/resources/rawfile/courseware/';
const pdf = globalThis.PDFLib = require(base + 'pdf-lib.min.js');
require(base + 'pdf-editable-ink.js');
const { PDFDocument, PDFName, PDFNumber } = pdf;
const { prepareBoardPages, takeBoardPage, validateBoardPage, reset } = globalThis.pdfEditableInk;
const key = value => PDFName.of(value);
const max = 24 * 1024 * 1024;
const encode = doc => doc.save({ updateFieldAppearances: false, useObjectStreams: false });
const decode = item => Buffer.from(item.base64, 'base64');

async function story(change = () => {}) {
  const doc = await PDFDocument.create();
  doc.setTitle('Title excluded from imported page');
  const other = doc.addPage();
  other.node.set(key('Contents'), doc.context.register(doc.context.stream('% unselected-page-secret\n')));
  const target = doc.addPage([540, 660]);
  target.setRotation(pdf.degrees(90));
  target.drawText('Ink Canvas', { x: 62, y: 490, size: 12 });
  target.drawLine({ start: { x: 5, y: 5 }, end: { x: 145, y: 245 }, thickness: .25 });
  change(doc, target.node);
  return doc.save({ useObjectStreams: true, updateFieldAppearances: false });
}

test('board import isolates only the selected page, retains vectors and composes rotation', async () => {
  const file = await story();
  assert.deepEqual(await prepareBoardPages(file, [1]), { ok: true, count: 2 });
  assert.equal((await takeBoardPage(0, max)).ok, false);
  assert.equal((await takeBoardPage(1, 1)).ok, false);
  for (const turns of [0, 1, 2, 3]) {
    const item = await takeBoardPage(1, max, turns);
    assert.ok(item.ok, item.reason);
    const data = decode(item);
    assert.equal(item.length, data.length);
    assert.ok((await validateBoardPage(data)).ok);
    assert.equal(data.includes('unselected-page-secret'), false);
    const copy = await PDFDocument.load(data, { updateMetadata: false });
    assert.equal(copy.getTitle(), undefined);
    assert.equal(copy.getPageCount(), 1);
    const page = copy.getPages()[0];
    assert.deepEqual(page.getSize(), { width: 540, height: 660 });
    assert.equal(page.getRotation().angle, (90 + 90 * turns) % 360);
    assert.ok(page.node.Resources().has(key('Font')));
    assert.doesNotMatch(data.toString('latin1'), /\/Subtype\s*\/Image/);
  }
});

test('board bridge is bounded, cancellable and does not reuse a previous document', async () => {
  const file = await story();
  for (const indices of [null, [], [-1], [1.5], [2], ['1'], Array(2001).fill(1)])
    assert.equal((await prepareBoardPages(file, indices)).ok, false);
  assert.ok((await prepareBoardPages(file, [1])).ok);
  for (const values of [[1, 0], [1, -1], [1, 1.5], [1, max, -1], [1, max, 4], [1, max, .5], ['1', max]])
    assert.equal((await takeBoardPage(...values)).ok, false);
  const work = takeBoardPage(1, max);
  reset();
  assert.equal((await work).ok, false);
  assert.equal((await takeBoardPage(1, max)).ok, false);
  const open = prepareBoardPages(file, [1]);
  reset();
  assert.equal((await open).ok, false);
  assert.equal((await takeBoardPage(1, max)).ok, false);
  for (const bytes of [null, new Uint8Array(), Buffer.from('not a document'), file])
    assert.equal((await validateBoardPage(bytes)).ok, false);
});

test('unsafe, restricted and cropped pages keep the independent preview only', async () => {
  for (const change of [
    (doc, node) => node.set(key('CropBox'), doc.context.obj([1, 0, 540, 660])),
    (doc, node) => node.set(key('TrimBox'), doc.context.obj([1, 0, 540, 660])),
    (doc, node) => node.set(key('Annots'), doc.context.obj([{ Type: 'Annot', Subtype: 'Text' }])),
    (doc, node) => node.set(key('AA'), doc.context.obj({})),
    (doc, node) => node.set(key('Rotate'), PDFNumber.of(45)),
    (doc, node) => node.set(key('UserUnit'), PDFNumber.of(0)),
    (doc, node) => node.set(key('Resources'), doc.context.obj({ XObject: { X1: { JS: 'ignored' } } })),
    (doc, node) => node.set(key('Contents'), doc.context.register(doc.context.stream('q Q', { Filter: 'Crypt' }))),
    (doc, node) => node.set(key('Group'), doc.context.obj({ Type: 'Filespec' })),
  ]) {
    assert.ok((await prepareBoardPages(await story(change), [1])).ok);
    assert.equal((await takeBoardPage(1, max)).ok, false);
  }
  for (const keyName of ['Perms', 'OCProperties']) {
    const file = await story(doc => doc.catalog.set(key(keyName), doc.context.obj({})));
    assert.equal((await prepareBoardPages(file, [1])).ok, false);
  }
});

test('external ICINK attachments must themselves be passive and have no hidden objects', async () => {
  assert.ok((await prepareBoardPages(await story(), [1])).ok);
  const data = decode(await takeBoardPage(1, max));
  for (const mutate of [
    doc => doc.catalog.set(key('OpenAction'), doc.context.obj({ S: 'URI' })),
    doc => doc.context.register(doc.context.stream('unselected hidden payload')),
    doc => doc.getPages()[0].node.set(key('Annots'), doc.context.obj([])),
    doc => doc.getPages()[0].node.set(key('Metadata'), doc.context.obj({})),
    doc => doc.addPage(),
    doc => doc.catalog.set(key('AcroForm'), doc.context.obj({})),
    doc => doc.catalog.set(key('Metadata'), doc.context.register(doc.context.stream(
      '<!DOCTYPE a><x:xmpmeta/>', { Type: 'Metadata', Subtype: 'XML' }))),
  ]) {
    const copy = await PDFDocument.load(data, { updateMetadata: false });
    mutate(copy);
    assert.equal((await validateBoardPage(await encode(copy))).ok, false);
  }
});
