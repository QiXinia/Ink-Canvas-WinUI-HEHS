import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import test from 'node:test';
import { VIEW_DOCUMENT, SHARE_DOCUMENT, incomingFileLabel, parseIncomingFile, parseSharedFile, pendingDocument } from
  '../harmony/entry/src/main/ets/pages/IncomingCourseware.ts';

const own = 'hehs.inkcanvas.qiqi';
const type = own + '.enb';
const mime = 'application/vnd.inkcanvas.enb';
const root = new URL('../harmony/entry/src/main/', import.meta.url);
const source = file => readFileSync(new URL(file, root), 'utf8');
const base = 'file://docs/storage/Downloads/';
const uri = base + 'Word%20lesson.ENB';
const received = { format: 'enb', uri };

test('Harmony registers only ENB identities for the board file system routes', () => {
  const profile = JSON.parse(source('resources/rawfile/arkdata/utd/utd.json5'));
  assert.deepEqual(profile.UniformDataTypeDeclarations.map(entry => [entry.TypeId, entry.BelongingToTypes,
    entry.FilenameExtensions, entry.MIMETypes]), [[type, ['general.file'], ['.enb'], [mime, 'application/x-enb']]]);
  const entry = JSON.parse(source('module.json5').replace(/^\s*\/\/.*$/gm, '')).module.abilities
    .find(ability => ability.name === 'EntryAbility');
  const view = entry.skills.filter(skill => skill.actions.includes(VIEW_DOCUMENT)).flatMap(skill => skill.uris);
  for (const value of [type, mime, 'application/x-enb']) {
    assert.ok(view.some(spec => spec.scheme === 'file' && spec.type === value && spec.linkFeature === 'FileOpen'));
  }
  const share = entry.skills.filter(skill => skill.actions.includes(SHARE_DOCUMENT)).flatMap(skill => skill.uris);
  assert.deepEqual(share.filter(spec => spec.utd === type), [{ scheme: 'file', utd: type, maxFileSupported: 1 }]);
  assert.ok(!view.concat(share).some(spec => ['*/*', 'application/*', 'application/zip', 'application/octet-stream',
    'general.file', 'general.archive', 'general.zip'].includes(spec.type ?? spec.utd)));
});

test('Harmony ENB inbound grants preserve URI and require the exact declaration or untyped ENB extension', () => {
  const direct = (target, hint = '', flags = 1, action = VIEW_DOCUMENT) => parseIncomingFile(action, target, hint, flags, own);
  for (const hint of ['', type, mime, 'application/x-enb; charset=binary']) assert.deepEqual(direct(uri, hint), received);
  const opaque = base + '6114';
  assert.deepEqual(direct(opaque, type), { format: 'enb', uri: opaque });
  assert.equal(incomingFileLabel(JSON.stringify(direct(opaque, mime))), '6114.enb');
  assert.equal(incomingFileLabel(JSON.stringify(received)), 'Word lesson.ENB');
  assert.deepEqual(parseSharedFile(uri, type, 1, own), received);
  assert.deepEqual(pendingDocument(JSON.stringify(received), own), received);
  for (const invalid of [base + 'board.zip', base + 'board.enb.zip', base + 'folder%2Fboard.enb', base + '%2e%2e/board.enb',
    'https://example.test/board.enb', 'file://' + own + '/board.enb', base + 'board.enb?other=1']) {
    assert.equal(direct(invalid, type), null);
    assert.equal(parseSharedFile(invalid, type, 1, own), null);
  }
  for (const hint of ['general.zip', 'application/zip', 'application/octet-stream', 'application/pdf', ';parameter=x']) {
    assert.equal(direct(uri, hint), null);
    assert.equal(parseSharedFile(uri, hint, 1, own), null);
  }
  assert.equal(direct(uri, type, 2), null);
  assert.equal(direct(uri, type, 1, SHARE_DOCUMENT), null);
  assert.equal(parseSharedFile(uri, type, 2, own), null);
  assert.equal(pendingDocument(JSON.stringify({ uri: base + 'board.zip', format: 'enb' }), own), null);
});

function compileClass(file, name, methods) {
  const ink = source(file);
  const text = methods ? methods.map(method => {
    const start = ink.search(new RegExp('^  (private )?(async )?' + method + '\\(', 'm'));
    const end = ink.indexOf('\n  }', start);
    assert.ok(start >= 0 && end > start, method);
    return ink.slice(start, end + 4);
  }).join('\n') : ink.slice(ink.indexOf(`export default class ${name}`)).replace('export default ', '');
  return stripTypeScriptTypes(methods ? `class ${name} {\n${text}\n}` : text) + `\nreturn ${name};`;
}

const tick = () => new Promise(resolve => setImmediate(resolve));
function defer() {
  let resolve;
  const promise = new Promise(done => { resolve = done; });
  return { promise, resolve };
}

