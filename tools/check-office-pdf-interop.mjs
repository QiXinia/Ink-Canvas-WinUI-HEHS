// Exercise the actual ArkTS Office PDF encoder with Kotlin's page images and editable drawing.
// Node supplies only the file sink and zlib. The native Windows consumer is the final reader.
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { readFile, writeFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { deflateSync } from 'node:zlib';
import { Matrix3x2 } from '@inkcanvas/core';
import { restorePdfInk, transformPdfInk } from '../harmony/entry/src/main/ets/pages/PdfEditableInk.ts';
import { exportPageSize, OfficePdfWriter } from '../harmony/entry/src/main/ets/pages/OfficePdf.ts';

const folder = new URL('../artifacts/android-ui/', import.meta.url);
const root = '../harmony/entry/src/main/resources/rawfile/courseware/';
const require = createRequire(import.meta.url);
globalThis.PDFLib = require(root + 'pdf-lib.min.js');
require(root + 'pdf-editable-ink.js');
const { PDFDocument, PDFName } = PDFLib;
const input = await readFile(new URL('android.pdf', folder));
const original = await PDFDocument.load(input);
const records = await pdfEditableInk.read(input);
assert.equal(records.length, 2);
const parts = [];
const officeSizes = [];
const writer = new OfficePdfWriter(original.getPageCount(), part => parts.push(part), async data => deflateSync(data));
const decode = value => Buffer.from(value, 'base64');
const source = record => restorePdfInk(decode(record.data), decode(record.layers), decode(record.contours));
for (const [i, page] of original.getPages().entries()) {
  const picture = page.node.Resources().lookup(PDFName.of('XObject')).lookup(PDFName.of('Img'));
  assert.equal(picture.dict.lookup(PDFName.of('Filter')).asString(), '/DCTDecode');
  const dimension = field => picture.dict.lookup(PDFName.of(field)).asNumber();
  // Boards preserve physical size. Office imports reflow the JPEG to a 792 pt long edge.
  // Reader coordinates have a 1000 DIP width, independent of either output paper.
  officeSizes.push(exportPageSize(dimension('Width'), dimension('Height')));
  const scale = 750 / page.getWidth();
  const matrix = new Matrix3x2(scale, 0, 0, scale, 0, 0);
  const strokes = source(records.find(r => r.page === i)).map(stroke => transformPdfInk(stroke, matrix));
  await writer.add({ data: picture.contents, width: dimension('Width'), height: dimension('Height') }, strokes);
}
writer.finish();
const result = Buffer.concat(parts);
const after = await PDFDocument.load(result);
const restored = await pdfEditableInk.read(result);
assert.equal(restored.length, 2);
for (const [i, page] of after.getPages().entries()) {
  assert.deepEqual(page.getSize(), officeSizes[i]);
  assert.equal(Math.max(page.getWidth(), page.getHeight()), 792);
  const scale = page.getWidth() / original.getPage(i).getWidth();
  const expected = source(records.find(row => row.page === i));
  const actual = source(restored.find(row => row.page === i));
  assert.equal(actual.length, expected.length);
  for (let j = 0; j < actual.length; j++) {
    const a = actual[j], b = expected[j];
    for (const field of ['InkLayerIndex', 'Count', 'LayerOrder', 'InkWashSeed', 'FileId']) assert.equal(a[field], b[field]);
    for (const [k, point] of a.Points.entries()) {
      for (const field of ['X', 'Y', 'Width']) {
        assert.ok(Math.abs(point[field] - b.Points[k][field] * scale) < 0.001, 'Changed scaled ' + field);
      }
      for (const field of ['Pressure', 'HasPressure', 'TiltX', 'TiltY', 'TimeMs']) {
        assert.equal(point[field], b.Points[k][field], 'Changed ' + field);
      }
    }
  }
}
const clean = await PDFDocument.load(Buffer.from(await pdfEditableInk.strip([0, 1]), 'base64'));
assert(clean.getPages().every(page => page.node.Annots().size() === 0));
const target = new URL('harmony-office.pdf', folder);
await writeFile(target, result);
console.log('PASS Android → ArkTS Office → shared PDF reader, 2 pages, 17 strokes, layer order, tilt and pressure');
console.log(fileURLToPath(target));
