import test from 'node:test';
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { mkdirSync, writeFileSync } from 'node:fs';
import { deflateSync } from 'node:zlib';
import { encodePdfInk, InkPoint, InkColor, InkStroke, StrokeAttributes } from '@inkcanvas/core';
import { CoursewareSession } from '../harmony/features/src/main/ets/courseware/CoursewareSession.ts';
import { OfficePdfWriter, exportPageSize, readCoursewareJpeg } from '../harmony/entry/src/main/ets/pages/OfficePdf.ts';
import { restorePdfInk, restorePdfPages } from '../harmony/entry/src/main/ets/pages/PdfEditableInk.ts';

const require = createRequire(import.meta.url);
const assets = '../harmony/entry/src/main/resources/rawfile/courseware/';
globalThis.PDFLib = require(assets + 'pdf-lib.min.js');
require(assets + 'pdf-editable-ink.js');
const { PDFDocument, PDFName } = PDFLib;
const b64 = s => Buffer.from(s, 'base64');
// Four different solid quadrants. JPEG at 32 x 16, optimized 4:4:4.
const data = b64('/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAMCAgICAgMCAgIDAwMDBAYEBAQEBAgGBgUGCQgKCgkICQkKDA8MCgsOCwkJDRENDg8QEBEQCgwSExIQEw8QEBD/2wBDAQMDAwQDBAgEBAgQCwkLEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBD/wAARCAAQACADAREAAhEBAxEB/8QAFgABAQEAAAAAAAAAAAAAAAAAAAgH/8QAFBABAAAAAAAAAAAAAAAAAAAAAP/EABgBAQEBAQEAAAAAAAAAAAAAAAAIBwYJ/8QAFBEBAAAAAAAAAAAAAAAAAAAAAP/aAAwDAQACEQMRAD8Am9VqcgFAJPcSAptLr1IAawzdh4D/2Q==');
function drawing() {
  const attr = new StrokeAttributes();
  attr.Color = new InkColor(255, 225, 20, 30);
  attr.BaseWidth = 25;
  const stroke = new InkStroke(attr);
  stroke.FileId = '9f4f1f26e5174c53b6422f389bdf3ed2';
  stroke.InkLayerIndex = 3;
  stroke.LayerOrder = 7;
  stroke.restorePoints([new InkPoint(100, 150, .4, 25, 0, 20, -5, true),
    new InkPoint(300, 150, .8, 25, 20, 15, -9, true)]);
  stroke.complete();
  return stroke;
}

test('Office page recognition checks the actual JPEG frame, headers and image limits', () => {
  const image = readCoursewareJpeg(data);
  assert.deepEqual([image.width, image.height], [32, 16]);
  assert.equal(image.data, data);
  assert.deepEqual(exportPageSize(1800, 945), { width: 792, height: 416 });
  for (const [w, h] of [[0, 1], [1, NaN], [1.1, 1], [1, 9999], [5000, 4000]]) {
    assert.throws(() => exportPageSize(w, h));
  }
  assert.throws(() => readCoursewareJpeg(data.subarray(0, data.length - 1)));
  assert.throws(() => readCoursewareJpeg(Uint8Array.from([255, 216, 255, 192, 0, 0, 255, 217])));
  const fake = Buffer.from(data);
  const start = fake.indexOf(Buffer.from([255, 192]));
  fake[start + 9] = 1;
  assert.throws(() => readCoursewareJpeg(fake));
});

test('Office PDF stores one editable stamp per annotated page with rotated coordinates and unchanged source', async () => {
  const parts = [];
  const writer = new OfficePdfWriter(5, part => parts.push(part), async bytes => deflateSync(bytes));
  const image = readCoursewareJpeg(data);
  const stroke = drawing();
  for (const rot of [0, 90, 180, 270]) await writer.add(image, [stroke], false, rot);
  await writer.add(image, []);
  writer.finish();
  assert.equal(stroke.Points[0].X, 100);
  const raw = Buffer.concat(parts);
  const doc = await PDFDocument.load(raw);
  assert.equal(doc.getPageCount(), 5);
  const records = await pdfEditableInk.read(raw);
  assert.deepEqual(records.map(item => item.page), [0, 1, 2, 3]);
  const expected = [[.1, .3], [.7, .1], [.9, .7], [.3, .9]];
  for (const [index, row] of records.entries()) {
    const page = doc.getPage(index);
    const { width, height } = page.getSize();
    assert.deepEqual([width, height], index % 2 ? [396, 792] : [792, 396]);
    const [ink] = restorePdfInk(b64(row.data), b64(row.layers), b64(row.contours));
    assert.equal(ink.InkLayerIndex, 3);
    assert.equal(ink.LayerOrder, 7);
    assert.equal(ink.Points[0].TiltX, 20);
    assert.equal(ink.Points[1].TiltY, -9);
    assert.ok(Math.abs(ink.Points[0].X * .75 / width - expected[index][0]) < .00001);
    assert.ok(Math.abs(ink.Points[0].Y * .75 / height - expected[index][1]) < .00001);
    const img = page.node.Resources().lookup(PDFName.of('XObject')).lookup(PDFName.of('Img'));
    assert.deepEqual(Buffer.from(img.contents), data);
  }
  const stripped = await PDFDocument.load(b64(await pdfEditableInk.strip([0, 1, 2, 3])));
  assert.equal(stripped.getPageCount(), 5);
  assert(stripped.getPages().every(page => (page.node.Annots()?.size() ?? 0) === 0));
  if (process.env.INK_OFFICE_EVIDENCE === '1') {
    const folder = new URL('../artifacts/current-office-pdf/', import.meta.url);
    mkdirSync(folder, { recursive: true });
    writeFileSync(new URL('rotations.pdf', folder), raw);
  }
});

