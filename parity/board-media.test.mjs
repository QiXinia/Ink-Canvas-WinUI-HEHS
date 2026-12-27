import test from 'node:test';
import assert from 'node:assert/strict';
import { loadAdapter } from './node/arkts-adapter.mjs';

let info, exif, movie, failure;
const calls = [];
const content = Uint8Array.of(5, 12, 7, 63, 41);
const io = globalThis.boardMediaIO = {
  OpenMode: { READ_ONLY: 1 },
  async open() { this.pos = 0; return { fd: 7 }; },
  async stat() { return { size: content.length }; },
  async read(fd, buffer, options) {
    if (failure === 'truncated' && this.pos) return 0;
    const part = content.subarray(this.pos, this.pos + Math.min(2, options.length));
    new Uint8Array(buffer).set(part);
    this.pos += part.length;
    return part.length;
  },
  async close() { calls.push('close'); }
};
globalThis.boardTestImages = {
  PropertyKey: { ORIENTATION: 'Orientation' },
  createImageSource(bytes) {
    assert.deepEqual(new Uint8Array(bytes), content);
    return {
      async getImageInfo() { return info; },
      async getImageProperty() { return exif; },
      async createPixelMap(options) {
        calls.push(options.desiredSize);
        return { async rotate(angle) { calls.push(angle); }, async flip(x, y) { calls.push([x, y]); },
          async release() { calls.push('release-pixels'); } };
      },
      async release() { calls.push('release-image'); }
    };
  },
  createImagePacker() {
    return {
      async packing(map, options) {
        if (failure === 'packing') throw new Error('packing');
        calls.push(options.format);
        return Uint8Array.of(65, 66).buffer;
      },
      async release() { calls.push('release-packer'); }
    };
  }
};
globalThis.boardTestMedia = {
  async createAVMetadataExtractor() {
    return { async fetchMetadata() {
      assert.deepEqual(this.fdSrc, { fd: 7, offset: 0, length: 5 });
      return movie;
    }, async release() { calls.push('release-video'); } };
  }
};
const { readBoardPhoto, readBoardMovie, fitBoardMedia } = await loadAdapter(
  new URL('../harmony/platform/src/main/ets/media/BoardMedia.ets', import.meta.url), {
    '@kit.CoreFileKit': 'export const fileIo = globalThis.boardMediaIO;',
    '@kit.ImageKit': 'export const image = globalThis.boardTestImages;',
    '@kit.MediaKit': 'export const media = globalThis.boardTestMedia;'
  });
test.beforeEach(() => { calls.length = 0; exif = ''; failure = ''; });

test('preserves JPEG bytes and dimensions without recompressing small photos', async () => {
  info = { size: { width: 450, height: 900 }, mimeType: 'image/jpeg' };
  const photo = await readBoardPhoto('photo', 1080, 100);
  assert.deepEqual(photo, { data: Buffer.from(content).toString('base64'), type: 'image/jpeg', extension: 'jpg',
    width: 450, height: 900, bytes: 5 });
  assert.deepEqual(calls, ['close', 'release-image']);
  assert.equal(io.pos, content.length);
});

test('normalizes EXIF orientation names and numbers while keeping portrait proportions', async () => {
  info = { size: { width: 4000, height: 3000 }, mimeType: 'image/heif' };
  exif = 'Right-top';
  const photo = await readBoardPhoto('heif', 1080, 100);
  assert.deepEqual(photo, { data: 'QUI=', type: 'image/jpeg', extension: 'jpg', width: 810, height: 1080, bytes: 2 });
  assert.deepEqual(calls, ['close', { width: 1080, height: 810 }, 90, 'image/jpeg', 'release-packer', 'release-pixels', 'release-image']);
  calls.length = 0;
  exif = '5';
  info.mimeType = 'image/webp';
  const mirrored = await readBoardPhoto('mirrored', 0, 100);
  assert.equal(mirrored.type, 'image/png');
  assert.equal(mirrored.height, 4000);
  assert.deepEqual(calls.slice(2, 4), [[true, false], 270]);
});

test('video metadata determines type and visible dimensions, including a quarter turn', async () => {
  movie = { videoWidth: '1920', videoHeight: '1080', videoOrientation: '270', mimeType: 'video/quicktime' };
  const clip = await readBoardMovie('clip', 100);
  assert.equal(clip.extension, 'mov');
  assert.equal(clip.type, 'video/quicktime');
  assert.equal(clip.width, 1080);
  assert.equal(clip.height, 1920);
  assert.deepEqual(calls, ['release-video', 'close']);
  movie.mimeType = 'audio/mp4';
  await assert.rejects(readBoardMovie('clip', 100));
});

test('failed imports release every resource and reject incomplete or over-budget data', async () => {
  info = { size: { width: 4000, height: 3000 }, mimeType: 'image/png' };
  failure = 'packing';
  await assert.rejects(readBoardPhoto('bad', 1080, 100), /packing/);
  assert.deepEqual(calls.slice(-3), ['release-packer', 'release-pixels', 'release-image']);
  failure = 'truncated';
  await assert.rejects(readBoardPhoto('missing', 0, 100));
  assert.equal(calls.at(-1), 'close');
  failure = '';
  await assert.rejects(readBoardMovie('large', 4));
  assert.equal(io.pos, 0);
  assert.equal(calls.at(-1), 'close');
});

test('media is centered on the visible world coordinates and respects board zoom', () => {
  const box = fitBoardMedia(900, 1600, -240, 1500, 1280, 800, 2);
  assert.equal(box.left + box.width / 2, -240);
  assert.equal(box.top + box.height / 2, 1500);
  assert.equal(box.width / box.height, 9 / 16);
  assert.equal(box.height * 2, 560);
});
