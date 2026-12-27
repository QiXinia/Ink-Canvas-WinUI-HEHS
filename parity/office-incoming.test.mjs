import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import test from 'node:test';
import { runInNewContext } from 'node:vm';
import { InkDocument, InkPoint, InkStroke, StrokeAttributes, UndoStack, identityMatrix, matrixFromArray,
  matrixToArray } from '@inkcanvas/core';
import { InkController, InkTool } from '@inkcanvas/ink';
import { BoardDocument } from '../harmony/features/src/main/ets/board/BoardDocument.ts';
import { BoardSelectionElement } from '../harmony/features/src/main/ets/board/BoardSelectionElement.ts';
import { CoursewareSession } from '../harmony/features/src/main/ets/courseware/CoursewareSession.ts';
import { documentViewport } from '../harmony/controls/src/main/ets/MobileLayout.ts';
import * as grants from '../harmony/entry/src/main/ets/pages/IncomingCourseware.ts';
import { CoursewareReturn } from '../harmony/entry/src/main/ets/pages/CoursewareReturn.ts';

const local = name => readFileSync(new URL('../' + name, import.meta.url), 'utf8').replaceAll('\r', '');
const main = path => local('harmony/entry/src/main/' + path);
const contract = JSON.parse(local('shared/courseware/contract.json'));
const own = 'hehs.inkcanvas.qiqi';
const context = { abilityInfo: { bundleName: own }, eventHub: { emit() {} } };
const uri = 'file://docs/storage/Download/';
const view = name => ({ action: grants.VIEW_DOCUMENT, uri: uri + name, flags: 1 });
const share = (name, flags = 1) => ({ action: grants.SHARE_DOCUMENT, flags, name });
const record = name => ({ uri: uri + name, utd: contract.fileOpenTypes.docx });
const data = (...records) => ({ getRecords: () => records });
const payload = name => JSON.stringify({ uri: uri + name, format: 'docx' });
const tick = () => new Promise(resolve => setImmediate(resolve));
const noop = () => {};
const compile = code => stripTypeScriptTypes(code, { mode: 'transform' });

// Execute the actual entry callbacks and AppStorage transitions. ShareKit and the
// corresponding window lifecycle are the only platform services this harness supplies.
const abilitySource = compile(main('ets/entryability/EntryAbility.ets')
  .replace(/^import .*;$/gm, '').replace('export default class', 'class'));
function ability(getSharedData, phone = true, onChange = noop) {
  const values = new Map();
  const host = runInNewContext(abilitySource + '\nnew EntryAbility()', {
    ...grants, UIAbility: class {}, systemShare: { getSharedData }, canIUse: () => true,
    isPhone: () => phone, is2in1: () => false, supportsTabletToolbar: () => false,
    applySavedLanguage: noop, INKCAST_STOP: '', hilog: { info: noop },
    AppStorage: { setOrCreate(key, value) {
      values.set(key, value);
      if (key === 'incomingCourseware') onChange();
    }, get: values.get.bind(values) }
  });
  host.context = context;
  return { host, values, pending: () => values.get('incomingCourseware') };
}

test('Harmony declares exactly the shared single-file document types for ShareKit', () => {
  const entry = JSON.parse(main('module.json5').replace(/^\s*\/\/.*$/gm, '')).module.abilities[0];
  const routes = entry.skills.filter(item => item.actions.includes(grants.SHARE_DOCUMENT));
  assert.equal(routes.length, 1);
  assert.deepEqual(routes[0].uris, Object.values(contract.fileOpenTypes)
    .map(utd => ({ scheme: 'file', utd, maxFileSupported: 1 })));
  for (const [format, utd] of Object.entries(contract.fileOpenTypes)) {
    const opaque = uri + '42';
    assert.deepEqual(grants.parseSharedFile(opaque, utd, 1, own), { uri: opaque, format });
    assert.deepEqual(grants.pendingDocument(JSON.stringify({ uri: opaque, format }), own), { uri: opaque, format });
  }
});

