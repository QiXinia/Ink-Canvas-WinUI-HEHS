import assert from 'node:assert/strict';
import test from 'node:test';
import { loadAdapter } from './node/arkts-adapter.mjs';

const entries = new Map();
const handles = new Map();
let nextInode = 10n;
let nextHandle = 12;
const state = { choices: [], pickerCalls: [], capabilities: true, rollbackFails: false, readName: true };
const OpenMode = { READ_ONLY: 0, CREATE: 1, WRITE_ONLY: 2 };
const put = (path, bytes, extra = {}) => entries.set(path,
  { path, bytes: Buffer.from(bytes), regular: true, inode: nextInode++, touched: 1, ...extra });
const fileAt = key => {
  const file = typeof key === 'number' ? handles.get(key)?.file : entries.get(key);
  if (file === undefined) throw new Error('not found');
  return file;
};
const fileIo = { OpenMode, WhenceType: { SEEK_SET: 0 },
  async open(path, flags) {
    if (!entries.has(path) && flags & OpenMode.CREATE) put(path, []);
    const file = fileAt(path);
    if (flags === OpenMode.READ_ONLY && file.writeOnly) throw new Error('write-only URI');
    const fd = nextHandle++;
    handles.set(fd, { file, at: 0 });
    return { fd };
  },
  async close({ fd }) { handles.delete(fd); },
  async stat(key) {
    const f = fileAt(key);
    return { ino: f.inode, size: f.bytes.length, mtime: f.touched, ctime: f.touched, isFile: () => f.regular };
  },
  lseek(fd, at, from) { assert.equal(from, 0); handles.get(fd).at = at; return at; },
  async copyFile(src, dst) {
    const to = fileAt(dst);
    const from = fileAt(src);
    if (state.rollbackFails && to.path === 'file://docs/output.pdf' &&
      typeof src === 'string' && src.endsWith('.bak')) throw new Error('rollback unavailable');
    const tail = state.copyKeepsTail ? to.bytes.subarray(from.bytes.length) : Buffer.alloc(0);
    to.bytes = Buffer.concat([from.bytes, tail]);
    to.touched++;
  },
  async read(fd, data, options) {
    const handle = handles.get(fd);
    const bytes = handle.file.bytes.subarray(handle.at, handle.at + Math.min(2, options.length));
    new Uint8Array(data).set(bytes);
    handle.at += bytes.length;
    state.onRead?.();
    return bytes.length;
  },
  async write(fd, data) {
    const handle = handles.get(fd);
    const f = handle.file;
    const fail = state.partialFailure && f.path.startsWith('file:');
    const count = fail ? 1 : data.byteLength;
    const output = Buffer.alloc(Math.max(f.bytes.length, handle.at + count));
    f.bytes.copy(output);
    Buffer.from(data).copy(output, handle.at, 0, count);
    handle.at += count;
    f.bytes = output;
    f.touched++;
    if (fail) throw new Error('short write');
    return count;
  },
  async truncate(fd, size) {
    const f = fileAt(fd);
    f.bytes = f.bytes.subarray(0, size);
    f.touched++;
  },
  async fsync(fd) {
    if (state.fsyncFailure === fileAt(fd)) {
      state.fsyncFailure = null;
      throw new Error('sync failed');
    }
  },
  async unlink(path) { entries.delete(path); }
};
const kit = { fileIo,
  fileUri: { FileUri: class {
    constructor(uri) {
      if (!state.readName) throw new Error('name unavailable');
      this.name = decodeURIComponent(uri.split('/').at(-1));
    }
  } },
  picker: { DocumentViewPicker: class {
    constructor(context) { assert.equal(context.cacheDir, '/private-cache'); }
    async save(options) { state.pickerCalls.push(options); state.onChoice?.(); return state.choices; }
  } }
};
globalThis.harmonyPickedFileKit = kit;
globalThis.canIUse = name => name === 'SystemCapability.FileManagement.UserFileService.FolderSelection' && state.capabilities;
const kitSource = 'export const { fileIo, fileUri, picker } = globalThis.harmonyPickedFileKit;';
const io = await loadAdapter(new URL('../harmony/platform/src/main/ets/storage/DocumentIO.ts', import.meta.url),
  { '@kit.CoreFileKit': kitSource });
