// Generated test fixtures only. The desktop driver creates each source pair.
import assert from 'node:assert/strict';
import { readFile, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { inflateRawSync } from 'node:zlib';
import { BoardArchive } from '../harmony/core/src/main/ets/persistence/BoardArchive.ts';
import { readBoardZip, writeBoardZip } from '../harmony/core/src/main/ets/persistence/BoardZip.ts';
import { BoardDocument } from '../harmony/features/src/main/ets/board/BoardDocument.ts';
import { ENB_EXPANDED_BYTES, ENB_MAX_ENTRIES, readEnb, writeEnb } from '../harmony/entry/src/main/ets/pages/EnbModel.ts';
import { slideSemantics, slidesFixture, testIo } from './node/enb-fixture.mjs';

const [mode, directory] = process.argv.slice(2);
if (!directory || !['prepare', 'check'].includes(mode)) throw new Error('Run android/check-board-interop.ps1');
const path = name => join(directory, name);
const inflate = async (bytes, length) => inflateRawSync(bytes, { maxOutputLength: length + 1 });

async function readNative(name) {
  const archive = await BoardArchive.load(await readFile(path(name)), inflate);
  const board = new BoardDocument();
  board.loadJson(archive.Json);
  const pack = board.toPack(board.Pages.map((_, i) => i));
  assert.deepEqual(slideSemantics(pack), slidesFixture.slides, name);
  for (const page of pack.Pages) assert.deepEqual(page.Viewport, slidesFixture.viewport, name);
  return pack;
}

if (mode === 'prepare') {
  await readNative('windows-slides.icink');
  const entries = await readBoardZip(await readFile(path('windows-slides.enb')), inflate, '', ENB_EXPANDED_BYTES, ENB_MAX_ENTRIES);
  const board = new BoardDocument();
  board.loadPack(readEnb(entries, testIo()));
  for (const page of board.Pages) page.Viewport = slidesFixture.viewport.slice();
  const pack = board.toPack(board.Pages.map((_, i) => i));
  assert.deepEqual(slideSemantics(pack), slidesFixture.slides);
  await writeFile(path('harmony-slides.icink'), BoardArchive.save(pack));
  await readNative('harmony-slides.icink');
  console.log('PASS Harmony loaded Windows ENB and ICINK and saved native slides');
} else {
  for (const origin of ['windows', 'harmony']) {
    const base = 'android-from-' + origin + '-slides';
    const pack = await readNative(base + '.icink');
    assert.deepEqual(pack.Pages.map(page => page.Strokes.length), [1, 0, 0]);
    assert.deepEqual(pack.Pages[0].Strokes[0].Points.map(point => point.slice(0, 3)), [[-22, 50, .25], [80, 100, .75]]);
    const parts = writeEnb(pack, testIo());
    assert.deepEqual(slideSemantics(readEnb(parts, testIo())), slidesFixture.slides);
    await writeFile(path(base + '.enb'), writeBoardZip(parts));
    console.log('PASS Harmony read ' + base + '.icink and exported ENB');
  }
}