test('mixed multi-ink stamps keep stack order, measured page units and unreadable appearances', () => {
  const stamp = (...entries) => {
    const inputs = entries.map(([id, order, layer]) => {
      const stroke = drawing();
      stroke.FileId = id.repeat(32);
      stroke.LayerOrder = order;
      stroke.InkLayerIndex = layer;
      return stroke;
    });
    return { page: 1, width: 1500, data: Buffer.from(encodePdfInk(inputs)).toString('base64'),
      layers: Buffer.from(inputs.map(s => s.InkLayerIndex)).toString('base64'), contours: '' };
  };
  const lower = stamp(['1', 2, 1], ['2', 2, 1], ['3', 7, 1], ['4', 8, 0]);
  const upper = stamp(['5', 2, 1], ['6', 2, 1], ['7', 1, 2], ['3', 3, 1]);
  const records = [upper, { ...upper, page: 2 }, { ...upper, layers: '/w==' }, { ...upper, width: 0 },
    { ...upper, contours: '/w==' }, lower, { ...lower, data: 'AQ==' }];
  const restored = restorePdfPages(records, 2, b64);
  assert.deepEqual(restored.indices, [0, 5]);
  assert.deepEqual([...restored.pages.keys()], [1]);
  const strokes = restored.pages.get(1);
  assert.deepEqual(strokes.map(stroke => stroke.FileId),
    ['4', '1', '2', '5', '6', '3', '7'].map(id => 'g' + id.repeat(32)));
  assert.equal(strokes[5].LayerOrder, 3);
  assert.equal(strokes[0].Points[0].X, 50);
  assert.equal(strokes[0].Points[0].TiltX, 20);
  assert.equal(strokes[0].Attributes.BaseWidth, 12.5);
});

test('Office export refuses invalid rotation, failed compression, partial xrefs and duplicate completion', async () => {
  const image = readCoursewareJpeg(data);
  const writer = new OfficePdfWriter(1, () => {}, async bytes => deflateSync(bytes));
  assert.throws(() => writer.finish());
  await assert.rejects(writer.add(image, [], false, 45));
  await writer.add(image, []);
  writer.finish();
  assert.throws(() => writer.finish());
  await assert.rejects(writer.add(image, []));
  const broken = new OfficePdfWriter(1, () => {}, async () => new Uint8Array());
  await assert.rejects(broken.add(image, [drawing()]), /Compression/);
  assert.throws(() => broken.finish());
});

test('Partial imports warn about omitted ink and exports never clear edits made during the picker', () => {
  const session = new CoursewareSession();
  session.open(5);
  session.pageDocument(2).add(drawing());
  const versions = session.captureVersions();
  assert.equal(session.changedOutside([4, 0]), true);
  assert.equal(session.changedOutside([2]), false);
  session.pageDocument(2).clear();
  session.pageDocument(3).add(drawing());
  session.markSaved(versions);
  assert.equal(session.InkChanged, true);
  assert.equal(session.changedOutside([3]), true);
  assert.equal(session.changedOutside([2]), true);
  assert.equal(session.changedOutside([2, 3]), false);
  session.markSaved();
  assert.equal(session.InkChanged, false);
});

test('partial PDF and Office exports keep only omitted or newer page edits unsaved', () => {
  const session = new CoursewareSession();
  session.open(5);
  for (const index of [1, 2, 3]) session.pageDocument(index).add(drawing());
  session.markExported(session.captureVersions(), [3, 1]);
  assert.equal(session.InkChanged, true);
  assert.equal(session.changedOutside([2]), false);
  session.pageDocument(1).clear();
  session.markExported(session.captureVersions(), [2]);
  assert.equal(session.changedOutside([1]), false);
  assert.equal(session.InkChanged, true);
  const snapshot = session.captureVersions();
  session.pageDocument(3).add(drawing());
  session.markExported(snapshot, [3, 1]);
  assert.equal(session.changedOutside([3]), false);
  assert.equal(session.InkChanged, true);
  session.markExported(session.captureVersions(), [3]);
  assert.equal(session.InkChanged, false);
});

test('Visiting pages preserves a clean courseware session and erasing saved ink triggers the exit guard', () => {
  const session = new CoursewareSession();
  session.open(6);
  session.pageDocument(3).add(drawing());
  assert.equal(session.InkChanged, true);
  const bundle = session.saveBundle();
  session.markSaved();
  session.pageDocument(4);
  session.goto(5);
  assert.equal(session.InkChanged, false);
  session.pageDocument(3).clear();
  assert.equal(session.InkChanged, true);
  session.loadBundle(bundle, 6);
  assert.equal(session.InkChanged, false);
  assert.equal(session.pageDocument(3).Count, 1);
  session.loadBundle(bundle, 2);
  assert.equal(session.manifest().Slides.length, 0);
  session.open(1);
  assert.equal(session.InkChanged, false);
});