test('cold and warm ShareKit, direct open and late callbacks preserve the latest valid single grant', async () => {
  const promises = new Map();
  const { host, values, pending } = ability(want => new Promise(resolve => promises.set(want.name, resolve)));
  host.onCreate(share('early'));
  assert.equal(values.get('launchMode'), 'board');
  host.onNewWant(view('latest.docx'));
  assert.equal(pending(), payload('latest.docx'));
  host.onNewWant(view('bad.exe'));
  assert.equal(pending(), payload('latest.docx'));
  values.set('incomingCourseware', '');
  promises.get('early')(data(record('stale.docx')));
  await tick();
  assert.equal(pending(), '');
  host.onNewWant(share('next'));
  promises.get('next')(data(record('warm.docx')));
  await tick();
  assert.equal(pending(), payload('warm.docx'));
  host.onNewWant(share('late'));
  host.onWindowStageDestroy();
  promises.get('late')(data(record('dropped.docx')));
  await tick();
  assert.equal(pending(), '');

  const cold = ability(async () => data(record('cold.docx')), false);
  cold.host.onCreate(share('cold'));
  await tick();
  assert.equal(cold.values.get('launchMode'), 'document');
  assert.equal(cold.pending(), payload('cold.docx'));
});

test('ShareKit rejects ungranted, mixed, linked, forged and invalid share records', async () => {
  for (const [result, flags] of [
    [data(record('a.docx')), 2], [data(record('a.docx'), record('b.docx'))],
    [data({ content: uri + 'text.docx', utd: 'general.plain-text' })],
    [data({ ...record('a.docx'), utd: 'general.image' })], [data(record('a.pptx'))],
    [data({ ...record('a.docx'), uri: 'file://' + own + '/a.docx' })],
    [data(record('%2e%2e/a.docx'))], [null]
  ]) {
    const { host, pending } = ability(async () => {
      if (!result) throw new Error('share revoked');
      return result;
    });
    host.onCreate({ ...share('bad', flags), ...{ uri: uri + 'forged.docx' } });
    await tick();
    assert.equal(pending(), 'null');
  }
  for (const invalid of ['{', 'null', '[]', '{}', payload('wrong.exe'), payload('a%2Fb.docx')]) {
    assert.equal(grants.pendingDocument(invalid, own), null);
  }
  const name = 'A'.repeat(67) + '😊' + 'Z'.repeat(60) + '😊' + 'x'.repeat(19) + '.docx';
  const label = grants.incomingFileLabel(payload(name));
  assert.ok(label.isWellFormed() && label.length <= 96 && label.endsWith('.docx'));
});

// Use production handlers without the ArkUI builders. Fixtures are in-memory ink
// documents, in-memory file grants and stubbed native adapters, never user files.
const source = main('ets/pages/Index.ets');
function handler(name) {
  const start = source.search(new RegExp('^  (private )?(async )?' + name + '\\(', 'm'));
  const end = source.indexOf('\n  }', start);
  assert.ok(start >= 0 && end > start, name);
  return source.slice(start, end + 4);
}
const handlers = ['canReceiveDocument', 'workspaceHasContent', 'writingInProgress', 'receiveDocument', 'onBackPress',
  'handleKey', 'openBoard', 'exitBoard', 'syncBoard', 'toggleSideBoard', 'rememberBoardPage', 'canReplaceCourseware',
  'startCourseware', 'exitCourseware', 'openPdfCourseware', 'openCourseware', 'cancelCoursewarePassword',
  'deleteImportedPdf', 'prepareBoardInsertion', 'documentViewport', 'updateCoursewareTransform', 'unlockCoursewarePdf',
  'incomingChanged', 'onPageShow', 'onPageHide'];