test('Harmony EntryAbility consumes an explicitly granted single ENB and ignores stale or mixed ShareKit results', async () => {
  const storage = new Map();
  const old = defer();
  const records = want => ({ getRecords: () => want.records });
  const AppStorage = { get: key => storage.get(key), setOrCreate: (key, value) => storage.set(key, value) };
  const systemShare = { getSharedData: want => want.delayed ? old.promise : Promise.resolve(records(want)) };
  const args = { UIAbility: class { context = { abilityInfo: { bundleName: own } }; },
    AppStorage, systemShare, VIEW_DOCUMENT, SHARE_DOCUMENT, parseIncomingFile, parseSharedFile,
    DEBUG: false, canIUse: () => true };
  const Ability = new Function(...Object.keys(args), compileClass('ets/entryability/EntryAbility.ets', 'EntryAbility'))(...Object.values(args));
  const host = new Ability();
  host.onNewWant({ action: SHARE_DOCUMENT, flags: 1, delayed: true });
  host.onNewWant({ action: VIEW_DOCUMENT, uri, type, flags: 1 });
  assert.deepEqual(JSON.parse(storage.get('incomingCourseware')), received);
  old.resolve(records({ records: [{ uri: base + 'old.enb', utd: type }] }));
  await tick();
  assert.deepEqual(JSON.parse(storage.get('incomingCourseware')), received);
  const newer = base + 'new.enb';
  host.onNewWant({ action: SHARE_DOCUMENT, flags: 1, records: [{ uri: newer, utd: type }] });
  await tick();
  assert.deepEqual(JSON.parse(storage.get('incomingCourseware')), { uri: newer, format: 'enb' });
  host.onNewWant({ action: SHARE_DOCUMENT, flags: 1, records: [{ uri, utd: type }, { uri: newer, utd: type }] });
  await tick();
  assert.deepEqual(JSON.parse(storage.get('incomingCourseware')), { uri: newer, format: 'enb' });
});

const panel = compileClass('ets/pages/Index.ets', 'BoardPage', ['receiveDocument', 'readEnbBoard', 'openIncomingEnb',
  'confirmBoardReplacement', 'applyBoardDocument', 'onBackPress']);
function workspace(readEnbFile, confirm = async () => ({ index: 1 })) {
  const main = { Pages: [{ HasContent: true }], PageCount: 1 };
  const side = { Pages: [{ HasContent: true }], PageCount: 1 };
  const archive = { SideJson: 'original' };
  const toasts = [];
  const dialogs = [];
  const ops = [];
  const args = {
    readEnbFile, incomingFileLabel, pendingDocument, BoardDocument: class { loadPack(pack) { this.pack = pack; } },
    promptAction: { showToast: msg => toasts.push(msg.message) }, desktopToolbar: { close: () => ops.push('close toolbar') }, t: key => key
  };
  const Host = new Function(...Object.keys(args), panel)(...Object.values(args));
  const host = Object.assign(new Host(), {
    incomingCourseware: '', storage: {}, mainBoard: main, board: side, sideBoard: side, boardArchive: archive, desktopToolbarOpen: true,
    canReceiveDocument: () => !host.boardFileBusy, writingInProgress: () => false,
    workspaceHasContent: () => true, incomingChanged: () => {},
    prepareBoardInsertion: async () => { ops.push('leave document'); return true; },
    releaseBoardPixelMaps: () => ops.push('release photos'), syncBoard: () => ops.push('sync'),
    getUIContext: () => ({ getHostContext: () => ({ abilityInfo: { bundleName: own } }),
      getPromptAction: () => ({ showDialog: dialog => { dialogs.push(dialog); return confirm(); } }) })
  });
  const original = () => {
    assert.equal(host.mainBoard, main);
    assert.equal(host.board, side);
    assert.equal(host.sideBoard, side);
    assert.equal(host.boardArchive, archive);
    assert.deepEqual(ops, []);
  };
  return { host, original, dialogs, toasts, ops };
}

test('Harmony opens a valid incoming ENB through the board replace confirmation and applies one decoded board', async () => {
  const reads = [];
  const candidate = { Pages: [1, 2] };
  const { host, ops, dialogs } = workspace(async path => { reads.push(path); return candidate; });
  host.incomingCourseware = JSON.stringify(received);
  host.receiveDocument(false);
  await tick();
  assert.deepEqual(reads, [uri]);
  assert.equal(dialogs[0].title, 'app.board.openBoard.title');
  assert.equal(host.board.pack, candidate);
  assert.equal(host.mainBoard, host.board);
  assert.equal(host.sideBoard, null);
  assert.deepEqual(ops, ['leave document', 'release photos', 'sync', 'close toolbar']);
});

test('Harmony retains the original board after Back, replacement refusal, revoked grants or late file completion', async () => {
  const cancelled = defer();
  const reading = workspace(() => cancelled.promise);
  const pending = reading.host.openIncomingEnb(received);
  assert.equal(reading.host.onBackPress(), true);
  cancelled.resolve({ Pages: [1] });
  await pending;
  reading.original();
  assert.deepEqual(reading.dialogs, []);

  const declined = workspace(async () => ({ Pages: [] }), async () => ({ index: 0 }));
  await declined.host.openIncomingEnb(received);
  assert.equal(declined.dialogs.length, 1);
  declined.original();

  const corrupt = workspace(async () => { throw new Error('damaged or unreadable'); });
  await corrupt.host.openIncomingEnb(received);
  corrupt.original();
  assert.deepEqual(corrupt.dialogs, []);
  assert.deepEqual(corrupt.toasts, ['dialogs.toast.boardOpenFailed']);

  const delay = defer();
  const stale = workspace(() => delay.promise);
  const loading = stale.host.openIncomingEnb(received);
  stale.host.incomingCourseware = JSON.stringify({ uri: base + 'new.enb', format: 'enb' });
  delay.resolve({ Pages: [] });
  await loading;
  stale.original();
  assert.deepEqual(stale.dialogs, []);
  assert.ok(stale.host.incomingCourseware);
});
