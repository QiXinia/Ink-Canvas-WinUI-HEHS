// The two calls bracket the actual Kotlin load/edit/save run. Use only generated fixtures.
import assert from 'node:assert/strict';
import { readFile, writeFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import { join } from 'node:path';
import { inflateRawSync } from 'node:zlib';
import { BoardArchive } from '../harmony/core/src/main/ets/persistence/BoardArchive.ts';
import { BoardDocument } from '../harmony/features/src/main/ets/board/BoardDocument.ts';
import { parseIcink } from '../harmony/core/src/main/ets/persistence/IcinkCodec.ts';
import { writeFormulaBoard, verifyEditedFormulas } from './check-formula-interop.mjs';

const [mode, source, out] = process.argv.slice(2);
if (!source || !out || !['prepare', 'check', 'verify-windows'].includes(mode)) {
  throw new Error('Run android/check-board-interop.ps1');
}
const require = createRequire(import.meta.url);
const local = '../harmony/entry/src/main/resources/rawfile/courseware/';
globalThis.window = {};
globalThis.JSZip = require(local + 'jszip.min.js');
globalThis.MessagePack = require(local + 'msgpack.min.js');
require(local + 'uink.js');
const uink = window.inkUink;
const inflate = async (data, size) => inflateRawSync(data, { maxOutputLength: size + 1 });

if (mode === 'verify-windows') {
  await verifyEditedFormulas(out, inflate, true);
} else if (mode === 'prepare') {
  await writeFormulaBoard(out);
  const doc = await readFile(join(source, 'windows.uink'));
  const images = await JSZip.loadAsync(await readFile(join(source, 'windows.uink.extra')));
  await assert.rejects(uink.read(doc), /\.extra/);
  const payload = await uink.read(doc, images);
  assert.deepEqual(payload.Pages[0].Images[0].Transform, [0, 1, -1, 0, 30, 70]);
  await writeFile(join(out, 'windows-uink-payload.json'), JSON.stringify(payload));
} else {
  await verifyEditedFormulas(out, inflate);
  for (const platform of ['windows', 'harmony']) {
    const base = join(out, 'android-from-' + platform);
    const archive = await BoardArchive.load(await readFile(base + '.icink'), inflate);
    const board = new BoardDocument();
    const side = new BoardDocument();
    board.loadJson(archive.Json);
    side.loadJson(archive.SideJson);
    assert.equal(board.Current.Document.InkLayerCount, 4);
    assert.equal(board.Current.Images[0].Opacity, 0.5);
    assert.equal(board.Current.Images[0].Data, side.Current.Images[0].Data);
    const stroke = board.Current.Document.Strokes[0];
    assert.equal(stroke.InkLayerIndex, 2);
    assert.equal(stroke.Points[1].Pressure, 0.75);
    assert.equal(stroke.Points[1].TiltX, 14);
    assert.equal(board.Current.Paper, 'Cream');
    assert.equal(board.Current.ViewTransform[4], 21);
    assert.equal(side.Current.Document.Strokes.length, 2);
    const standalone = parseIcink(await readFile(base + '-stroke.icink', 'utf8'));
    assert.equal(standalone[0].Points[1].TiltY, -7);
    console.log('PASS Harmony loaded Android ZIP board and standalone ink based on ' + platform + ' fixtures');
  }
  const edited = JSON.parse(await readFile(join(out, 'android-uink-payload.json'), 'utf8'));
  const [doc, companion] = await uink.write(edited);
  const bytes = Buffer.from(doc, 'base64');
  const imageBytes = Buffer.from(companion, 'base64');
  const roundtrip = await uink.read(bytes, await JSZip.loadAsync(imageBytes));
  const imported = roundtrip.Pages[0];
  assert.deepEqual(imported.Images[0].Transform, [0, 1, -1, 0, 37, 70]);
  assert.equal(imported.Images[0].Opacity, 0.5);
  assert.equal(imported.Images[0].Data, edited.Pages[0].Images[0].Data);
  assert.equal(imported.InkLayerCount, 4);
  assert.equal(imported.Strokes[0].InkLayerIndex, 2);
  await writeFile(join(out, 'android.uink'), bytes);
  await writeFile(join(out, 'android.uink.extra'), imageBytes);
  console.log('PASS Android UInk payload and companion through the shared offline JavaScript codec');
}