const pageSource = compile('class TestPage {\n' + handlers.map(handler).join('\n') + '\n}');
const pdfWriter = local('harmony/platform/src/main/ets/pdf/PdfAnnotationWriter.ets');
const placement = pdfWriter.slice(pdfWriter.indexOf('function containPlacement('), pdfWriter.indexOf('\n}', pdfWriter.indexOf('function containPlacement(')) + 2);
const containPlacement = runInNewContext(compile(placement) + '\ncontainPlacement');
const archive = () => ({ session: new CoursewareSession(), key: 'key', writable: true, activate: noop, requireCount: noop });
const PdfOpenResult = { Opened: 1, PasswordRequired: 2, Invalid: 3, Unavailable: 4 };
function page(kit = {}) {
  const toasts = [], deleted = [];
  const p = runInNewContext(pageSource + '\nnew TestPage()', {
    ...grants, matrixToArray, matrixFromArray, identityMatrix, CoursewareReturn, CoursewareSession, UndoStack,
    documentViewport, containPlacement, setTimeout: callback => queueMicrotask(callback),
    boardPaper: (_, background) => background, t: key => key, getContext: () => context,
    promptAction: { showToast: item => toasts.push(item.message) },
    KeyType: { Down: 1 }, KeyCode: { KEYCODE_ESCAPE: 2 }, PdfOpenResult,
    util: { generateRandomUUID: () => 'test' }, OFFICE_TYPES: ['docx', 'pptx'], MAX_DOCUMENT: 50331648,
    allowsOfficeRecovery: async () => true, importCoursewareFile: async () => 'fresh',
    ...kit
  });
  const mainBoard = new BoardDocument(), controller = new InkController();
  const annotateDocument = new InkDocument();
  controller.BindDocument(annotateDocument);
  Object.assign(p, {
    toasts, deleted, mode: 'annotate', boardOpen: false, sideBoardOpen: false, board: mainBoard, mainBoard,
    sideBoard: null, controller, annotateDocument, courseware: new CoursewareSession(), selectedId: 'pen',
    storage: { delete: file => deleted.push(file), fullPathPublic: file => '/sandbox/' + file },
    incomingCourseware: '', barPointerId: -1, formulaPointer: -1, dragAsset: null, coursewareReturn: null,
    getUIContext: () => ({ getHostContext: () => context }), updatePdfHighlights: noop,
    pdfReading: null, coursewarePanX: 0, coursewarePanY: 0, coursewareZoom: 1,
    inkCastForeground: { setVisible: noop }, flushCoursewareCheckpoint: noop, scheduleCoursewareCheckpoint: noop,
    pptAudioPlayer: null, videoControllers: new Map(), classroomPanel: '', pptMediaPath: '',
    overlayBlocksInk: () => !!p.overlay, wordDraftChanged: () => false, coursewareBusy: false,
    settings: { behavior: {} }, windowWidth: 320, windowHeight: 240,
    closeFormulaEditor: noop, finishFormulaDrag: noop, finishImageDrag: noop, releaseBoardPixelMaps: noop,
    applyGestures: noop, refreshScene: noop, refreshNativeBoardObjects: noop, resetOfficePage: noop,
    closePdfSearch: noop, clearPdfReading: noop, detachCoursewareRecovery: noop, closeAssistant: noop,
    pdfSource: { close: noop }, replaceCoursewareBitmap: noop, coursewareSourcePath: '', pdfImportProgress: '',
    restoreCoursewareBundle: async () => archive(), loadEditablePdfInk: async path => path,
    confirmLeavingCourseware: async () => true, officeSource: { waitForSlideRender: noop, close: noop }
  });
  return p;
}
function stroke() {
  const ink = new InkStroke(new StrokeAttributes());
  ink.restorePoints([new InkPoint(5, 5, .6, 2, 32), new InkPoint(72, 40, .8, 3, 90)]);
  ink.complete();
  return ink;
}
function start(p, kind = 'docx') {
  p.startCourseware(archive(), 2, 1, 'fixture.' + kind, kind, false, {});
}

test('phone rotation, tablet and short split windows keep prompt actions in reach and page ink aligned', () => {
  const sizes = [[280, 620], [620, 280], [320, 240], [360, 760], [840, 1280], [1280, 840]];
  for (const [width, height] of sizes) {
    const prompt = grants.incomingDialogSize(width, height);
    assert.ok(prompt.width <= width - 24 && prompt.width <= 440);
    assert.ok((prompt.width - 28 - 8) / 2 >= 100);
    assert.ok(prompt.labelHeight + 144 <= height);
  }
  for (const [kind, size] of [['docx', [1000, 1414]], ['pptx', [1600, 900]]]) {
    const p = page();
    start(p, kind);
    p.coursewareSize = size;
    p.controller.InsertStrokes([stroke()], 'note');
    const old = p.controller.Document;
    for (const [width, height] of sizes) {
      p.windowWidth = width;
      p.windowHeight = height;
      for (const zoom of [1, 2.5, 1]) {
        p.coursewareZoom = zoom;
        p.updateCoursewareTransform();
        const [x, y, w, h] = p.coursewareImageRect;
        const viewport = p.documentViewport();
        if (zoom === 1) {
          assert.ok(x >= -1e-6 && y >= viewport.top - 1e-6);
          assert.ok(x + w <= viewport.width + 1e-6 && y + h <= viewport.top + viewport.height + 1e-6);
        }
        const transform = p.controller.ViewTransform;
        assert.equal(transform.M31, x);
        assert.equal(transform.M32, y);
        assert.equal(size[0] * transform.M11, w);
        assert.equal(size[1] * transform.M22, h);
        assert.equal(p.controller.Document, old);
        assert.equal(old.Count, 1);
      }
    }
  }
});

