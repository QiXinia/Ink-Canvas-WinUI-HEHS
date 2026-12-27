import assert from 'node:assert/strict';
import test from 'node:test';
import { loadAdapter } from './node/arkts-adapter.mjs';

const fileIo = globalThis.testDocuments = {
  OpenMode: { CREATE: 1, WRITE_ONLY: 2, TRUNC: 4 },
  async open(uri, flags) {
    this.opens = (this.opens ?? 0) + 1;
    if (flags & 4) this.bytes = [];
    this.closed = this.synced = false;
    return { fd: 10 };
  },
  async truncate(fd, size) { assert.equal(fd, 10); assert.equal(size, 0); this.bytes = []; },
  async close() { this.closed = true; },
  async write(fd, data) {
    assert.equal(fd, 10);
    const chunk = new Uint8Array(data).slice(0, this.limit);
    this.bytes.push(...chunk);
    return chunk.length;
  },
  async fsync() {
    if (this.diskError) throw new Error('Disk full');
    this.synced = true;
  },
  async stat(fd) { return { size: fd === 'source.pdf' ? 4 : this.bytes.length + (this.shortRead ? -1 : 0), ino: 324n }; },
  async copyFile() { this.bytes = [1, 2, 3, 4]; }
};

const { writeDocumentBytes, copyDocumentFile } = await loadAdapter(
  new URL('../harmony/platform/src/main/ets/storage/DocumentIO.ts', import.meta.url),
  { '@kit.CoreFileKit': 'export const fileIo = globalThis.testDocuments;' });

test('writes only the selected DOCX byte range and resumes after a partial write', async () => {
  fileIo.limit = 2;
  const buffer = Uint8Array.of(99, 80, 75, 3, 4, 5, 98);
  await writeDocumentBytes('picker.docx', buffer.subarray(1, 6));
  assert.deepEqual(fileIo.bytes, [80, 75, 3, 4, 5]);
  assert.ok(fileIo.synced && fileIo.closed);
  fileIo.limit = 0;
  await assert.rejects(writeDocumentBytes('picker.docx', buffer));
  assert.ok(fileIo.closed && !fileIo.synced);
});

test('DOCX and PDF cannot overwrite their original via identical, encoded or aliased targets', async () => {
  const original = { uri: 'file://docs/授课 A.docx', fileId: '324' };
  fileIo.limit = 100;
  fileIo.bytes = [31, 32, 33];
  const before = fileIo.opens;
  for (const path of [original.uri, 'file://docs/dir/../授课%20A.docx', original.uri + '?tag=5#ref',
      'file://docs/%E6%8E%88%E8%AF%BE%20A.docx']) {
    await assert.rejects(writeDocumentBytes(path, Uint8Array.of(80, 75), original));
  }
  assert.equal(fileIo.opens, before);
  await assert.rejects(copyDocumentFile('source.pdf', 'file://other/alias', original));
  assert.deepEqual(fileIo.bytes, [31, 32, 33]);
  assert.ok(fileIo.closed && !fileIo.synced);
  await writeDocumentBytes('file://docs/Copy.docx', Uint8Array.of(80, 75), { ...original, fileId: '325' });
  assert.deepEqual(fileIo.bytes, [80, 75]);
  assert.ok(fileIo.closed && fileIo.synced);
});

test('empty data does not truncate an existing destination', async () => {
  fileIo.bytes = [1, 2];
  await assert.rejects(writeDocumentBytes('picker.docx', new Uint8Array()));
  assert.deepEqual(fileIo.bytes, [1, 2]);
});

test('fails on a flush error or a stored length mismatch for PDF and Office output', async () => {
  fileIo.limit = 100;
  for (const save of [() => writeDocumentBytes('picker.pptx', Uint8Array.of(80, 75)),
    () => copyDocumentFile('source.pdf', 'picker.pdf')]) {
    fileIo.diskError = true;
    await assert.rejects(save(), /Disk full/);
    assert.ok(fileIo.closed);
    fileIo.diskError = false;
    fileIo.shortRead = true;
    await assert.rejects(save());
    assert.ok(fileIo.closed && fileIo.synced);
    fileIo.shortRead = false;
    await save();
    assert.ok(fileIo.closed && fileIo.synced);
  }
});
