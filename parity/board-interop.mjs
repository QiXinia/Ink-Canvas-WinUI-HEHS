import assert from 'node:assert/strict';
import { readFile, writeFile } from 'node:fs/promises';
import { inflateRawSync, inflateSync, deflateSync } from 'node:zlib';
import { join } from 'node:path';
import { createRequire } from 'node:module';
import { BoardArchive } from '../harmony/core/src/main/ets/persistence/BoardArchive.ts';
import { BoardDocument } from '../harmony/features/src/main/ets/board/BoardDocument.ts';
import { parseIcink, stringifyIcink } from '../harmony/core/src/main/ets/persistence/IcinkCodec.ts';
import { decodePdfInkSummary, encodePdfInk } from '../harmony/core/src/main/ets/pdf/PdfInkCodec.ts';
import { pdfInkTransform, restorePdfInk, transformPdfInk } from '../harmony/entry/src/main/ets/pages/PdfEditableInk.ts';
import { PdfPageGeometry } from '../harmony/core/src/main/ets/pdf/PdfLayout.ts';
import { Matrix3x2 } from '../harmony/core/src/main/ets/math/Matrix3x2.ts';

const root = process.argv[2];
if (!root) throw new Error('Pass a directory containing the Windows interop fixtures.');
const windowsBoard = await readFile(join(root, 'windows.icink'));
const inflate = async (data, size) => inflateRawSync(data, { maxOutputLength: size + 1 });
const prior = await BoardArchive.load(windowsBoard, inflate);
await assert.rejects(BoardArchive.load(windowsBoard.subarray(0, windowsBoard.length - 7), inflate));
const board = new BoardDocument();
board.loadJson(prior.Json);
assert.equal(board.Current.Document.InkLayerCount, 4);
assert.equal(board.Current.Document.Strokes[0].InkLayerIndex, 2);
assert.equal(board.Current.Document.Strokes[0].Points[1].TiltX, 14);
assert.equal(board.Current.Paper, 'Cream');
assert.equal(board.Current.ViewTransform[4], 21);
assert.equal(board.Current.Images[0].Opacity, 0.5);

const side = new BoardDocument();
side.loadJson(prior.SideJson);
side.Current.Document.add(board.Current.Document.Strokes[0].clone());
const harmonyArchive = BoardArchive.save(board.toPack([0]), prior, side.toPack([0]), prior.SidePage);
const damaged = harmonyArchive.slice();
const local = new DataView(damaged.buffer);
damaged[30 + local.getUint16(26, true)] ^= 1;
await assert.rejects(BoardArchive.load(damaged, inflate), /校验失败/);
await writeFile(join(root, 'harmony.icink'), harmonyArchive);
const strokes = parseIcink(await readFile(join(root, 'windows-stroke.icink'), 'utf8'));
assert.equal(strokes[0].InkLayerIndex, 2);
assert.equal(strokes[0].Points[1].TiltY, -7);
await writeFile(join(root, 'harmony-stroke.icink'), stringifyIcink(strokes));
const windowsPdf = decodePdfInkSummary(inflateSync(await readFile(join(root, 'windows-ink.bin'))));
assert.equal(windowsPdf[0].Points[1][0], 40);
assert.deepEqual(windowsPdf[0].PenSamples[1], [1, 14, -7]);
await writeFile(join(root, 'harmony-ink.bin'), deflateSync(encodePdfInk(strokes)));

const require = createRequire(import.meta.url);
const courseware = '../harmony/entry/src/main/resources/rawfile/courseware/';
const { PDFDocument, PDFName, PDFHexString } = globalThis.PDFLib = require(courseware + 'pdf-lib.min.js');
require(courseware + 'pdf-editable-ink.js');
const records = await pdfEditableInk.read(await readFile(join(root, 'windows.pdf')));
assert.equal(records.length, 1);
const restored = restorePdfInk(Buffer.from(records[0].data, 'base64'), Buffer.from(records[0].layers, 'base64'),
  Buffer.from(records[0].contours, 'base64'));
assert.equal(restored[0].InkLayerIndex, 2);
assert.equal(restored[0].Points[1].TiltX, 14);
assert.deepEqual(restored[0].ShapeSource.FilledContourLengths, [3, 3]);
const geometry = new PdfPageGeometry(20, 30, 390, 610, 90, 1);
const scale = 1000 / geometry.DipWidth;
const world = transformPdfInk(restored[0], new Matrix3x2(scale, 0, 0, scale, 3 * scale, 0));
const translated = transformPdfInk(world, pdfInkTransform(geometry, geometry, 1 / scale));
const background = await PDFDocument.load(Buffer.from(await pdfEditableInk.strip([0]), 'base64'));
const page = background.getPage(0);
assert.equal(page.node.Annots().size(), 0);
page.node.addAnnot(background.context.register(background.context.obj({
  Type: 'Annot', Subtype: 'Ink', Rect: [20, 30, 390, 610],
  InkList: [[40, 50, 70, 80]], Contents: PDFHexString.fromText('Ink Canvas ink test')
})));
pdfEditableInk.stage(Buffer.from(JSON.stringify([{
  key: 'test', layer: translated.InkLayerIndex, data: Buffer.from(encodePdfInk([translated])).toString('base64'),
  contours: translated.ShapeSource?.FilledContourLengths
}])));
const result = Buffer.from(await pdfEditableInk.write(await background.save({ useObjectStreams: false })), 'base64');
await writeFile(join(root, 'harmony.pdf'), result);
const saved = await PDFDocument.load(result);
assert.equal(saved.getPage(0).node.Annots().lookup(0).lookup(PDFName.of('InkCanvasVersion')).asNumber(), 1);
globalThis.window = {};
globalThis.JSZip = require(courseware + 'jszip.min.js');
globalThis.MessagePack = require(courseware + 'msgpack.min.js');
require(courseware + 'uink.js');
const windowsUink = await readFile(join(root, 'windows.uink'));
await assert.rejects(window.inkUink.read(windowsUink), /\.extra/);
const resources = await JSZip.loadAsync(await readFile(join(root, 'windows.uink.extra')));
const uink = await window.inkUink.read(windowsUink, resources);
assert.equal(uink.Pages[0].InkLayerCount, 4);
assert.equal(uink.Pages[0].Strokes[0].InkLayerIndex, 2);
assert.deepEqual(uink.Pages[0].Images[0].Transform, [0, 1, -1, 0, 30, 70]);
assert.equal(uink.Pages[0].Images[0].Opacity, 0.5);
uink.Pages[0].Images[0].Transform[4] += 7;
const [uinkFile, companion] = await window.inkUink.write(uink);
await writeFile(join(root, 'harmony.uink'), Buffer.from(uinkFile, 'base64'));
await writeFile(join(root, 'harmony.uink.extra'), Buffer.from(companion, 'base64'));
console.log('ArkTS read and edited Windows ZIP sideboard, .icink strokes, editable PDF and UInk with companion image');