test('incoming files do not take over active main/side boards, hidden pages, drafts or undo/redo-only work', () => {
  const setups = [
    p => { p.mainBoard.Current.FormulaObjects = [{ Latex: 'x' }]; },
    p => { p.mainBoard.Current.Media = [{}]; },
    p => { p.sideBoard = new BoardDocument(); p.sideBoard.Current.Images = [{}]; },
    p => { p.boardArchive = { SideJson: '{}' }; },
    p => { p.annotateDocument.add(stroke()); },
    p => { p.controller.InsertStrokes([stroke()], 'edit'); p.controller.Undo(); },
    p => { p.desktopToolbarOpen = true; },
    p => { start(p); }
  ];
  for (const setup of setups) {
    const p = page(), calls = [];
    setup(p);
    p.openCourseware = (_, file) => calls.push(file);
    p.incomingCourseware = payload('review.docx');
    p.receiveDocument(false);
    assert.equal(calls.length, 0);
    assert.ok(p.incomingCourseware);
    const current = p.controller.Document;
    assert.equal(p.onBackPress(), true);
    assert.equal(p.incomingCourseware, '');
    assert.equal(p.controller.Document, current);
    p.incomingCourseware = payload('review.docx');
    p.handleKey({ type: 1, keyCode: 2 });
    assert.equal(p.incomingCourseware, '');
    assert.equal(p.controller.Document, current);
  }
});

test('idle cold opens happen once, busy flows defer, explicit Open accepts and invalid requests do not throw', () => {
  const p = page(), calls = [];
  p.openCourseware = (_, file) => calls.push(file.uri);
  p.incomingCourseware = payload('cold.docx');
  p.receiveDocument(false);
  p.receiveDocument(false);
  assert.deepEqual(calls, [uri + 'cold.docx']);
  p.openBoard();
  p.controller.InsertStrokes([stroke()], 'ink');
  p.incomingCourseware = payload('warm.docx');
  for (const blocked of ['overlay', 'scanBackground', 'boardFileBusy', 'coursewareBusy', 'assistantOpen',
    'coursewarePasswordOpen', 'pdfSearchOpen', 'boardNavigatorOpen', 'lassoActive', 'dragAsset']) {
    const before = p[blocked];
    p[blocked] = true;
    p.receiveDocument(true);
    p[blocked] = before;
    assert.equal(calls.length, 1, blocked);
    assert.ok(p.incomingCourseware);
  }
  p.receiveDocument(false);
  assert.equal(calls.length, 1);
  p.receiveDocument(true);
  assert.deepEqual(calls, [uri + 'cold.docx', uri + 'warm.docx']);
  p.incomingCourseware = '{';
  p.receiveDocument(true);
  assert.deepEqual(p.toasts, ['dialogs.toast.chooseCoursewareType']);
});

test('ShareKit to the page across hide/show never auto-replaces a draft or an annotated open document', async () => {
  const opened = [];
  const p = page({ importCoursewareFile: async (file, localPath) => {
    assert.equal(localPath, '/sandbox/courseware-test.docx');
    opened.push(file);
    return 'fingerprint' + opened.length;
  } });
  p.officeSource.open = async () => ({ page: { bitmap: {} }, count: 2, index: 0 });
  p.officeSource.commit = noop;
  p.verifyWordLayout = noop;
  p.applyOfficePage = noop;
  const { host, values, pending } = ability(async want => data(record(want.name)), true, () => p.incomingChanged());
  Object.defineProperty(p, 'incomingCourseware', {
    get: () => pending() ?? '', set: value => values.set('incomingCourseware', value)
  });
  host.onCreate({ action: 'ohos.want.action.home' });
  p.openBoard();
  const draft = p.controller.Document;
  p.controller.InsertStrokes([stroke()], 'draft');
  p.onPageHide();
  host.onNewWant(share('shared.docx'));
  await tick();
  assert.equal(pending(), payload('shared.docx'));
  p.onPageShow();
  await tick();
  assert.deepEqual(opened, []);
  assert.equal(draft.Count, 1);
  p.receiveDocument(true);
  await tick();
  assert.deepEqual(opened, [uri + 'shared.docx']);
  assert.equal(pending(), '');
  assert.equal(p.mode, 'courseware');
  assert.equal(p.coursewareName, 'shared.docx');
  const note = p.controller.Document;
  p.controller.InsertStrokes([stroke()], 'annotation');
  host.onNewWant(view('next.docx'));
  await tick();
  assert.equal(pending(), payload('next.docx'));
  assert.equal(p.onBackPress(), true);
  assert.equal(p.controller.Document, note);
  assert.equal(note.Count, 1);
  assert.equal(opened.length, 1);
  assert.equal(p.onBackPress(), true);
  await tick();
  assert.equal(p.controller.Document, draft);
  assert.equal(p.controller.History.UndoCount, 1);
});

