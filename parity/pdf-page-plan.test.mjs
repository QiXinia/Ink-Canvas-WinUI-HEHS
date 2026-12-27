import test from 'node:test';
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { writeFileSync } from 'node:fs';
import { deflateSync } from 'node:zlib';
import { InkPoint, InkColor, InkStroke, StrokeAttributes } from '@inkcanvas/core';
import { pdfPlanArguments, writePdfPlanRecords } from '../harmony/entry/src/main/ets/pages/PdfPlanOutput.ts';
import { restorePdfPages } from '../harmony/entry/src/main/ets/pages/PdfEditableInk.ts';

const require = createRequire(import.meta.url);
const assets = '../harmony/entry/src/main/resources/rawfile/courseware/';
const pdf = globalThis.PDFLib = require(assets + 'pdf-lib.min.js');
require(assets + 'pdf-editable-ink.js');
const { preparePlan, stamp } = globalThis.pdfEditableInk;
const { PDFDocument, PDFName, PDFHexString } = pdf;
const name = key => PDFName.of(key);
const title = text => PDFHexString.fromText(text);
const emptyInk = Buffer.from('[]');
const removedMarker = 'deleted-page-private-content';
const save = doc => doc.save({ useObjectStreams: true, updateFieldAppearances: false });

async function source() {
  const doc = await PDFDocument.create();
  const { context, catalog } = doc;
  const pages = [0, 1, 2, 3].map(i => {
    const page = doc.addPage([350 + i, 480 + i]);
    page.drawText('Position ' + (i + 1), { x: 62, y: 310 + i, size: 17 });
    return page;
  });
  const [first, removed, formPage, last] = pages;
  removed.node.set(name('Contents'), context.register(context.stream('q\n% ' + removedMarker + '\nQ\n')));
  const field = doc.getForm().createTextField('teacher');
  field.setText('Teacher A');
  field.addToPage(formPage, { x: 40, y: 90, width: 170, height: 24 });
  first.node.addAnnot(context.register(context.obj({
    Type: 'Annot', Subtype: 'Link', Rect: [60, 307, 150, 330], Dest: [formPage.ref, 'Fit']
  })));
  const outline = context.obj({ Type: 'Outlines', Count: 1 });
  const parent = context.register(outline);
  const item = context.register(context.obj({ Parent: parent, Title: title('Final slide'), Dest: [last.ref, 'Fit'] }));
  outline.set(name('First'), item);
  outline.set(name('Last'), item);
  catalog.set(name('Outlines'), parent);
  // A nested page tree with inherited resources and rotation must survive flattening.
  const root = catalog.Pages();
  const branch = context.obj({
    Type: 'Pages', Parent: catalog.get(name('Pages')), Count: 1, Kids: [first.ref],
    CropBox: [10, 20, 330, 460], MediaBox: [0, 0, 350, 480], Rotate: 90,
    Resources: first.node.get(name('Resources'))
  });
  const branchRef = context.register(branch);
  root.Kids().set(0, branchRef);
  first.node.setParent(branchRef);
  for (const key of pdf.PDFPageLeaf.InheritableEntries) first.node.delete(name(key));
  const labelParts = [
    context.register(context.obj({ Nums: [0, { S: 'r', P: title('Pre ') }] })),
    context.register(context.obj({ Nums: [2, { S: 'D', St: 7, P: title('Unit ') }] }))
  ];
  catalog.set(name('PageLabels'), context.obj({ Kids: labelParts }));
  return doc;
}