globalThis.harmonyCommitPickedDocument = io.commitPickedDocument;
globalThis.harmonyPickedDocumentRecoveryError = io.PickedDocumentRecoveryError;
const { savePickedDocument } = await loadAdapter(new URL('../harmony/entry/src/main/ets/pages/DocumentSavePicker.ets', import.meta.url),
  { '@kit.CoreFileKit': kitSource, '@kit.AbilityKit': 'export const common = {};',
    '@inkcanvas/platform': `export const commitPickedDocument = globalThis.harmonyCommitPickedDocument;
      export const PickedDocumentRecoveryError = globalThis.harmonyPickedDocumentRecoveryError;` });

const context = { cacheDir: '/private-cache' };
const board = { name: 'board.icink', extension: '.icink', type: 'ICINK', output: Uint8Array.of(2, 7, 1), original: null };
const backups = () => [...entries.keys()].filter(path => path.endsWith('.bak'));
const noConfirm = () => assert.fail('a new or ineligible target should never prompt');

test('Harmony refuses to write selected PNG data if the selection is superseded in the picker or during replacement', async () => {
  let current = true;
  const request = { name: 'selection.png', extension: '.png', type: 'PNG image', output: Uint8Array.of(137, 80, 78, 71),
    original: null, isCurrent: () => current };
  state.choices = ['file://docs/selection.png'];
  state.onChoice = () => { current = false; };
  try {
    assert.equal(await savePickedDocument(context, request, noConfirm), false);
    assert.equal(entries.has(state.choices[0]), false);
  } finally { delete state.onChoice; }
  put(state.choices[0], [10, 20, 30]);
  current = true;
  assert.equal(await savePickedDocument(context, request, async () => { current = false; return true; }), false);
  assert.deepEqual([...fileAt(state.choices[0]).bytes], [10, 20, 30]);
  current = true;
  state.onRead = () => { current = false; };
  try {
    assert.equal(await savePickedDocument(context, request, async () => true), false);
    assert.deepEqual([...fileAt(state.choices[0]).bytes], [10, 20, 30]);
    assert.deepEqual(backups(), []);
  } finally { delete state.onRead; }
});

test('Harmony passes a board or page name and one type without prompting on empty or unnamed write-only targets', async () => {
  state.choices = ['file://docs/renamed.icink'];
  put(state.choices[0], [], { writeOnly: true });
  assert.ok(await savePickedDocument(context, board, noConfirm));
  assert.deepEqual(state.pickerCalls.at(-1), { newFileNames: ['board.icink'], fileSuffixChoices: ['ICINK|.icink'],
    autoCreateEmptyFile: false });
  assert.deepEqual([...fileAt(state.choices[0]).bytes], [2, 7, 1]);

  state.readName = false;
  state.capabilities = false;
  try {
    state.choices = ['file://docs/opaque-73'];
    put(state.choices[0], [], { writeOnly: true });
    assert.ok(await savePickedDocument(context, { ...board, name: 'page.icink' }, noConfirm));
    assert.deepEqual(state.pickerCalls.at(-1), { newFileNames: ['page.icink'], fileSuffixChoices: ['ICINK|.icink'] });
    assert.deepEqual([...fileAt(state.choices[0]).bytes], [2, 7, 1]);
  } finally { state.readName = state.capabilities = true; }
});

test('Harmony protects against an invalid name, a directory, an original PDF alias, and unusable replacement grants', async () => {
  const existing = [3, 4, 5];
  for (const name of ['notes.pdf', '.icink', ' %20.icink']) {
    state.choices = ['file://docs/' + name];
    put(state.choices[0], existing);
    await assert.rejects(savePickedDocument(context, board, noConfirm));
    assert.deepEqual([...fileAt(state.choices[0]).bytes], existing);
  }
  state.choices = ['file://docs/folder.icink'];
  put(state.choices[0], [], { regular: false });
  await assert.rejects(savePickedDocument(context, board, noConfirm));
  state.choices = ['file://docs/write-only.icink'];
  put(state.choices[0], existing, { writeOnly: true });
  await assert.rejects(savePickedDocument(context, board, noConfirm));
  assert.deepEqual([...fileAt(state.choices[0]).bytes], existing);
  state.readName = false;
  try {
    state.choices = ['file://docs/opaque-filled'];
    put(state.choices[0], existing);
    await assert.rejects(savePickedDocument(context, board, noConfirm));
    assert.deepEqual([...fileAt(state.choices[0]).bytes], existing);
  } finally { state.readName = true; }
  state.choices = ['file://docs/pdf-alias.pdf'];
  put(state.choices[0], existing);
  await assert.rejects(savePickedDocument(context, { ...board, extension: '.pdf', type: 'PDF',
    original: { uri: 'file://docs/source.pdf', fileId: fileAt(state.choices[0]).inode.toString() } }, noConfirm));
  assert.deepEqual([...fileAt(state.choices[0]).bytes], existing);
  state.choices = [];
  assert.equal(await savePickedDocument(context, board, noConfirm), false);
  state.choices = ['file://docs/one.icink', 'file://docs/two.icink'];
  assert.equal(await savePickedDocument(context, board, noConfirm), false);
  assert.deepEqual(backups(), []);
  assert.equal(handles.size, 0);
});