test('Back after a failed PDF password retry deletes only the staged copy and clears the pending grant', async () => {
  const p = page({ PdfPageSource: class { open() { return PdfOpenResult.PasswordRequired; } } });
  start(p);
  p.coursewarePasswordOpen = false;
  p.coursewareSourcePath = '/sandbox/active.docx';
  const original = { uri: uri + 'private.pdf' };
  const current = p.courseware;
  p.controller.InsertStrokes([stroke()], 'note');
  await p.openPdfCourseware('/sandbox/staged.pdf', 'candidate', 'private.pdf', '', original);
  assert.equal(p.coursewarePasswordOpen, true);
  assert.equal(p.coursewarePasswordError, false);
  assert.equal(p.pendingPdfOriginal, original);
  p.coursewarePassword = 'invalid';
  await p.unlockCoursewarePdf();
  assert.equal(p.coursewarePasswordError, true);
  assert.equal(p.coursewarePassword, '');
  assert.equal(p.onBackPress(), true);
  assert.deepEqual(p.deleted, ['staged.pdf']);
  assert.equal(p.pendingPdfOriginal, null);
  assert.equal(p.pendingPdfPath, '');
  assert.equal(p.courseware, current);
  assert.equal(p.coursewareSourcePath, '/sandbox/active.docx');
  assert.equal(p.controller.Document.Count, 1);
});

for (const origin of ['annotate', 'board', 'side']) {
  test(origin + ' survives chained Office and PDF switches with active layer, tool, selection and undo/redo', async () => {
    const p = page(), c = p.controller;
    if (origin !== 'annotate') p.openBoard();
    if (origin === 'side') {
      p.sideBoard = new BoardDocument();
      p.toggleSideBoard();
    }
    const old = c.Document, oldBoard = p.board;
    old.restoreInkLayers(2);
    c.SetActiveInkLayer(1);
    const transform = [0, 1.5, -1.5, 0, 124, -25];
    c.ViewTransform = matrixFromArray(transform);
    const kept = stroke(), undone = stroke();
    c.InsertStrokes([kept], 'first');
    c.InsertStrokes([undone], 'second');
    c.Undo();
    if (p.boardOpen) {
      p.board.Current.Images.push({ Id: 'visible' });
      c.GetSelectableElements = () => p.board.Current.Images.map(asset => new BoardSelectionElement(p.board, asset, false));
    }
    c.SelectAll();
    c.CloneMode = true;
    p.selectedId = 'select';
    const history = c.History;
    assert.equal(c.Selection[0], kept);
    start(p);
    const point = p.coursewareReturn;
    assert.notEqual(c.History, history);
    assert.equal(c.HasSelection, false);
    p.selectedId = 'pen';
    c.Tool = InkTool.Pen;
    c.InsertStrokes([stroke()], 'Office ink');
    start(p, 'pdf');
    assert.equal(point, p.coursewareReturn);
    c.BindDocument(p.courseware.Current, new UndoStack());
    c.InsertStrokes([stroke()], 'PDF ink');
    c.ViewTransform = identityMatrix();
    if (origin === 'side') assert.ok(await p.prepareBoardInsertion());
    else p.exitCourseware(false, true, true);
    assert.equal(p.coursewareReturn, null);
    assert.equal(p.sideBoardOpen, origin === 'side');
    assert.equal(p.board, oldBoard);
    assert.equal(c.Document, old);
    assert.equal(c.ActiveInkLayer, 1);
    assert.deepEqual(matrixToArray(c.ViewTransform), transform);
    assert.equal(c.History, history);
    assert.equal(c.History.UndoCount, 1);
    assert.equal(c.History.RedoCount, 1);
    assert.equal(p.selectedId, 'select');
    assert.equal(c.Tool, InkTool.Select);
    assert.equal(c.CloneMode, true);
    assert.equal(c.Selection[0], kept);
    assert.equal(c.SelectedElements.length, origin === 'annotate' ? 0 : 1);
    c.Redo();
    assert.deepEqual(old.Strokes, [kept, undone]);
    c.Undo();
    c.Undo();
    assert.equal(old.Count, 0);
  });
}