test('reorder, delete and rotate while retaining page references, inherited geometry, forms, labels and links', async () => {
  const original = await save(await source());
  const saved = original.slice();
  const order = [2, 1, 0, 0, 1, 0, 3, 3, 0];
  assert.deepEqual(await preparePlan(original, order), []);
  const bytes = Buffer.from(await stamp(emptyInk), 'base64');
  assert.deepEqual(original, saved, 'source unchanged');
  assert.equal(bytes.includes(Buffer.from(removedMarker)), false, 'deleted page stream is unreachable and not serialized');
  const doc = await PDFDocument.load(bytes);
  assert.deepEqual(doc.getPages().map(p => p.getRotation().angle), [90, 180, 270]);
  const [form, first, last] = doc.getPages();
  assert.deepEqual(first.getCropBox(), { x: 10, y: 20, width: 320, height: 440 });
  assert.deepEqual(first.getMediaBox(), { x: 0, y: 0, width: 350, height: 480 });
  assert.ok(first.node.Resources().lookup(name('Font')).keys().length);
  assert.equal(doc.getForm().getTextField('teacher').getText(), 'Teacher A');
  assert.equal(first.node.Annots().lookup(0).lookup(name('Dest')).get(0), form.ref);
  const outline = doc.catalog.lookup(name('Outlines')).lookup(name('First'));
  assert.equal(outline.lookup(name('Dest')).get(0), last.ref);
  const nums = doc.catalog.lookup(name('PageLabels')).lookup(name('Nums'));
  assert.deepEqual([1, 3, 5].map(i => nums.lookup(i).lookup(name('St')).asNumber()), [7, 1, 8]);
  assert.deepEqual([1, 3, 5].map(i => nums.lookup(i).lookup(name('P')).decodeText()), ['Unit ', 'Pre ', 'Unit ']);
  if (process.env.INK_OFFICE_EVIDENCE === '1') {
    writeFileSync(new URL('../artifacts/current-pdf-plan.pdf', import.meta.url), bytes);
  }
});

test('stamp requests address the rotated output positions and consume preparation only once', async () => {
  const bytes = await save(await source());
  assert.deepEqual(await preparePlan(bytes, [3, 0, 0, 0, 2, 1, 2, 1, 1]), [
    { page: 1, width: 440, height: 320 }, { page: 2, width: 482, height: 352 }
  ]);
  await assert.rejects(stamp(emptyInk));
  await assert.rejects(stamp(emptyInk));
});

const encode = data => Buffer.from(data).toString('base64');
const compress = async data => deflateSync(data);

function marginLine(index) {
  const attributes = new StrokeAttributes();
  attributes.Color = new InkColor(255, 225, 20, 30);
  attributes.BaseWidth = 24;
  const stroke = new InkStroke(attributes);
  stroke.FileId = String(index + 1).repeat(32);
  stroke.InkLayerIndex = index;
  stroke.restorePoints([new InkPoint(-100, 350, .4, 24, 0, 20, -5, true),
    new InkPoint(500, 350, .8, 24, 20, 15, -9, true)]);
  stroke.complete();
  return stroke;
}

test('ArkTS and the shared page plan keep margin ink, rotations, UserUnit, hidden crops and dormant pages', async () => {
  const input = await PDFDocument.create();
  for (let i = 0; i < 6; i++) {
    const page = input.addPage([300, 450]);
    page.drawText('Input ' + (i + 1), { x: 70, y: 280 });
    page.drawRectangle({ x: 0, y: 315, width: 180, height: 60, color: pdf.rgb(0, 0.4, 0.8) });
    if (i === 4) page.setCropBox(20, 30, 260, 390);
    if (i === 2) page.node.set(name('UserUnit'), pdf.PDFNumber.of(2));
  }
  const ink = new Map([0, 1, 2, 3, 4].map(i => [i, [marginLine(i)]]));
  const triples = pdfPlanArguments(6, [2, 0, 3, 1, 4, 5], [0, 90, 180, 270, 0, 0], ink);
  assert.deepEqual(triples, [2, 2, 1, 0, 0, 1, 3, 3, 1, 1, 1, 1, 4, 0, 1, 5, 0, 0]);
  const bytes = await save(input);
  const sizes = await preparePlan(bytes, triples, true);
  assert.equal(sizes[0].width, 600);
  assert.equal(sizes[1].width, 300);
  assert.equal(sizes[4].canExpand, false);
  const parts = [];
  const info = await writePdfPlanRecords(triples, sizes, ink, false, compress, encode, chunk => parts.push(chunk));
  assert.deepEqual(info, { limited: true, strokes: 5 });
  const records = JSON.parse(parts.join(''));
  const raw = Buffer.from(await stamp(Buffer.from(parts.join(''))), 'base64');
  const after = await PDFDocument.load(raw);
  assert.deepEqual(after.getPages().map(p => p.getRotation().angle), [180, 0, 270, 90, 0, 0]);
  assert.deepEqual(after.getPage(4).getCropBox(), { x: 20, y: 30, width: 260, height: 390 });
  assert.deepEqual(after.getPage(4).getMediaBox(), { x: 0, y: 0, width: 300, height: 450 });
  assert.equal(records[4].margins, undefined);
  for (let i = 0; i < 4; i++) {
    const page = after.getPage(i), edge = triples[i * 3 + 1], amount = i ? 37 : 71;
    assert.equal(records[i].margins[edge], amount);
    const extension = i ? amount : amount / 2;
    assert.deepEqual(page.getMediaBox(), { x: -extension, y: 0, width: 300 + extension, height: 450 });
    assert.deepEqual(page.getCropBox(), page.getMediaBox());
  }
  assert.equal(ink.get(0)[0].Points[0].X, -100);
  const restored = restorePdfPages(await pdfEditableInk.read(raw, true), 6, value => Buffer.from(value, 'base64'));
  assert.deepEqual(restored.indices, [0, 1, 2, 3, 4]);
  assert.deepEqual([...restored.pages.values()].map(row => row[0].InkLayerIndex), [2, 0, 3, 1, 4]);
  assert.ok(Math.abs(restored.pages.get(1)[0].Points[0].X - 7000 / 337) < .001);
  assert.equal(restored.pages.get(2)[0].Points[0].TiltX, 20);
  assert.ok(Math.abs(restored.pages.get(4)[0].Points[0].X + 100) < .001);
  if (process.env.INK_OFFICE_EVIDENCE === '1') {
    writeFileSync(new URL('../artifacts/current-harmony-organized.pdf', import.meta.url), raw);
  }
  const payload = Buffer.from(parts.join(''));
  await preparePlan(bytes, triples);
  await assert.rejects(stamp(payload), 'margin extension needs an explicit request');
  await preparePlan(bytes, triples, true);
  records[4].margins = [10, 10, 10, 10];
  await assert.rejects(stamp(Buffer.from(JSON.stringify(records))), 'never reveal the hidden crop');
  await preparePlan(bytes, triples, true);
  pdfEditableInk.reset();
  await assert.rejects(stamp(payload), 'cancelled plans cannot be resumed');
});

