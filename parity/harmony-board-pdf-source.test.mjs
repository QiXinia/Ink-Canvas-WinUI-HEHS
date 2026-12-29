import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import test from 'node:test';
import { inflateRawSync } from 'node:zlib';
import { BoardArchive, VerifiedBoardPdf, readBoardPdfReference } from '../harmony/core/src/main/ets/persistence/BoardArchive.ts';
import { readBoardZip, writeBoardZip } from '../harmony/core/src/main/ets/persistence/BoardZip.ts';
import { identityMatrix, matrixFromArray } from '../harmony/core/src/main/ets/math/Matrix3x2.ts';
import { BoardDocument } from '../harmony/features/src/main/ets/board/BoardDocument.ts';
import { boardPdfTile, boardPdfTileCovers } from '../harmony/entry/src/main/ets/pages/BoardPdfViewport.ts';

const encode = text => new TextEncoder().encode(text);
const decode = bytes => new TextDecoder().decode(bytes);
const sha = bytes => createHash('sha256').update(bytes).digest('hex');
const inflate = async bytes => new Uint8Array(inflateRawSync(bytes));
const first = '74e92901-61bf-47da-beef-862c16351c12';
const second = '72f0aa4b-9b6c-49a8-8b93-a0b21c2772a1';

function vector(seed = 0) {
  let file = '%PDF-1.4\n';
  const stream = `0 0 1 rg\n0 0 ${30 + seed} 30 re f\n`;
  const objects = ['<< /Type /Catalog /Pages 2 0 R >>', '<< /Type /Pages /Count 1 /Kids [3 0 R] >>',
    '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 180] /Contents 4 0 R /Resources <<>> >>',
    `<< /Length ${stream.length} >>\nstream\n${stream}endstream`];
  const offsets = [];
  for (const [i, obj] of objects.entries()) {
    offsets.push(file.length);
    file += `${i + 1} 0 obj\n${obj}\nendobj\n`;
  }
  const xref = file.length;
  file += 'xref\n0 5\n0000000000 65535 f \n';
  file += offsets.map(offset => String(offset).padStart(10, '0') + ' 00000 n \n').join('');
  return encode(file + 'trailer\n<< /Root 1 0 R /Size 5 >>\nstartxref\n' + xref + '\n%%EOF\n');
}

function preview(id, metadata) {
  return { Id: id, Name: 'source.png', Data: 'cHJldmlldw==', ContentType: 'image/png', Metadata: metadata,
    Left: 11, Top: 12, Width: 300, Height: 180, LayerOrder: 1,
    Transform: [0, 1, -1, 0, 182, -11] };
}

function pack(assets) {
  return { Format: 'inkcanvas-board', Version: 4, Background: 'White', GridSpacing: 24,
    Pages: assets.map(Images => ({ Strokes: [], Images, Media: [] })) };
}

test('a verified single-page source round-trips across main and side boards with one ZIP entry', async () => {
  const bytes = vector();
  const hash = sha(bytes);
  const verify = async (input, expected) => sha(input) === expected;
  const source = await VerifiedBoardPdf.verify(bytes, hash, verify);
  const known = new Map([[hash, source]]);
  const original = BoardArchive.save(pack([[preview(first, source.Metadata)]]), null,
    pack([[preview(second, source.Metadata)]]), 0, known);
  const parts = await readBoardZip(original, inflate);
  assert.deepEqual([...parts.keys()].filter(name => name.startsWith('pdf-source/')), [`pdf-source/${hash}.pdf`]);
  let calls = 0;
  const archive = await BoardArchive.load(original, inflate, async (input, wanted) => {
    calls++;
    return verify(input, wanted);
  });
  assert.equal(calls, 1);
  assert.deepEqual(archive.getPdfSource(source.Metadata).Bytes, bytes);
  const board = new BoardDocument();
  board.loadJson(archive.Json);
  board.attachPdfSources(archive);
  assert.equal(board.Current.Images[0].PdfSource.Sha256, hash);
  assert.deepEqual(board.Current.Images[0].Transform, [0, 1, -1, 0, 182, -11]);
  assert.equal(board.duplicateCurrentPage('1234'), true);
  assert.equal(board.Current.Images[0].PdfSource.Sha256, hash);
  const fresh = new Map();
  board.collectPdfSources([0, 1], fresh);
  assert.equal(fresh.size, 1);
  const unloadedSide = BoardArchive.save(pack([[]]), archive);
  const side = await BoardArchive.load(unloadedSide, inflate, verify);
  assert.ok(side.SideJson);
  assert.deepEqual(side.getPdfSource(source.Metadata).Bytes, bytes);
  const discarded = BoardArchive.save(pack([[]]), archive, pack([[]]), 0, known);
  assert.equal([...await readBoardZip(discarded, inflate)].some(([name]) => name.startsWith('pdf-source/')), false);
});