test('Harmony protects confirmed replacements with a backup and refuses a file changed during confirmation', async () => {
  const uri = 'file://docs/selected.icink';
  const original = [5, 4, 3, 2, 1];
  state.choices = [uri];
  put(uri, original);
  const ask = result => name => { assert.equal(name, 'selected.icink'); return result; };
  assert.equal(await savePickedDocument(context, board, ask(false)), false);
  assert.deepEqual([...fileAt(uri).bytes], original);
  assert.ok(await savePickedDocument(context, board, ask(true)));
  assert.deepEqual([...fileAt(uri).bytes], [2, 7, 1]);
  assert.deepEqual(backups(), []);
  await assert.rejects(savePickedDocument(context, board, () => {
    fileAt(uri).touched++;
    fileAt(uri).bytes = Buffer.from(original);
    return true;
  }));
  assert.deepEqual([...fileAt(uri).bytes], original);

  state.partialFailure = true;
  try {
    await assert.rejects(savePickedDocument(context, board, ask(true)), /short write/);
    assert.deepEqual([...fileAt(uri).bytes], original);
    assert.deepEqual(backups(), []);
  } finally { state.partialFailure = false; }
  assert.equal(handles.size, 0);
});

test('Harmony restores the chosen destination after a failed PDF sync and retains the backup if rollback is unavailable', async () => {
  const uri = 'file://docs/output.pdf';
  state.choices = [uri];
  put('/private-cache/prepared.pdf', [6, 7, 8, 9]);
  const original = [3, 2, 1];
  put(uri, original);
  const request = { ...board, extension: '.pdf', type: 'PDF|文档', output: '/private-cache/prepared.pdf' };
  state.copyKeepsTail = true;
  try {
    put(uri, [1, 2, 3, 4, 5, 6]);
    assert.ok(await savePickedDocument(context, request, () => true, noConfirm));
    assert.deepEqual([...fileAt(uri).bytes], [6, 7, 8, 9]);
    put(uri, original);
    state.fsyncFailure = fileAt(uri);
    await assert.rejects(savePickedDocument(context, request, () => true, noConfirm), /sync failed/);
    assert.deepEqual([...fileAt(uri).bytes], original);
    assert.deepEqual(backups(), []);
    state.fsyncFailure = fileAt(uri);
    state.rollbackFails = true;
    assert.equal(await savePickedDocument(context, request, () => true, name => {
      assert.equal(name, 'output.pdf');
      return false;
    }), false);
    assert.equal(backups().length, 1);
    assert.deepEqual([...fileAt(backups()[0]).bytes], original);
    entries.delete(backups()[0]);

    const recovery = 'file://docs/user-recovery.pdf';
    put(uri, original);
    state.fsyncFailure = fileAt(uri);
    assert.equal(await savePickedDocument(context, request, () => true, name => {
      assert.equal(name, 'output.pdf');
      state.choices = [recovery];
      return true;
    }), false);
    assert.deepEqual([...fileAt(recovery).bytes], original);
    assert.deepEqual(state.pickerCalls.at(-1).newFileNames, ['recovered-output.pdf']);
    assert.deepEqual(state.pickerCalls.at(-1).fileSuffixChoices, ['PDF 文档|.pdf']);
    assert.deepEqual(backups(), []);
  } finally { state.rollbackFails = state.copyKeepsTail = false; }
  assert.equal(handles.size, 0);
});