test('return skips stale history after page replacement or edits and discards missing selected elements', () => {
  for (const replace of [false, true]) {
    const p = page();
    p.openBoard();
    p.controller.InsertStrokes([stroke()], 'edit');
    start(p);
    if (replace) p.mainBoard = p.board = new BoardDocument();
    else p.mainBoard.Current.Document.add(stroke());
    p.exitCourseware(false, true, true);
    assert.equal(p.controller.History.CanUndo, false);
    assert.equal(p.controller.HasSelection, false);
  }
  const p = page();
  p.openBoard();
  const asset = { Id: 'deleted' };
  p.board.Current.Images.push(asset);
  p.controller.GetSelectableElements = () => [new BoardSelectionElement(p.board, asset, false)];
  p.controller.SelectAll();
  start(p);
  p.mainBoard.Current.Images = [{ Id: 'deleted' }];
  p.exitCourseware(false, true, true);
  assert.equal(p.controller.HasSelection, false);
});

test('a cancelled or failed Office replacement preserves the old session, ink, pending undo and board return point', async () => {
  const p = page();
  p.openBoard();
  p.controller.InsertStrokes([stroke()], 'ink');
  const history = p.controller.History;
  start(p);
  const previous = p.courseware, point = p.coursewareReturn;
  p.controller.InsertStrokes([stroke()], 'annotation');
  const file = { uri: uri + 'broken.docx', format: 'docx' };
  p.confirmLeavingCourseware = async () => false;
  await p.openCourseware(false, file);
  assert.equal(p.deleted.length, 0);
  p.confirmLeavingCourseware = async () => true;
  let discarded = false;
  p.officeSource.open = async () => { throw new Error('bad fixture'); };
  p.officeSource.discard = () => { discarded = true; };
  await p.openCourseware(false, file);
  assert.ok(discarded);
  assert.deepEqual(p.deleted, ['courseware-test.docx']);
  assert.equal(p.courseware, previous);
  assert.equal(p.controller.Document.Count, 1);
  assert.equal(p.coursewareReturn, point);
  assert.equal(history.UndoCount, 1);
  assert.equal(p.coursewareBusy, false);
});

test('PDF staging errors release every candidate and retain the current reader, recovery and source file', async () => {
  for (const failure of ['archive', 'secondPage', 'firstBitmap', 'changedInk', 'cancel']) {
    let closed = 0, released = 0;
    const p = page({ PdfPageSource: class {
      PageCount = 2;
      open() { return PdfOpenResult.Opened; }
      close() { closed++; }
      allowsRecovery() { return true; }
      pageSize(index) {
        if (index === 1 && failure === 'secondPage') throw new Error('corrupt second page');
        return [100, 80];
      }
      renderPage() { return failure === 'firstBitmap' ? null : { release: () => released++ }; }
    } });
    start(p);
    p.coursewareSourcePath = '/sandbox/previous.docx';
    const previous = p.courseware, point = p.coursewareReturn;
    p.replacingSession = previous;
    p.replacingVersions = previous.captureVersions();
    if (failure === 'changedInk') p.controller.InsertStrokes([stroke()], 'late ink');
    if (failure === 'cancel') p.restoreCoursewareBundle = async () => null;
    if (failure === 'archive') p.restoreCoursewareBundle = async () => { throw new Error('archive unavailable'); };
    p.loadEditablePdfInk = async () => '/sandbox/clean.pdf';
    const attempt = p.openPdfCourseware('/sandbox/input.pdf', 'fresh', 'input.pdf', '', null);
    if (failure === 'changedInk' || failure === 'cancel') assert.equal(await attempt, false);
    else await assert.rejects(attempt, /archive unavailable|corrupt second page|renderPageFailed/);
    assert.equal(closed, 1);
    assert.equal(released, failure === 'changedInk' ? 1 : 0);
    assert.deepEqual(p.deleted, failure === 'archive' || failure === 'cancel' ? [] : ['clean.pdf']);
    assert.equal(p.courseware, previous);
    assert.equal(p.coursewareReturn, point);
    assert.equal(p.coursewareSourcePath, '/sandbox/previous.docx');
  }
});