test('an unverified, missing, or corrupt optional PDF retains the image preview and never saves vector bytes', async () => {
  const bytes = vector();
  const hash = sha(bytes);
  const verify = async (input, expected) => sha(input) === expected;
  const source = await VerifiedBoardPdf.verify(bytes, hash, verify);
  const archiveBytes = BoardArchive.save(pack([[preview(first, source.Metadata)]]), null, undefined, 0,
    new Map([[hash, source]]));
  const name = `pdf-source/${hash}.pdf`;
  const parts = await readBoardZip(archiveBytes, inflate);
  const corrupted = Uint8Array.from(archiveBytes);
  const offset = parts.get(name).byteOffset - archiveBytes.byteOffset;
  corrupted[offset + 12] ^= 1;
  const invalid = new Map(parts);
  invalid.set(name, vector(1));
  const unmatched = new Map(parts);
  unmatched.set(`pdf-source/${sha(vector(3))}.pdf`, vector(3));
  const unsupported = await BoardArchive.load(archiveBytes, inflate);
  for (const bad of [unsupported, await BoardArchive.load(corrupted, inflate, verify),
    await BoardArchive.load(writeBoardZip(invalid), inflate, verify),
    await BoardArchive.load(archiveBytes, inflate, async () => false)]) {
    assert.equal(bad.getPdfSource(source.Metadata), undefined);
    const img = JSON.parse(bad.Json).Pages[0].Images[0];
    assert.equal(img.Metadata, undefined);
    assert.equal(img.Data, 'cHJldmlldw==');
  }
  const ref = readBoardPdfReference(source.Metadata);
  assert.equal(ref.length, bytes.length);
  const manifest = JSON.parse(decode(parts.get('board.json')));
  manifest.Pages[0].Images[0].Metadata = source.Metadata.replace(hash, hash.toUpperCase());
  unmatched.set('board.json', encode(JSON.stringify(manifest)));
  const dropped = await BoardArchive.load(writeBoardZip(unmatched), inflate, async () => {
    assert.fail('unreferenced parts must never reach the validator');
  });
  assert.equal(dropped.getPdfSource(source.Metadata), undefined);
  const saved = BoardArchive.save(JSON.parse(dropped.Json), dropped);
  assert.equal([...await readBoardZip(saved, inflate)].some(([entry]) => entry.startsWith('pdf-source/')), false);
});

test('zoom plans a bounded visible PDF tile and keeps the original image coordinates under rotation', () => {
  const pose = matrixFromArray([0, 1, -1, 0, 220, 0]);
  const view = matrixFromArray([8, 0, 0, 8, -700, -925]);
  const tile = boardPdfTile(0, 0, 300, 180, pose, view, 600, 392, 2, 1200, 720);
  assert.ok(tile);
  assert.ok(tile.left > 0 && tile.right < 1 && tile.top > 0 && tile.bottom < 1);
  assert.ok(tile.width <= 3072 && tile.height <= 3072 && tile.width * tile.height <= 4 * 1024 * 1024);
  assert.ok(boardPdfTileCovers(tile, tile));
  assert.equal(boardPdfTileCovers(tile, { ...tile, left: 0 }), false);
  assert.equal(boardPdfTile(0, 0, 300, 180, identityMatrix(), identityMatrix(), 600, 392, 2, 1200, 720), null);
  assert.equal(boardPdfTile(500, 500, 300, 180, identityMatrix(), view, 600, 392, 2, 1200, 720), null);
});