test('ArkTS stops on ambiguous PDF indices, invalid geometry or failed compression', async () => {
  const ink = new Map([[1, [marginLine(1)]]]);
  assert.throws(() => pdfPlanArguments(2, [1, 1], [0, 0], ink));
  assert.throws(() => pdfPlanArguments(2, [0], [45, 0], ink));
  const triples = pdfPlanArguments(2, [1], [0, 90], ink);
  const size = { page: 0, width: 300, height: 200, canExpand: true };
  for (const sizes of [[], [{ ...size, page: 1 }], [{ ...size, width: Infinity }], [size, size]]) {
    await assert.rejects(writePdfPlanRecords(triples, sizes, ink, false, compress, encode, () => {}));
  }
  await assert.rejects(writePdfPlanRecords(triples, [size], ink, false, async () => Buffer.alloc(0), encode, () => {}));
});

test('malformed plans, missing destinations or form widgets, duplicate leaves and signatures never produce a partial copy', async () => {
  const input = await save(await source());
  const valid = [3, 0, 0, 2, 0, 0, 0, 0, 0];
  for (const plan of [null, [], [0, 0], [0, 0, 0, 0, 0, 1], [0.1, 1, 0], [0, 0, 2], [1, 4, 0],
    [2, -1, 0], [-1, 0, 0], [4, 0, 0], new Array(3003).fill(0), [0, 0, 0, 3, 0, 0], [2, 0, 0]]) {
    await assert.rejects(preparePlan(input, plan));
    await assert.rejects(stamp(emptyInk));
  }
  for (const mutate of [
    d => d.catalog.set(name('Perms'), d.context.obj({})),
    d => d.catalog.lookup(name('AcroForm')).set(name('SigFlags'), d.context.obj(3)),
    d => d.catalog.set(name('Signature'), d.context.obj({ Type: 'Sig' })),
    d => d.catalog.set(name('ViewerPreferences'), d.context.obj({ PrintPageRange: [1, 2] })),
    d => d.catalog.set(name('OpenAction'), d.context.obj([2, 'Fit'])),
    d => d.catalog.Pages().Kids().set(1, d.getPage(2).ref)
  ]) {
    const doc = await source();
    mutate(doc);
    await preparePlan(input, valid);
    await assert.rejects(preparePlan(await save(doc), valid));
    await assert.rejects(stamp(emptyInk));
  }
});
