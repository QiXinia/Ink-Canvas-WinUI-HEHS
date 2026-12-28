import test from 'node:test';
import assert from 'node:assert/strict';
import { crc32, deflateRawSync, inflateRawSync } from 'node:zlib';
import { BoardDocument } from '../harmony/features/src/main/ets/board/BoardDocument.ts';
import { loadAdapter } from './node/arkts-adapter.mjs';

// Android writes a data descriptor after raw DEFLATE. The local record does not
// contain sizes. Recreate that form rather than exercising only uncompressed ZIP.
function androidBoard(json, extra = 0, corrupt = false) {
  const name = Buffer.from('board.json');
  const data = Buffer.from(json);
  const packed = deflateRawSync(data);
  const lengths = Buffer.alloc(12);
  lengths.writeUInt32LE(corrupt ? 0 : crc32(data), 0);
  lengths.writeUInt32LE(packed.length, 4);
  lengths.writeUInt32LE(data.length + extra, 8);
  const header = Buffer.alloc(30);
  header.writeUInt32LE(0x04034b50);
  header.writeUInt16LE(20, 4);
  header.writeUInt16LE(0x808, 6);
  header.writeUInt16LE(8, 8);
  header.writeUInt16LE(name.length, 26);
  const payload = Buffer.concat([header, name, packed, Buffer.from([80, 75, 7, 8]), lengths]);
  const part = Buffer.alloc(46);
  part.writeUInt32LE(0x02014b50);
  part.writeUInt16LE(20, 4);
  header.copy(part, 6, 4, 30);
  lengths.copy(part, 16);
  const end = Buffer.alloc(22);
  end.writeUInt32LE(0x06054b50);
  end.writeUInt16LE(1, 8);
  end.writeUInt16LE(1, 10);
  end.writeUInt32LE(part.length + name.length, 12);
  end.writeUInt32LE(payload.length, 16);
  return Uint8Array.from(Buffer.concat([payload, part, name, end]));
}

let ended = 0;
globalThis.nativeBoardZip = {
  ReturnStatus: { OK: 0, STREAM_END: 1 }, CompressFlushMode: { FINISH: 4 },
  createZip: async () => ({
    async inflateInit2(opts, bits) { assert.equal(bits, -15); return 0; },
    async inflate(opts, flush) {
      assert.equal(flush, 4);
      const plain = inflateRawSync(Buffer.from(opts.nextIn), { maxOutputLength: opts.availableOut });
      new Uint8Array(opts.nextOut).set(plain);
      this.totalOut = plain.length;
      return 1;
    },
    async getZStream() { return { totalOut: this.totalOut }; },
    async inflateEnd(opts) { assert.equal(opts.totalOut, undefined); ended++; }
  })
};
const { decodeBoardArchive } = await loadAdapter(
  new URL('../harmony/platform/src/main/ets/storage/BoardFiles.ts', import.meta.url), {
    '@kit.CoreFileKit': 'export const fileIo = {}',
    '@kit.BasicServicesKit': 'export const zlib = globalThis.nativeBoardZip'
  });

test('Harmony reads Android DEFLATE board data from the native stream and validates size, CRC and cleanup', async () => {
  const board = new BoardDocument();
  board.addPage();
  const json = JSON.stringify({ ...JSON.parse(board.saveBoardJson()), Version: 4, AndroidPageIndex: 0, Blobs: [] });
  const result = await decodeBoardArchive(androidBoard(json));
  const loaded = new BoardDocument();
  loaded.loadJson(result.Json);
  assert.equal(loaded.PageCount, 2);
  await assert.rejects(decodeBoardArchive(androidBoard(json, 1)), /ZIP/);
  await assert.rejects(decodeBoardArchive(androidBoard(json, 0, true)), /校验/);
  assert.equal(ended, 3);
});
