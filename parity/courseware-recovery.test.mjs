import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createHash, randomBytes, createCipheriv, createDecipheriv } from 'node:crypto';
import { stripTypeScriptTypes } from 'node:module';
import { runInNewContext } from 'node:vm';
import { InkStroke, InkPoint, StrokeAttributes } from '@inkcanvas/core';
import { CoursewareRecovery } from '../harmony/features/src/main/ets/courseware/CoursewareRecovery.ts';
import { CoursewareSession } from '../harmony/features/src/main/ets/courseware/CoursewareSession.ts';
import { canRecoverOfficeInk } from '../harmony/platform/src/main/ets/storage/OfficeInkSource.ts';

const digest = text => createHash('sha256').update(text).digest('base64url');
const key = digest('first course');
const final = 'courseware/' + key + '.json';
const pending = 'courseware/' + key + '.recovery';
const ink = () => {
  const stroke = new InkStroke(new StrokeAttributes());
  stroke.InkLayerIndex = 2;
  stroke.restorePoints([new InkPoint(10, 30, .6, 2, 0, 20, -3, true),
    new InkPoint(20, 35, .85, 3, 15, 8, 6, true)]);
  stroke.complete();
  return stroke;
};

// Run the actual ArkTS envelope code over an in-memory implementation of the Kit
// interfaces. This validates GCM arguments and packet layout, not hardware key custody.
const code = stripTypeScriptTypes(readFileSync(new URL(
  '../harmony/platform/src/main/ets/storage/CoursewareSeal.ets', import.meta.url), 'utf8')
  .replace(/^import .*$/gm, '').replaceAll('export function ', 'function '));
function storage() {
  const files = new Map();
  const state = { locked: false, full: false, noDelete: false, secret: null };
  const asset = {
    Tag: { ALIAS: 1, SECRET: 2, RETURN_TYPE: 3, ACCESSIBILITY: 4, SYNC_TYPE: 5, CONFLICT_RESOLUTION: 6 },
    ReturnType: { ALL: 0 }, Accessibility: { DEVICE_UNLOCKED: 2 }, SyncType: { NEVER: 0 },
    ConflictResolution: { THROW_ERROR: 1 }, ErrorCode: { NOT_FOUND: 24000002, DUPLICATED: 24000003 },
    querySync(request) {
      if (state.locked) throw Object.assign(new Error('Locked'), { code: 24000005 });
      assert.equal(new TextDecoder().decode(request.get(1)), 'inkcanvas.courseware.v2');
      if (state.secret === null) throw Object.assign(new Error('No key'), { code: asset.ErrorCode.NOT_FOUND });
      return [new Map([[2, state.secret.slice()]])];
    },
    addSync(attrs) {
      assert.equal(attrs.get(4), 2);
      assert.equal(attrs.get(5), 0);
      assert.equal(attrs.get(6), 1);
      assert.equal(state.secret, null);
      state.secret = attrs.get(2).slice();
    }
  };
  const util = {
    TextEncoder: { create: () => ({ encodeInto: text => new TextEncoder().encode(text) }) },
    TextDecoder: { create: () => ({ decodeToString: bytes => new TextDecoder().decode(bytes) }) },
    Base64Helper: class {
      encodeToStringSync(bytes) { return Buffer.from(bytes).toString('base64'); }
      decodeSync(text) { return Uint8Array.from(Buffer.from(text, 'base64')); }
    }
  };
  const cryptoFramework = {
    CryptoMode: { ENCRYPT_MODE: 0, DECRYPT_MODE: 1 },
    createRandom: () => ({ generateRandomSync: n => ({ data: Uint8Array.from(randomBytes(n)) }) }),
    createSymKeyGenerator: name => {
      assert.equal(name, 'AES256');
      return { convertKeySync: ({ data }) => ({ data, clearMem() { data.fill(0); } }) };
    },
    createCipher(name) {
      assert.equal(name, 'AES256|GCM|NoPadding');
      return {
        initSync(mode, key, params) {
          assert.equal(params.algName, 'GcmParamsSpec');
          const iv = params.iv.data;
          assert.equal(iv.length, 12);
          this.encrypt = mode === 0;
          this.cipher = (this.encrypt ? createCipheriv : createDecipheriv)('aes-256-gcm', key.data, iv);
          this.cipher.setAAD(params.aad.data);
          if (!this.encrypt) this.cipher.setAuthTag(params.authTag.data);
        },
        doFinalSync({ data }) {
          const blocks = [this.cipher.update(data), this.cipher.final()];
          if (this.encrypt) blocks.push(this.cipher.getAuthTag());
          return { data: Uint8Array.from(Buffer.concat(blocks)) };
        }
      };
    }
  };
  const kit = runInNewContext(code + '\n({sealCourseware, unsealCourseware})', { cryptoFramework, util, asset, Uint8Array });
  let create = true;
  return {
    files, state, digest, read: path => files.get(path) ?? null,
    replace(path, data) {
      if (state.full) return false;
      files.set(path, data);
      return true;
    },
    remove(path) { return !state.noDelete && files.delete(path); },
    seal(path, text) {
      const encoded = kit.sealCourseware(path, text, create);
      create = false;
      return encoded;
    },
    async sealLater(path, text) { return this.seal(path, text); },
    unseal(path, data) { create = false; return kit.unsealCourseware(path, data); }
  };
}

function start(vault, kind = 'pdf', allow = true) {
  const archive = new CoursewareRecovery(key, kind, vault, allow);
  archive.read();
  archive.select(true, true);
  archive.requireCount(4);
  if (archive.session.PageCount === 0) archive.session.open(4);
  archive.activate();
  return archive;
}
function legacy() {
  const session = new CoursewareSession();
  session.open(4);
  session.goto(2);
  session.Current.add(ink());
  return JSON.stringify({ count: 4, bundle: session.saveBundle() });
}

test('encrypted checkpoints preserve two pages and empty-page erasures until the durable save', async () => {
  const vault = storage();
  const first = start(vault);
  first.session.pageDocument(1).add(ink());
  assert.ok(first.save());
  const baseline = vault.read(final);
  first.session.pageDocument(1).clear();
  first.session.goto(3);
  first.session.Current.add(ink());
  assert.ok(await first.checkpoint());
  const checkpoint = vault.read(pending);
  assert.ok(checkpoint.startsWith('ICK-COURSEWARE-2:'));
  assert.doesNotMatch(checkpoint, /slide-4|Strokes|Points|courseware\//);
  assert.equal(vault.read(final), baseline);
  assert.throws(() => vault.unseal(final, checkpoint));
  assert.throws(() => vault.unseal(pending + 'x', checkpoint));
  first.stop();
  const restored = start(vault);
  assert.equal(restored.session.CurrentIndex, 3);
  assert.equal(restored.session.pageDocument(1).Count, 0);
  assert.equal(restored.session.Current.Strokes[0].InkLayerIndex, 2);
  assert.deepEqual(restored.session.Current.Strokes[0].Points[0].toArray(), ink().Points[0].toArray());
  assert.deepEqual(restored.session.ChangedPages.sort(), [1, 3]);
  assert.equal(restored.needsCheckpoint, false);
  assert.ok(restored.save());
  assert.equal(vault.read(pending), null);
  assert.equal(start(vault).session.InkChanged, false);
});

test('discard takes effect only when a new source actually commits, never on cancel or render failure', () => {
  const vault = storage();
  const first = start(vault);
  first.session.Current.add(ink());
  assert.ok(first.save());
  first.session.Current.clear();
  assert.ok(first.flush());
  const pendingBefore = vault.read(pending);
  const candidate = new CoursewareRecovery(key, 'pdf', vault, true);
  candidate.read();
  assert.equal(candidate.pendingPages, 1);
  candidate.select(false, true);
  assert.equal(vault.read(pending), pendingBefore);
  assert.equal(candidate.session.Current.Count, 1);
  candidate.activate();
  assert.equal(candidate.session.InkChanged, false);
  assert.equal(vault.read(pending), null);
});

test('restoring a last-stroke erasure is a real edit even if the manifest has no strokes', () => {
  const vault = storage();
  const a = start(vault);
  a.session.Current.add(ink());
  assert.ok(a.save());
  a.session.Current.clear();
  assert.ok(a.flush());
  const b = start(vault);
  assert.equal(b.session.Current.Count, 0);
  assert.deepEqual(b.session.ChangedPages, [0]);
  assert.equal(b.session.InkChanged, true);
  assert.ok(b.save());
  assert.equal(start(vault).session.Current.Count, 0);
});

test('a background flush, a newer stroke or leaving the document invalidates a delayed checkpoint', async () => {
  for (const action of ['flush', 'save', 'add', 'discard', 'stop', 'cancelCheckpoint']) {
    const vault = storage();
    const gate = Promise.withResolvers();
    vault.sealLater = async (path, data) => { await gate.promise; return vault.seal(path, data); };
    const archive = start(vault);
    archive.session.Current.add(ink());
    const writing = archive.checkpoint();
    if (action === 'add' || action === 'flush') archive.session.Current.add(ink());
    if (action !== 'add') archive[action]();
    const current = vault.read(pending);
    gate.resolve();
    await writing;
    assert.equal(vault.read(pending), current, action);
    if (action === 'flush') assert.equal(start(vault).session.Current.Count, 2);
    else assert.equal(current, null, action);
  }
});

test('a failed save cannot acknowledge new ink or overwrite the previous good archive', () => {
  const vault = storage();
  const archive = start(vault);
  archive.session.Current.add(ink());
  assert.ok(archive.save());
  const before = vault.read(final);
  archive.session.Current.add(ink());
  for (const fault of ['locked', 'full']) {
    vault.state[fault] = true;
    assert.equal(archive.flush(), false);
    assert.equal(archive.save(), false);
    assert.equal(archive.session.InkChanged, true);
    assert.equal(vault.read(final), before);
    assert.equal(vault.read(pending), null);
    vault.state[fault] = false;
  }
  assert.ok(archive.flush());
  vault.state.noDelete = true;
  assert.ok(archive.save());
  const retry = new CoursewareRecovery(key, 'pdf', vault, true);
  retry.read();
  assert.equal(retry.pendingPages, 0);
  assert.equal(retry.unavailable, false);
});

test('locked keys, unreadable archives, changed page counts and concurrent writers leave originals untouched', () => {
  const vault = storage();
  const first = start(vault);
  const concurrent = start(vault);
  first.session.Current.add(ink());
  assert.ok(first.save());
  const baseline = vault.read(final);
  concurrent.session.Current.add(ink());
  assert.equal(concurrent.save(), false);
  assert.equal(vault.read(final), baseline);
  vault.state.locked = true;
  const locked = start(vault);
  assert.ok(locked.unavailable && !locked.writable);
  assert.equal(locked.save(), false);
  vault.state.locked = false;
  const wrongCount = new CoursewareRecovery(key, 'pdf', vault, true);
  wrongCount.read();
  wrongCount.select(true, true);
  wrongCount.requireCount(3);
  assert.equal(wrongCount.session.PageCount, 0);
  assert.equal(wrongCount.writable, false);
  assert.equal(vault.read(final), baseline);
  vault.files.set(final, baseline.slice(0, -8));
  const broken = start(vault);
  assert.equal(broken.save(), false);
  assert.equal(vault.read(final), baseline.slice(0, -8));
});

test('invalid old manifests never turn into a new empty archive', () => {
  const valid = JSON.parse(legacy());
  const badPage = { ...valid.bundle.Pages[0], Content: '{"Version":1,"Strokes":[]}' };
  const damaged = [
    '{}', '{', JSON.stringify({ ...valid, count: 2 }),
    JSON.stringify({ ...valid, bundle: { ...valid.bundle, Pages: [] } }),
    JSON.stringify({ ...valid, bundle: { ...valid.bundle, Pages: [badPage] } }),
    JSON.stringify({ ...valid, bundle: { ...valid.bundle, Pages: [...valid.bundle.Pages, badPage] } })
  ];
  for (const old of damaged) {
    const vault = storage();
    vault.files.set(final, old);
    const archive = start(vault);
    assert.ok(archive.unavailable);
    assert.equal(archive.save(), false);
    assert.equal(vault.read(final), old);
  }
});

test('sensitive files never write new annotations automatically, even after a confirmed old archive migration', () => {
  const vault = storage();
  vault.files.set(final, legacy());
  const untouched = vault.read(final);
  const decline = new CoursewareRecovery(key, 'pdf', vault, false);
  decline.read();
  assert.equal(decline.privateLegacy, true);
  decline.select(false, false);
  decline.activate();
  assert.equal(vault.read(final), untouched);
  const accepted = start(vault, 'pdf', false);
  assert.equal(accepted.session.Current.Count, 1);
  const migrated = vault.read(final);
  assert.ok(migrated.startsWith('ICK-COURSEWARE-2:'));
  accepted.session.Current.add(ink());
  accepted.flush();
  assert.equal(accepted.save(), false);
  assert.equal(vault.read(final), migrated);
  assert.equal(vault.read(pending), null);
  const locked = storage();
  locked.files.set(final, untouched);
  locked.state.locked = true;
  const failed = start(locked, 'pdf', false);
  assert.ok(failed.unavailable && !failed.writable);
  assert.equal(failed.session.Current.Count, 1);
  assert.equal(locked.read(final), untouched);
});

test('a changed Word page or a failed render invalidates the whole stroke mapping without affecting old ink', async () => {
  const vault = storage();
  const doc = start(vault, 'docx');
  for (const page of [1, 3]) {
    doc.recordLayout(page, digest('page' + page));
    doc.session.pageDocument(page).add(ink());
  }
  assert.ok(doc.flush());
  const before = vault.read(pending);
  for (const mode of ['ok', 'reflow', 'failed']) {
    const restored = new CoursewareRecovery(key, 'docx', vault, true);
    restored.read();
    restored.select(true, true);
    await restored.verifyWord(1, digest('page1'), async page => {
      assert.equal(page, 3);
      if (mode === 'failed') throw new Error('Page not available');
      return digest(mode === 'ok' ? 'page3' : 'different page');
    });
    restored.activate();
    if (mode === 'ok') {
      assert.ok(restored.writable);
      assert.deepEqual(restored.session.ChangedPages.sort(), [1, 3]);
    } else {
      assert.equal(restored.session.PageCount, 0);
      assert.ok(restored.unavailable);
      assert.equal(restored.save(), false);
    }
    assert.equal(vault.read(pending), before);
  }
});

test('legacy Word pages require acceptance and new copies cannot erase archives with the same content', async () => {
  const vault = storage();
  vault.files.set(final, legacy());
  const first = new CoursewareRecovery(key, 'docx', vault, true);
  first.read();
  assert.ok(first.legacyWord);
  first.select(false, false);
  assert.equal(first.writable, false);
  assert.equal(first.session.PageCount, 0);
  const second = new CoursewareRecovery(key, 'docx', vault, true);
  second.read();
  assert.equal(second.attachCopy(new CoursewareSession()), false);
  second.select(false, true);
  await second.verifyWord(2, digest('page2'), async () => { throw new Error('unexpected page'); });
  second.activate();
  assert.equal(second.session.pageDocument(2).Count, 1);
  assert.ok(second.save());
  assert.ok(vault.read(final).startsWith('ICK-COURSEWARE-2:'));
});

test('editable PDF identities and order must agree before prior deletions or ink can be applied', () => {
  const vault = storage();
  function open(ids) {
    const archive = new CoursewareRecovery(key, 'pdf', vault, true);
    archive.read();
    archive.select(true, true);
    archive.requireCount(4);
    archive.requirePdfInk(ids);
    return archive;
  }
  const original = open(['0/a', '0/b']);
  original.session.open(4);
  original.activate();
  original.session.Current.add(ink());
  assert.ok(original.save());
  const old = vault.read(final);
  assert.equal(open(['0/a', '0/b']).session.Current.Count, 1);
  for (const ids of [['0/b', '0/a'], ['1/a', '0/b'], ['0/a'], null]) {
    const mismatch = open(ids);
    assert.equal(mismatch.writable, false);
    assert.equal(mismatch.session.PageCount, 0);
    assert.equal(vault.read(final), old);
  }
});

test('checkpoint pages refresh when edited, erased or reopened at the same revision', () => {
  const session = new CoursewareSession();
  session.open(4);
  session.Current.add(ink());
  session.pageDocument(3).add(ink());
  const first = session.saveBundle(true);
  assert.deepEqual(session.saveBundle(true), first);
  session.Current.Strokes[0].InkLayerIndex = 4;
  session.Current.touch();
  session.pageDocument(3).clear();
  const changed = session.saveBundle(true);
  assert.equal(changed.Pages.length, 1);
  assert.notEqual(changed.Pages[0].Content, first.Pages[0].Content);
  const other = ink();
  other.InkLayerIndex = 6;
  session.open(4);
  session.Current.add(other);
  const fresh = session.saveBundle(true);
  assert.notEqual(fresh.Pages[0].Content, first.Pages[0].Content);
  assert.deepEqual(fresh, session.saveBundle());
});

test('failed flush, short write or rename never publishes a partial encrypted file', () => {
  const ark = name => stripTypeScriptTypes(readFileSync(new URL(
    '../harmony/platform/src/main/ets/storage/' + name, import.meta.url), 'utf8')
    .replace(/^(?:import .*|@Concurrent)\r?$/gm, '').replace(/^export /gm, ''));
  const source = ark('StorageService.ts') + '\n' + ark('CoursewareVault.ets');
  const records = storage();
  const next = records.seal(final, '一份待写的归档');
  for (const fault of ['short', 'fsync', 'close', 'rename', null]) {
    const events = [];
    const path = 'sandbox/' + final;
    const files = new Map([[path, 'previous']]);
    const call = name => {
      events.push(name);
      if (name === fault) throw new Error(name);
    };
    const fileIo = {
      OpenMode: { CREATE: 1, TRUNC: 2, READ_WRITE: 4 },
      accessSync: file => files.has(file) || file === 'sandbox/courseware',
      openSync(file) { assert.equal(file, path + '.tmp'); return { fd: file }; },
      writeSync(file, buffer) {
        call('write');
        files.set(file, new TextDecoder().decode(buffer));
        return fault === 'short' ? 1 : buffer.byteLength;
      },
      fsyncSync() { call('fsync'); },
      closeSync() { call('close'); },
      renameSync(file, to) { call('rename'); files.set(to, files.get(file)); files.delete(file); },
      unlinkSync: file => files.delete(file),
      statSync: file => ({ size: files.get(file).length }),
      readTextSync: file => files.get(file)
    };
    const util = { TextEncoder: { create: () => ({ encodeInto: text => new TextEncoder().encode(text) }) } };
    const vault = runInNewContext(source + '\nnew CoursewareVault(new StorageService("sandbox"))',
      { fileIo, util, hilog: { error() {} } });
    assert.equal(vault.replace(final, next), fault === null);
    assert.equal(vault.read(final), fault === null ? next : 'previous');
    assert.equal(files.size, 1);
    if (!fault) assert.deepEqual(events, ['write', 'fsync', 'close', 'rename']);
  }
});

test('a leftover draft from a different durable revision cannot overwrite newer ink', () => {
  const vault = storage();
  const first = start(vault);
  first.session.Current.add(ink());
  assert.ok(first.save());
  first.session.Current.add(ink());
  assert.ok(first.flush());
  const old = vault.read(pending);
  assert.ok(first.save());
  first.session.pageDocument(3).add(ink());
  assert.ok(first.save());
  const latest = vault.read(final);
  vault.files.set(pending, old);
  const conflict = start(vault);
  assert.ok(conflict.unavailable && !conflict.writable);
  assert.equal(conflict.session.pageDocument(3).Count, 1);
  assert.equal(conflict.discard(), false);
  assert.equal(conflict.save(), false);
  assert.equal(vault.read(final), latest);
  assert.equal(vault.read(pending), old);
});

test('missing device keys and invalid size cannot trigger an unencrypted replacement', () => {
  const vault = storage();
  const first = start(vault);
  first.session.Current.add(ink());
  assert.ok(first.flush());
  const previous = vault.read(pending);
  const secret = vault.state.secret;
  vault.state.secret = null;
  assert.equal(start(vault).writable, false);
  first.session.Current.add(ink());
  assert.equal(first.flush(), false);
  assert.equal(vault.state.secret, null);
  assert.equal(vault.read(pending), previous);
  vault.state.secret = secret;
  assert.equal(start(vault).session.Current.Count, 1);
  assert.throws(() => vault.seal(final, 'x'.repeat(24 * 1024 * 1024 + 1)), /archive size/);
  assert.equal(vault.read(pending), previous);
});

function source(kind, bytes) {
  return canRecoverOfficeInk(kind, bytes.length, (offset, count) => bytes.subarray(offset, offset + count));
}

test('the Android and Harmony acceptance fixtures can all keep local ink', () => {
  const root = new URL('../shared/courseware/fixtures/', import.meta.url);
  const fixtures = JSON.parse(readFileSync(new URL('manifest.json', root)));
  assert.equal(fixtures.length, 8);
  for (const item of fixtures) {
    const bytes = readFileSync(new URL(item.name, root));
    assert.ok(source(item.name.split('.').at(-1), bytes), item.name);
  }
});

function cfb(word) {
  // Same split UserEditAtom and mini-stream positions as Android PageInkRecoveryTest.
  const file = Buffer.alloc(12 * 512);
  const u16 = (at, n) => file.writeUInt16LE(n, at);
  const u32 = (at, n) => file.writeUInt32LE(n >>> 0, at);
  u32(0, 0xe011cfd0); u32(4, 0xe11ab1a1); u16(28, 0xfffe); u16(30, 9); u16(32, 6);
  u32(44, 1); u32(48, 1); u32(56, 4096); u32(76, 0); u32(516, -2);
  function entry(offset, type, name, sector, length) {
    file.write(name, offset, 'utf16le'); u16(offset + 64, 2 * (name.length + 1));
    file[offset + 66] = type; u32(offset + 116, sector); u32(offset + 120, length);
  }
  entry(1024, 5, 'Root Entry', 2, 512);
  entry(1152, 2, word ? 'WordDocument' : 'Current User', word ? 2 : 1, word ? 4096 : 64);
  if (word) u16(1536, 0xa5ec);
  else {
    u32(1600, 0x0ff60000); u32(1608, 20); u32(1612, 0xe391c05f); u32(1616, 508);
    entry(1280, 2, 'PowerPoint Document', 3, 4096);
    u32(512 + 3 * 4, 6); u32(2048 + 508, 0x0ff50000); u32(3584, 0x1c);
  }
  return file;
}

test('ambiguous Office packages and the PowerPoint 2002 encrypted-header exception disable local recovery', () => {
  assert.equal(source('docx', cfb(true)), false);
  assert.equal(source('pptx', Buffer.alloc(1024)), false);
  for (const kind of ['doc', 'ppt', 'pps']) {
    const word = kind === 'doc';
    const file = cfb(word);
    assert.equal(source(kind, file), true, kind);
    const cycle = Buffer.from(file);
    cycle.writeUInt32LE(1, 516);
    assert.equal(source(kind, cycle), false);
    if (!word) {
      file.writeUInt32LE(0x20, 3584);
      assert.equal(source(kind, file), false);
      file.writeUInt32LE(0x1c, 3584);
      file.writeUInt32LE(0xf3d1c4df, 1612);
    } else file.writeUInt16LE(0x100, 1546);
    assert.equal(source(kind, file), false);
  }
});
