import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { stripTypeScriptTypes } from 'node:module';
import test from 'node:test';
import { runInNewContext } from 'node:vm';
import { InkColor, InkDocument, InkPoint, InkStroke, StrokeAttributes, UndoStack, identityMatrix, matrixFromArray,
  matrixToArray, InkBrush, INK_WASH_PEN_STYLE, isRegularInkStyle, regularInkStyle, inkBrushColor,
  toTaperKind, TaperKind, encodePdfInk } from '@inkcanvas/core';
import { InkController, InkEraserMode, InkTool } from '@inkcanvas/ink';
import { parseSettings, stringifySettings } from '../harmony/core/src/main/ets/persistence/SettingsCodec.ts';
import { resetToRecommendation } from '../harmony/core/src/main/ets/settings/AppSettings.ts';
import { PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';
import { isInkEditingCommand } from '../harmony/controls/src/main/ets/FloatingBarCatalog.ts';
import { BoardBackground, BoardDocument, backgroundName, boardPaper } from '../harmony/features/src/main/ets/board/BoardDocument.ts';
import { boardNativeText } from '../harmony/features/src/main/ets/board/BoardNativeText.ts';
import { transformedBounds } from '../harmony/features/src/main/ets/board/BoardElementMath.ts';
import { boardPreview } from '../harmony/controls/src/main/ets/BoardPreview.ts';
import { BoardSelectionElement } from '../harmony/features/src/main/ets/board/BoardSelectionElement.ts';
import { CoursewareSession } from '../harmony/features/src/main/ets/courseware/CoursewareSession.ts';
import { documentViewport, parentSelectionPage } from '../harmony/controls/src/main/ets/MobileLayout.ts';
import { supportsWritingBar, writingViewport } from '../harmony/controls/src/main/ets/TabletLayout.ts';
import * as grants from '../harmony/entry/src/main/ets/pages/IncomingCourseware.ts';
import { CoursewareReturn } from '../harmony/entry/src/main/ets/pages/CoursewareReturn.ts';
import { DocumentScroll } from '../harmony/entry/src/main/ets/pages/DocumentScroll.ts';
import { VerifiedBoardPdf } from '../harmony/core/src/main/ets/persistence/BoardArchive.ts';
import { restorePdfPages } from '../harmony/entry/src/main/ets/pages/PdfEditableInk.ts';
import { loadAdapter } from './node/arkts-adapter.mjs';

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
function ability(getSharedData, phone = true, onChange = noop, debug = false) {
  const values = new Map();
  const host = runInNewContext(abilitySource + '\nnew EntryAbility()', {
    ...grants, DEBUG: debug, UIAbility: class {}, systemShare: { getSharedData }, canIUse: () => true,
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

test('Harmony declares exactly the shared single-file courseware types for ShareKit', () => {
  const entry = JSON.parse(main('module.json5').replace(/^\s*\/\/.*$/gm, '')).module.abilities[0];
  const office = Object.values(contract.fileOpenTypes);
  const routes = entry.skills.filter(item => item.actions.includes(grants.SHARE_DOCUMENT) &&
    item.uris.some(uri => office.includes(uri.utd)));
  assert.equal(routes.length, 1);
  assert.deepEqual(routes[0].uris, office.map(utd => ({ scheme: 'file', utd, maxFileSupported: 1 })));
  for (const [format, utd] of Object.entries(contract.fileOpenTypes)) {
    const opaque = uri + '42';
    assert.deepEqual(grants.parseSharedFile(opaque, utd, 1, own), { uri: opaque, format });
    assert.deepEqual(grants.pendingDocument(JSON.stringify({ uri: opaque, format }), own), { uri: opaque, format });
  }
});

test('Harmony debug-only diagnostics accepts explicit bool flags on cold and warm starts', () => {
  for (const key of ['inkcanvasSmartScriptFrames', 'inkcanvasBoardPdfTiles', 'inkcanvasBoardPdfWebTiles']) {
    const launch = value => ({ action: 'ohos.want.action.home', parameters: { [key]: value } });
    const diagnostic = ability(noop, true, noop, true);
    const cold = ability(noop, true, noop, true);
    const release = ability(noop);
    diagnostic.host.onCreate(launch('true'));
    assert.equal(diagnostic.values.has(key), false);
    cold.host.onCreate(launch(true));
    assert.equal(cold.values.get(key), true);
    diagnostic.host.onNewWant(launch(true));
    assert.equal(diagnostic.values.get(key), true);
    diagnostic.host.onNewWant(launch(false));
    assert.equal(diagnostic.values.get(key), false);
    release.host.onCreate(launch(true));
    release.host.onNewWant(launch(true));
    assert.equal(release.values.has(key), false);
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
const handlers = ['canReceiveDocument', 'workspaceHasContent', 'writingInProgress', 'receiveDocument', 'onBackPress', 'showStart',
  'writingLayout', 'writingCommand', 'reflowWriting', 'switchWritingBar', 'setWritingSize', 'closeSettingsPage',
  'chooseShape', 'chooseBoardColor', 'toolOptions', 'tapSelectionTool', 'activeEraserDiameter', 'changeEraserDiameter',
  'boardEraserContext', 'eraserSetting', 'storeEraserSetting', 'applyEraserType', 'activateEraser', 'rotateToolByStylusGesture',
  'savedPenBrush', 'currentInkBrush', 'darkShapePaper', 'changeBrushColor', 'changeRegularInkStyle', 'activateInkBrush',
  'changeFingerPan', 'applyGestures',
  'handleKey', 'openBoard', 'exitBoard', 'syncBoard', 'applyInkColor', 'toggleSideBoard', 'rememberBoardPage', 'canReplaceCourseware',
  'startCourseware', 'exitCourseware', 'openPdfCourseware', 'loadPdfCourseware', 'openCourseware', 'cancelCoursewarePassword',
  'deleteImportedPdf', 'prepareBoardInsertion', 'documentViewport', 'updateCoursewareTransform', 'unlockCoursewarePdf',
  'incomingChanged', 'onPageShow', 'onPageHide', 'stopSmartScriptPaint', 'refreshSystemMotionPreference', 'stopBoardShapeHold', 'closeMobilePalmCalibration',
  'undoAction', 'redoAction', 'syncHistoryButtons',
  'clearBoardPage', 'confirmPageRemoval', 'showCoursewarePage', 'setPdfReadingMode', 'resetCoursewareViewport',
  'toolAvailable', 'handleAction', 'handleMobileCommand', 'leaveMobileSheet', 'handleBoardCommand', 'clampBarToWindow', 'switchBoardLayer',
  'addBoardLayer', 'syncBoardLayers', 'confirmLayerRemoval', 'askDecision', 'finishDecision',
  'zoomCourseware', 'fitCourseware', 'routeDocumentTouch', 'moveDocument', 'stopDocumentScroll', 'openPageOrganizer', 'closePageOrganizer',
  'importPdfPages', 'prepareVectorBoardPages', 'verifyVectorBoardPdf', 'vectorBoardPage', 'traceBoardPdfImport',
  'cancelPdfImport', 'releaseBoardPdfBridge', 'autoSaveCourseware',
  'boardNavigate', 'remainingBoardBytes', 'collectBoardPdfSources', 'boardBackgroundColor', 'previewBoardPage', 'setBoardPaper', 'hasBoardGrid'];
const pageSource = compile('class TestPage {\n' + handlers.map(handler).join('\n') + '\n}');
const pdfWriter = local('harmony/platform/src/main/ets/pdf/PdfAnnotationWriter.ets');
const placement = pdfWriter.slice(pdfWriter.indexOf('function containPlacement('), pdfWriter.indexOf('\n}', pdfWriter.indexOf('function containPlacement(')) + 2);
const containPlacement = runInNewContext(compile(placement) + '\ncontainPlacement');
const { pdfBoardPage, pdfBoardTransform } = await loadAdapter(
  new URL('../harmony/entry/src/main/ets/pages/PdfBoardImport.ets', import.meta.url), {});
const archive = () => ({ session: new CoursewareSession(), key: 'key', writable: true, activate: noop, requireCount: noop });
const PdfOpenResult = { Opened: 1, PasswordRequired: 2, Invalid: 3, Unavailable: 4 };
function page(kit = {}) {
  const toasts = [], deleted = [];
  const p = runInNewContext(pageSource + '\nnew TestPage()', {
    ...grants, matrixToArray, matrixFromArray, identityMatrix, CoursewareReturn, CoursewareSession, UndoStack, InkTool,
    documentViewport, parentSelectionPage, supportsWritingBar, writingViewport, SETTINGS_WIDE_MIN_WIDTH: 740,
    containPlacement, InkColor, BoardBackground, BoardDocument, InkEraserMode, PointerKind, isInkEditingCommand,
    InkBrush, INK_WASH_PEN_STYLE, isRegularInkStyle, regularInkStyle, inkBrushColor, toTaperKind,
    setTimeout: callback => queueMicrotask(callback),
    boardNativeText, transformedBounds, boardPreview, MAX_BOARD_BYTES: 1024 * 1024,
    boardPaper, backgroundName, t: key => key, getContext: () => context,
    promptAction: { showToast: item => toasts.push(item.message) },
    KeyType: { Down: 1 }, KeyCode: { KEYCODE_ESCAPE: 2 }, PdfOpenResult, SettingsPage: { Touch: 2, General: 0 },
    TouchType: { Down: 1, Move: 2, Up: 3, Cancel: 4 },
    util: { generateRandomUUID: () => 'test' }, OFFICE_TYPES: ['docx', 'pptx'], MAX_DOCUMENT: contract.documentBytes,
    MAX_PDF_DOCUMENT: contract.pdf.documentBytes, MAX_PDF_PAGES: contract.pdf.maxPages,
    canIUse: () => true, fileIo: { statSync: () => ({ size: 1024 }) },
    allowsOfficeRecovery: async () => true, importCoursewareFile: async () => 'fresh',
    ...kit
  });
  const mainBoard = new BoardDocument(), controller = new InkController();
  const annotateDocument = new InkDocument();
  controller.BindDocument(annotateDocument);
  Object.assign(p, {
    toasts, deleted, mode: 'annotate', boardOpen: false, sideBoardOpen: false, board: mainBoard, mainBoard,
    sideBoard: null, controller, annotateDocument, courseware: new CoursewareSession(), selectedId: 'pen', selectionBarPage: '',
    boardPdfTiles: { reset: noop },
    boardPdfRangeBridge: { close: noop },
    storage: { delete: file => deleted.push(file), fullPathPublic: file => '/sandbox/' + file },
    incomingCourseware: '', barPointerId: -1, formulaPointer: -1, dragAsset: null, coursewareReturn: null,
    getUIContext: () => ({ getHostContext: () => context }), updatePdfHighlights: noop,
    pdfReading: null, pdfPanPoints: new Map(), coursewarePanX: 0, coursewarePanY: 0, coursewareZoom: 1,
    scrollMotion: new DocumentScroll(), scrollTicket: 0, smartScriptFrameTimer: -1, smartScriptFrameDiagnostics: null,
    inkCastForeground: { setVisible: noop }, flushCoursewareCheckpoint: noop, scheduleCoursewareCheckpoint: noop,
    pptAudioPlayer: null, videoControllers: new Map(), classroomPanel: '', pptMediaPath: '',
    overlayBlocksInk: () => !!p.overlay, wordDraftChanged: () => false, coursewareBusy: false,
    settings: { appearance: {}, behavior: {}, canvas: { inkStyle: 0 }, gesture: { isEnableTwoFingerZoom: true } },
    windowWidth: 320, windowHeight: 240,
    writingActions: false, writingFocus: false, writingPages: false, pdfOrganizerBack: 0,
    selectedShape: -1, taperIndex: 0, paletteBrush: InkBrush.Pen,
    touchSettings: noop, applyPenWidths: noop,
    closeFormulaEditor: noop, finishFormulaDrag: noop, finishImageDrag: noop, releaseBoardPixelMaps: noop,
    refreshScene: noop, refreshNativeBoardObjects: noop, resetOfficePage: noop,
    closePdfSearch: noop, clearPdfReading: noop, detachCoursewareRecovery: noop, closeAssistant: noop,
    pdfSource: { close: noop }, replaceCoursewareBitmap: noop, coursewareSourcePath: '', pdfImportProgress: '',
    restoreCoursewareBundle: async () => archive(), loadEditablePdfInk: async path => path,
    confirmLeavingCourseware: async () => true, officeSource: { waitForSlideRender: noop, close: noop }
  });
  return p;
}
test('default pen follows the visible paper without overwriting an explicit shade or a highlighter', () => {
  const p = page();
  p.mainBoard.Background = BoardBackground.Black;
  p.openBoard();
  assert.equal(p.currentPacked, 0xffffffff);
  for (const paper of [BoardBackground.White, BoardBackground.Cream, BoardBackground.Grid, BoardBackground.Green]) {
    p.mainBoard.Background = paper;
    p.syncBoard();
    assert.equal(p.currentPacked, paper === BoardBackground.Green ? 0xffffffff : 0xff000000);
  }
  p.exitBoard();
  assert.equal(p.currentPacked, 0xff000000);
  assert.equal(p.settings.canvas.penColor, undefined);
  p.dark = true;
  p.applyInkColor();
  assert.equal(p.currentPacked, 0xffffffff);
  p.settings.canvas.penColor = 0xff0067c0;
  p.openBoard();
  assert.equal(p.currentPacked, 0xff0067c0);
  p.controller.Tool = InkTool.Highlighter;
  p.applyInkColor();
  assert.equal(p.currentPacked, 0xffeab308);
});

test('board lasso persists through tool and page switches without changing the document eraser', () => {
  const p = page();
  p.settings = parseSettings('{"canvas":{"eraserType":2,"selectionMode":1}}');
  p.mobileParents = [];
  p.openBoard();
  p.handleMobileCommand('eraser');
  assert.equal(p.controller.EraserMode, InkEraserMode.WholeStroke);
  assert.equal(p.settings.canvas.boardEraserType, undefined);
  p.handleMobileCommand('pen');
  p.mobileSheet = 'more';
  p.handleMobileCommand('eraserOptions');
  assert.equal(p.mobileSheet, 'eraser');
  p.handleMobileCommand('back');
  assert.equal(p.mobileSheet, 'more');
  p.handleMobileCommand('eraserLasso');
  assert.equal(p.settings.canvas.boardEraserType, 3);
  assert.equal(p.settings.canvas.eraserType, 2);
  assert.equal(p.settings.canvas.selectionMode, 1);
  assert.equal(p.selectedId, 'eraserLasso');
  p.toggleSideBoard();
  assert.equal(p.controller.EraserMode, InkEraserMode.Lasso);
  p.exitBoard();
  assert.equal(p.controller.EraserMode, InkEraserMode.WholeStroke);
  p.handleAction('eraserCircle');
  assert.equal(p.settings.canvas.eraserType, 1);
  assert.equal(p.settings.canvas.boardEraserType, 3);
  const saved = stringifySettings(p.settings);

  const reopened = page();
  reopened.settings = parseSettings(saved);
  reopened.openBoard();
  reopened.renderer = null;
  reopened.rotateToolByStylusGesture();
  assert.equal(reopened.selectedId, 'eraserLasso');
  assert.equal(reopened.controller.EraserMode, InkEraserMode.Lasso);
  reopened.rotateToolByStylusGesture();
  assert.equal(reopened.controller.Tool, InkTool.Select);
  assert.equal(reopened.settings.canvas.boardEraserType, 3);
  reopened.exitBoard();
  Object.assign(reopened, { mode: 'courseware', coursewareKind: 'pdf', pdfCanAnnotate: true });
  reopened.handleAction('eraser');
  assert.equal(reopened.controller.EraserMode, InkEraserMode.Area);
  assert.equal(reopened.toolAvailable('eraserLasso'), false);
  reopened.handleMobileCommand('eraserLasso');
  assert.equal(reopened.selectedId, 'eraserCircle');
  reopened.pdfCanAnnotate = false;
  reopened.handleAction('pen');
  reopened.handleMobileCommand('eraserOptions');
  assert.equal(reopened.mobileSheet || '', '');
  assert.equal(reopened.settings.canvas.boardEraserType, 3);
});

test('Harmony migrates Windows lasso to the board on first non-board edit and resets malformed values', () => {
  const p = page();
  p.settings = parseSettings('{"canvas":{"eraserType":3,"boardEraserType":4.5}}');
  assert.equal(p.settings.canvas.boardEraserType, null);
  p.handleAction('eraserStroke');
  assert.equal(p.settings.canvas.boardEraserType, 3);
  assert.equal(p.settings.canvas.eraserType, 2);
  p.openBoard();
  assert.equal(p.controller.EraserMode, InkEraserMode.Lasso);
  assert.equal(p.selectedId, 'eraserLasso');
  resetToRecommendation(p.settings);
  assert.equal(p.settings.canvas.boardEraserType, null);
  assert.equal(p.settings.canvas.eraserType, 0);
});

test('start actions stay off documents, ink and transparent overlays, and Back unwinds the library first', () => {
  const p = page();
  p.windowWidth = 1280;
  p.windowHeight = 840;
  assert.equal(p.showStart(), true);
  for (const key of ['transparentAnnotate', 'canClear', 'canUndo', 'canRedo', 'collapsed',
    'desktopToolbarOpen', 'assistantOpen', 'overlay', 'boardFileBusy']) {
    p[key] = true;
    assert.equal(p.showStart(), false, key);
    p[key] = false;
  }
  for (const mode of ['courseware', 'board']) {
    p.mode = mode;
    assert.equal(p.showStart(), false);
  }
  p.mode = 'annotate';
  p.libraryOpen = p.libraryNaming = p.libraryBusy = true;
  assert.ok(p.onBackPress() && p.libraryOpen && p.libraryNaming);
  p.libraryBusy = false;
  assert.ok(p.onBackPress() && p.libraryOpen && !p.libraryNaming);
  assert.ok(p.onBackPress() && !p.libraryOpen);
  assert.equal(p.showStart(), true);
  assert.ok(p.onBackPress() && !p.showStart());
  assert.equal(p.onBackPress(), false);
});

test('system Back and Escape unwind only the top surface before leaving a side board or the main board', () => {
  const p = page();
  p.windowWidth = 1376;
  p.windowHeight = 860;
  p.openBoard();
  p.toggleSideBoard();
  p.switchWritingBar(true);
  p.writingCommand('rail');
  p.writingCommand('focus');
  p.settingsOpen = p.settingsSearching = p.paletteOpen = true;
  const escape = () => p.handleKey({ type: 1, keyCode: 2 });
  escape();
  assert.ok(p.settingsOpen && !p.settingsSearching && p.paletteOpen);
  assert.ok(p.onBackPress() && !p.settingsOpen && p.paletteOpen);
  escape();
  assert.ok(!p.paletteOpen && p.writingFocus && p.writingPages);
  assert.ok(p.onBackPress() && !p.writingFocus && p.writingPages);
  escape();
  assert.ok(!p.writingPages && p.sideBoardOpen);
  p.boardFileBusy = true;
  assert.ok(p.onBackPress() && p.sideBoardOpen);
  p.boardFileBusy = false;
  assert.ok(p.onBackPress() && !p.sideBoardOpen && p.boardOpen);
  escape();
  assert.ok(!p.boardOpen && p.mode === 'annotate');
});

test('system Back first disarms multi-select and leaves the selection and its history intact', () => {
  const p = page();
  p.openBoard();
  const selected = stroke();
  p.controller.InsertStrokes([selected], 'original');
  p.controller.SelectAll();
  p.selectionToolbarOpen = true;
  assert.ok(p.controller.SetMultiSelect(true));
  const count = p.controller.History.UndoCount;
  p.selectionBarPage = 'scriptStyles';
  for (const parent of ['smartScript', 'more', '']) {
    assert.ok(p.onBackPress());
    assert.equal(p.selectionBarPage, parent);
    assert.equal(p.controller.MultiSelect, true);
    assert.deepEqual(p.controller.Selection, [selected]);
  }
  p.selectionBarPage = 'colors';
  p.selectionBarParent = 'more';
  for (const parent of ['style', 'more', '']) {
    assert.ok(p.onBackPress());
    assert.equal(p.selectionBarPage, parent);
    assert.equal(p.controller.MultiSelect, true);
  }
  p.selectionBarPage = 'layers';
  p.selectionBarParent = '';
  assert.ok(p.onBackPress());
  assert.equal(p.selectionBarPage, '');
  assert.ok(p.onBackPress());
  assert.equal(p.controller.MultiSelect, false);
  assert.deepEqual(p.controller.Selection, [selected]);
  assert.equal(p.controller.History.UndoCount, count);
  assert.ok(p.onBackPress());
  assert.deepEqual(p.controller.Selection, []);
  assert.equal(p.boardOpen, true);
});

test('Back rolls back a live selection drag and leaves the selection active', () => {
  const p = page();
  p.openBoard();
  const line = new InkStroke(new StrokeAttributes());
  line.restorePoints([new InkPoint(35, 90, 0.5, 2), new InkPoint(145, 90, 0.5, 2)]);
  p.controller.Document.add(line);
  p.controller.SelectAll();
  p.selectionToolbarOpen = true;
  const sample = x => new PointerSample(1, x, 90, 0.5, 0, 0, PointerKind.Touch, 25);
  p.controller.onPointerDown(sample(80));
  p.controller.onPointerMove(sample(120));
  assert.ok(p.controller.SelectionTransformActive);
  assert.ok(p.onBackPress());
  p.controller.onPointerUp(sample(135));
  assert.equal(p.controller.SelectionTransformActive, false);
  assert.equal(p.controller.History.UndoCount, 0);
  assert.deepEqual(p.controller.Selection, [line]);
  assert.deepEqual(line.Points.map(point => [point.X, point.Y]), [[35, 90], [145, 90]]);
});

test('page organizer receives Escape and Back so the editor can protect drafts and cancel import safely', () => {
  const p = page();
  p.mode = 'courseware';
  p.pdfOrganizerOpen = p.paletteOpen = true;
  p.handleKey({ type: 1, keyCode: 2 });
  assert.ok(p.pdfOrganizerOpen && p.paletteOpen && p.pdfOrganizerBack === 1);
  p.pdfExportBusy = true;
  assert.ok(p.onBackPress() && p.pdfOrganizerBack === 1);
  p.pdfImportProgress = '1/10';
  assert.ok(p.onBackPress() && p.pdfImportCancelled && p.pdfOrganizerBack === 1);
  p.pdfImportProgress = '';
  p.pdfExportBusy = false;
  assert.ok(p.onBackPress() && p.pdfOrganizerBack === 2);
});

test('toolbar Back dismisses the panel, cancels a partial shape without a stroke and then returns home', () => {
  const p = page();
  p.openBoard();
  p.mobileSheet = 'more';
  p.selectedShape = 13;
  p.handleMobileCommand('shapes');
  assert.ok(p.shapeOpen && !p.mobileSheet);
  p.handleMobileCommand('navigateBack');
  assert.ok(!p.shapeOpen && p.boardOpen);
  p.chooseShape(24, true);
  p.settings.gesture.singleFingerPan = true;
  assert.equal(p.routeDocumentTouch(1, { Id: 2, X: 12, Y: 12, Kind: PointerKind.Touch }), false);
  p.chooseBoardColor(0xff0aba11);
  p.taperIndex = 7;
  p.setWritingSize(5);
  assert.equal(p.widthMenu, 5);
  assert.equal(p.currentPacked, 0xff0aba11);
  assert.ok(p.controller.Tool === InkTool.Shape && p.controller.StickyShape);
  const pt = (x,y,t) => new PointerSample(2, x, y, 0.5, 0, 0, PointerKind.Pen, t);
  const draw = canceled => {
    p.controller.onPointerDown(pt(20, 120, 1));
    p.controller.onPointerMove(pt(90, 190, 30));
    p.controller.onPointerUp(pt(135, 215, 60), canceled);
  };
  draw(true);
  assert.equal(p.controller.ShapePreview.length, 0);
  draw(false);
  assert.ok(p.controller.ShapePreview.length);
  p.handleMobileCommand('navigateBack');
  assert.equal(p.controller.Tool, InkTool.Pen);
  assert.equal(p.controller.ShapePreview.length, 0);
  assert.equal(p.controller.Document.Count, 0);
  assert.equal(p.controller.History.UndoCount, 0);
  assert.ok(p.boardOpen);
  p.handleMobileCommand('navigateBack');
  assert.ok(!p.boardOpen && p.mode === 'annotate');
});

test('shape navigation dismisses polygons, the named library and the toolbar popup in order', () => {
  const p = page();
  p.openBoard();
  p.toolOptions('shapes');
  p.shapeLibrary = true;
  p.shapePolygons = true;
  p.handleMobileCommand('navigateBack');
  assert.ok(!p.shapePolygons && p.shapeLibrary && p.shapeOpen);
  assert.ok(p.onBackPress() && !p.shapeLibrary && p.shapeOpen);
  p.handleMobileCommand('navigateBack');
  assert.ok(!p.shapeOpen && p.boardOpen);
  p.toolOptions('shapes');
  p.shapeLibrary = true;
  p.chooseShape(24, true);
  assert.ok(!p.shapeLibrary && !p.shapeOpen && p.controller.StickyShape);
  assert.ok(p.onBackPress() && p.controller.Tool === InkTool.Pen && p.boardOpen);
});

test('tablet tools restore the last shape, keep marker and wash widths separate, and clamp eraser size', () => {
  const p = page();
  p.openBoard();
  p.handleMobileCommand('shapes');
  assert.ok(p.shapeOpen);
  p.chooseShape(13, true);
  assert.equal(p.controller.Tool, InkTool.Shape);
  assert.ok(p.controller.StickyShape && !p.shapeOpen);
  p.handleMobileCommand('pen');
  p.handleMobileCommand('shapes');
  assert.ok(!p.shapeOpen && p.controller.Tool === InkTool.Shape && !p.controller.StickyShape);
  p.handleMobileCommand('shapes');
  assert.ok(p.shapeOpen);
  p.toolOptions('highlighter');
  assert.ok(p.paletteOpen && p.paletteBrush === InkBrush.Highlighter && !p.shapeOpen);
  p.setWritingSize(36);
  p.toolOptions('inkWash');
  p.setWritingSize(60);
  assert.equal(p.settings.canvas.highlighterWidth, 18);
  assert.equal(p.settings.canvas.InkWashWidth, 60);
  for (const [v,r] of [[0,5],[112.5,56.25],[3e7,100],[NaN,100]]) {
    p.changeEraserDiameter(v);
    assert.equal(p.controller.EraserRadius, r);
  }
});

test('independent pen, ink-wash and highlighter preferences produce the actual board and editable PDF strokes', () => {
  const p = page();
  p.openBoard();
  p.controller.ConfigurePenWidths(3, 12);
  p.controller.InkWashWidth = 25;
  p.changeRegularInkStyle(5);
  const colors = [0xff2266a0, 0xffa03042, 0xff84cc16];
  const brushKinds = [InkBrush.Pen, InkBrush.InkWash, InkBrush.Highlighter];
  const signature = strokes => strokes.map(item => [
    item.Attributes.Color.packedArgb() >>> 0, item.Attributes.effectiveTaper(), item.Attributes.BaseWidth,
    item.Attributes.IsHighlighter, item.Attributes.effectiveTaper() === TaperKind.InkWash && item.InkWash !== null
  ]);
  const expected = [
    [colors[0], TaperKind.Natural, 3, false, false],
    [colors[1], TaperKind.InkWash, 25, false, true],
    [colors[2], TaperKind.None, 12, true, false]
  ];
  let clock = 0;
  function drawRow(brush, index) {
    p.activateInkBrush(brush, true);
    assert.equal(p.paletteBrush, brush);
    assert.equal(p.onBackPress(), true, 'Back closes the palette and keeps the selected tool');
    const sample = (x, delta) => new PointerSample(1, x, 60 + index * 40, 0.65, 0, 0,
      PointerKind.Pen, clock + delta);
    p.controller.onPointerDown(sample(22, 0));
    p.controller.onPointerMove(sample(55, 12));
    p.controller.onPointerMove(sample(99, 24));
    p.controller.onPointerUp(sample(140, 36));
    p.controller.FlushTouchLift();
    clock += 250;
  }
  brushKinds.forEach((brush, i) => p.changeBrushColor(colors[i], brush));
  brushKinds.forEach(drawRow);
  assert.deepEqual(signature(p.board.Current.Document.Strokes), expected);
  const boardCopy = new BoardDocument();
  boardCopy.loadJson(p.board.saveBoardJson());
  assert.deepEqual(signature(boardCopy.Current.Document.Strokes), expected);
  assert.equal(p.settings.canvas.regularInkStyle, 5);

  p.activateInkBrush(InkBrush.InkWash, false);
  p.pdfCanAnnotate = true;
  start(p, 'pdf');
  assert.equal(p.mode, 'courseware');
  brushKinds.forEach(drawRow);
  assert.deepEqual(signature(p.courseware.Current.Strokes), expected);
  const bytes = encodePdfInk(p.courseware.Current.Strokes);
  const restored = restorePdfPages([{ page: 0, width: 750, data: Buffer.from(bytes).toString('base64'), layers: '',
    contours: '' }], 1, base64 => Buffer.from(base64, 'base64')).pages.get(0);
  assert.deepEqual(signature(restored), expected);

  p.activateInkBrush(InkBrush.Pen, false);
  p.pdfCanAnnotate = false;
  p.handleMobileCommand('inkWash');
  assert.equal(p.controller.Tool, InkTool.Pen);
  assert.equal(p.taperIndex, 5);
  assert.equal(p.paletteOpen, false);
  p.exitCourseware(false, true, true);
  assert.equal(p.mode, 'board');
  assert.equal(p.currentInkBrush(), InkBrush.InkWash);
  assert.equal(p.settings.canvas.regularInkStyle, 5);
  assert.deepEqual(signature(p.board.Current.Document.Strokes), expected);
});

function stroke() {
  const ink = new InkStroke(new StrokeAttributes());
  ink.restorePoints([new InkPoint(5, 5, .6, 2, 32), new InkPoint(72, 40, .8, 3, 90)]);
  ink.complete();
  return ink;
}
function start(p, kind = 'docx') {
  p.startCourseware(archive(), 2, 1, 'fixture.' + kind, kind, false, {});
}

test('the whiteboard PDF picker preserves the original work on cancellation and cannot route Office files', async () => {
  const choices = [[], [uri + 'wrong.docx']];
  const picked = [];
  const p = page({
    picker: { DocumentViewPicker: class {
      select(options) { picked.push(options.fileSuffixFilters[0]); return choices.shift(); }
    } },
    coursewareFileName: path => path.split('/').at(-1),
    importCoursewareFile: () => assert.fail('unexpected document staging')
  });
  p.openBoard();
  const previous = p.board.Current;
  p.controller.InsertStrokes([stroke()], 'original ink');
  await p.openCourseware(false, null, p.board);
  await p.openCourseware(false, null, p.board);
  assert.deepEqual(picked, ['.pdf', '.pdf']);
  assert.deepEqual(p.toasts, ['app.pdf.openInvalid']);
  assert.equal(p.mode, 'board');
  assert.equal(p.board.Current, previous);
  assert.equal(p.controller.Document.Count, 1);
  assert.equal(p.controller.History.UndoCount, 1);
});

for (const action of ['back', 'insert']) {
  test(`one-time PDF selection in a side board can ${action} without rewriting reader recovery`, async () => {
    const bytes = Buffer.from('%PDF-1.4\nsynthetic plumbing fixture\n%%EOF\n');
    const hash = createHash('sha256').update(bytes).digest('hex');
    const detached = [];
    let renders = 0;
    let validations = 0;
    const stored = archive();
    stored.activate = () => assert.fail('an import must not activate the persistent recovery');
    stored.session.open(2);
    stored.session.pageDocument(1).add(stroke());
    const CopyablePdf = class {
      PageCount = 2;
      canAnnotate = true;
      canCopy = true;
      open() { return PdfOpenResult.Opened; }
      allowsRecovery() { return true; }
      pageSize() { return [500, 600]; }
      renderPage() { return {}; }
      close() {}
    };
    const p = page({
      DEBUG: false, CoursewarePdfSource: CopyablePdf, MAX_BOARD_PDF_BYTES: 12000, MAX_BOARD_PDF_TRANSFER: 4000,
      fileIo: { statSync: () => ({ size: bytes.length }), stat: async () => ({ size: bytes.length }) },
      picker: { DocumentViewPicker: class { select() { return [uri + 'chapter.pdf']; } } },
      coursewareFileName: path => path.split('/').at(-1),
      documentDataSha256: () => hash, VerifiedBoardPdf, pdfBoardPage, pdfBoardTransform,
      util: { generateRandomUUID: () => 'test', Base64Helper: class {
        encodeToStringSync(data) { return Buffer.from(data).toString('base64'); }
      } }
    });
    Object.assign(p, {
      restoreCoursewareBundle: async () => stored,
      detachCoursewareRecovery: discard => detached.push(discard),
      boardArea: () => ({ width: 600, height: 480, top: 40 }),
      renderBoardPdfImage: async () => { renders++; return Uint8Array.from([0xff, 0xd8, 0xff, 0xd9]); },
      isWord: () => false, isPresentation: () => false,
      boardPdfBridge: {
        prepareBoardPdfPages: async () => true,
        takeBoardPdfPage: async () => new Uint8Array(bytes),
        validateBoardPdfPage: async () => { validations++; return true; },
        discard: async () => {}
      }
    });
    p.settings.behavior.isAutoSaveStrokesInPowerPoint = true;
    p.openBoard();
    p.toggleSideBoard();
    const side = p.sideBoard;
    const original = side.Current;
    await p.openCourseware(false, null, side);
    assert.equal(p.pdfOrganizerImportOnly, true);
    assert.equal(p.pdfOrganizerOpen, true);
    assert.equal(p.autoSaveCourseware(), false);
    if (action === 'back') p.closePageOrganizer();
    else await p.importPdfPages([1], [0, 0]);
    assert.deepEqual(detached, [false]);
    assert.equal(p.mode, 'board');
    assert.equal(p.board, side);
    assert.equal(p.sideBoardOpen, true);
    assert.equal(p.mainBoard.PageCount, 1);
    assert.equal(side.Pages[0], original);
    assert.equal(p.pdfOrganizerImportOnly, false);
    if (action === 'insert') {
      assert.equal(side.PageCount, 2);
      assert.equal(side.CurrentIndex, 1);
      assert.equal(side.Current.Document.Count, 1);
      assert.equal(side.Current.Images[0].PdfSource.Sha256, hash);
      assert.equal(side.Current.Images[0].Data, '/9j/2Q==');
      assert.equal(renders, 1);
      assert.equal(validations, 1);
    } else assert.equal(side.PageCount, 1);
  });
}

test('board page cards preserve negative coordinates, visible ink, large object fallbacks and bounded work', () => {
  const p = page();
  p.openBoard();
  const record = p.board.Current;
  const ink = stroke();
  p.controller.InsertStrokes([ink], 'line');
  record.Name = 'Lesson';
  record.Images = [{ Name: 'A', ContentType: 'image/png', Data: 'AA==', Width: 48, Height: 40, Left: -90,
    Top: -20, Transform: [1, 0, 0, 1, 4, 8] }];
  record.Media = [{ Name: 'B', ContentType: 'video/mp4', Data: '', PosterData: 'A'.repeat(2 ** 21), Width: 48,
    Height: 56, Left: 270, Top: 200, Transform: null }];
  record.TextObjects = [{ Content: 'Note', Left: 160, Top: 60 }];
  record.FormulaObjects = [{ Latex: 'x^2', Left: 210, Top: 80 }];
  p.handleMobileCommand('pages');
  const model = p.previewBoardPage(0, 144, 88);
  assert.equal(model.name, '1 · Lesson');
  assert.equal(model.paths.length, 1);
  assert.equal(model.paths[0].points.length, 4);
  assert.deepEqual([...model.items.map(item => item.label)], ['A', 'B', 'Note', 'x^2']);
  assert.equal(model.items[0].source, 'data:image/png;base64,AA==');
  assert.equal(model.items[1].source, '');
  for (const { box } of model.items) {
    assert.ok(box[0] >= 3.999 && box[1] >= 3.999 && box[2] < 140.001 && box[3] < 84.001);
  }
  assert.equal(record.Images[0].Left, -90);
  const long = stroke();
  long.restorePoints(Array.from({ length: 250 }, (_, i) => new InkPoint(i, 2 * i, 1, 2, i)));
  const many = boardPreview('many', '#fff', Array(10000).fill(long), Array(3000).fill(model.items[0]), 120, 70, [300, 500]);
  assert.equal(many.items.length, 40);
  assert.equal(many.paths.length, 160);
  assert.equal(many.paths[0].points.length, 80);
  assert.ok(many.paths[0].points.at(-1) > 65);
  assert.equal(long.Count, 250);
});

test('duplicate and reorder preserve the selected page, independent content, history, layers and byte limits', () => {
  const p = page({ util: { generateRandomUUID: () => '' } });
  p.openBoard();
  const original = p.board.Current;
  p.handleMobileCommand('layerAdd');
  p.controller.InsertStrokes([stroke()], 'original');
  original.Document.Strokes[0].FileId = 'old-id';
  p.handleMobileCommand('layerAdd');
  const originalEdits = p.controller.History.UndoCount;
  assert.equal(originalEdits, 3); // Two layer additions and the stroke between them.
  original.TextObjects = [{ Content: 'note', Transform: [1, 0, 0, 1, 7, 8] }];
  original.FormulaObjects = [{ Latex: 'x' }];
  original.Images = [{ Id: 'pic', Data: 'AAAA', Transform: [1, 0, 0, 1, 20, 30] }];
  original.Media = [{ Id: 'video', Data: 'BBBB', Transform: null }];
  p.handleMobileCommand('pages');
  p.handleMobileCommand('duplicatePage');
  const copy = p.board.Current;
  assert.equal(p.boardPageCount, 2);
  assert.equal(p.activeInkLayer, 2);
  assert.equal(p.inkLayerCount, 3);
  assert.notEqual(copy, original);
  assert.notEqual(copy.Document.Strokes[0], original.Document.Strokes[0]);
  assert.notEqual(copy.Document.Strokes[0].Attributes, original.Document.Strokes[0].Attributes);
  assert.equal(copy.Document.Strokes[0].FileId, null);
  assert.notEqual(copy.Images[0].Id, 'pic');
  assert.notEqual(copy.Media[0].Id, 'video');
  assert.notEqual(copy.Images[0].Transform, original.Images[0].Transform);
  assert.notEqual(copy.ViewTransform, original.ViewTransform);
  assert.notEqual(copy.Viewport, original.Viewport);
  copy.TextObjects[0].Transform[4] = 0;
  copy.FormulaObjects[0].Latex = 'y';
  assert.equal(original.TextObjects[0].Transform[4], 7);
  assert.equal(original.FormulaObjects[0].Latex, 'x');
  assert.equal(p.controller.History.UndoCount, 0);
  p.controller.InsertStrokes([stroke()], 'extra');
  p.handleMobileCommand('pageMoveUp');
  assert.equal(p.board.Current, copy);
  assert.equal(p.boardIndex, 0);
  assert.equal(p.controller.Document.Count, 2);
  p.undoAction();
  assert.equal(copy.Document.Count, 1);
  p.handleMobileCommand('jump:1');
  assert.equal(p.board.Current, original);
  assert.equal(p.controller.History.UndoCount, originalEdits);
  p.handleMobileCommand('jump:0');
  p.redoAction();
  assert.equal(copy.Document.Count, 2);
  assert.equal(original.Document.Count, 1);
  p.handleMobileCommand('pageMoveDown');
  assert.equal(p.boardIndex, 1);
  assert.equal(p.board.Current, copy);
  for (const index of [0.5, -1, 1, 2, NaN]) assert.equal(p.board.moveCurrentPage(index), false);
  copy.Media[0].Data = 'A'.repeat(800000);
  p.handleMobileCommand('duplicatePage');
  assert.equal(p.boardPageCount, 2);
  assert.equal(p.toasts.at(-1), 'modules.pdf.module.importTooLarge');
  while (p.board.PageCount < 99) p.board.addPage();
  assert.equal(p.board.duplicateCurrentPage('another'), false);
});

test('board undo follows ink and media in edit order and keeps a separate redo branch for each page', async () => {
  const p = page();
  p.refreshScene = () => p.syncHistoryButtons();
  const c = p.controller;
  c.Invalidated = p.refreshScene;
  p.openBoard();
  const original = p.board.Current, first = stroke(), last = stroke(), image = { Id: 'sample' };
  assert.ok(!p.canUndo && !p.canClear);
  c.InsertStrokes([first], 'first');
  original.Images.push(image);
  original.History.push({ name: 'insert', redo: () => original.Images.push(image), undo: () => original.Images.pop() });
  c.InsertStrokes([last], 'last');
  assert.equal(c.History.UndoCount, 3);
  p.undoAction();
  assert.deepEqual(c.Document.Strokes, [first]);
  assert.deepEqual(original.Images, [image]);
  p.undoAction();
  assert.equal(original.Images.length, 0);
  assert.ok(p.canUndo && p.canRedo && p.canClear);
  p.handleBoardCommand('pageAdd');
  assert.ok(!p.canUndo && !p.canRedo && !p.canClear);
  c.InsertStrokes([stroke()], 'other page');
  p.board.navigate(-1);
  p.syncBoard();
  p.redoAction();
  assert.deepEqual(original.Images, [image]);
  p.redoAction();
  assert.deepEqual(c.Document.Strokes, [first, last]);
  p.confirmPageRemoval(true);
  assert.equal(p.yesNoOpen, true);
  p.finishDecision(true);
  assert.ok(!p.canClear && p.canUndo);
  p.undoAction();
  assert.deepEqual(original.Images, [image]);
  assert.deepEqual(c.Document.Strokes, [first, last]);
  c.InsertStrokes([stroke()], 'new branch');
  assert.equal(p.canRedo, false);
  p.confirmPageRemoval(true);
  p.board.navigate(1);
  p.syncBoard();
  p.finishDecision(true);
  assert.equal(c.Document.Count, 1);
  p.undoAction();
  assert.equal(c.Document.Count, 0);
  assert.equal(original.Document.Count, 3);
});

test('switching Word or slide pages keeps each page’s own undo/redo and reopening starts clean', async () => {
  for (const kind of ['docx', 'pptx']) {
    const p = page();
    start(p, kind);
    const c = p.controller;
    p.officeSource.render = async () => ({ bitmap: {} });
    p.applyOfficePage = noop;
    const first = stroke(), second = stroke();
    c.InsertStrokes([second], 'second page');
    p.undoAction();
    await p.showCoursewarePage(0);
    assert.equal(p.coursewareIndex, 0);
    assert.equal(c.History.CanRedo, false);
    c.InsertStrokes([first], 'first page');
    await p.showCoursewarePage(1);
    p.redoAction();
    assert.deepEqual(c.Document.Strokes, [second]);
    await p.showCoursewarePage(0);
    assert.deepEqual(c.Document.Strokes, [first]);
    p.undoAction();
    assert.equal(c.Document.Count, 0);
    start(p, kind);
    assert.equal(c.History.CanUndo || c.History.CanRedo, false);
  }
});

test('Android resume page and layer follow the exported pages and clamp to the actual board', () => {
  const p = page();
  p.openBoard();
  const file = { Format: 'inkcanvas-board', Version: 4, Background: 'White', GridSpacing: 28,
    AndroidPageIndex: 15, Pages: [
      { Strokes: [], Images: [], Media: [], InkLayerCount: 3, AndroidLayer: -1 },
      { Strokes: [], Images: [], Media: [], InkLayerCount: 4, AndroidLayer: 91 }
    ] };
  p.board.loadJson(JSON.stringify(file));
  p.syncBoard();
  assert.equal(p.boardIndex, 1);
  assert.equal(p.activeInkLayer, 3);
  assert.equal(p.board.Pages[0].ActiveInkLayer, 0);
  p.handleBoardCommand('layers');
  p.handleMobileCommand('layer:2');
  const saved = JSON.parse(p.board.saveBoardJson());
  assert.equal(saved.AndroidPageIndex, 1);
  assert.equal(saved.Pages[1].AndroidLayer, 2);
  assert.equal(saved.Pages[0].AndroidLayer, undefined);
  const onePage = JSON.parse(p.board.savePageJson(1));
  assert.equal(onePage.AndroidPageIndex, undefined);
  assert.equal(onePage.Pages[0].AndroidLayer, 2);
  const copy = new BoardDocument();
  copy.loadJson(JSON.stringify(onePage));
  assert.equal(copy.CurrentIndex, 0);
  assert.equal(copy.Current.ActiveInkLayer, 2);
  copy.loadJson(JSON.stringify({ ...file, AndroidPageIndex: -9 }));
  assert.equal(copy.CurrentIndex, 0);
  assert.equal(copy.Current.ActiveInkLayer, 0);
});

test('paper chooser, page preview and both save paths preserve a dotted Android grid and spacing', () => {
  const p = page();
  p.drawBoardGrid = noop;
  p.openBoard();
  const androidBoard = JSON.stringify({ Format: 'inkcanvas-board', Version: 4, Background: 'White',
    GridSpacing: 40, Pages: [{ Strokes: [], Images: [], Media: [], Background: 'Grid', AndroidDotted: true, GridSpacing: 32 }] });
  p.board.loadJson(androidBoard);
  p.syncBoard();
  assert.equal(p.boardBackground, BoardBackground.Dotted);
  assert.equal(p.previewBoardPage(0, 128, 82).pattern, 'Dotted');
  p.handleBoardCommand('paper');
  p.handleMobileCommand('spacing:54');
  assert.equal(p.mobileSheet, 'paper');
  assert.equal(p.board.Current.GridSpacing, 54);
  p.handleMobileCommand('spacing:NaN');
  assert.equal(p.board.Current.GridSpacing, 54);
  p.handleMobileCommand('paper:Grid');
  assert.equal(p.board.Current.Paper, 'Grid');
  assert.equal(JSON.parse(p.board.savePageJson(0)).Pages[0].AndroidDotted, undefined);
  p.handleBoardCommand('paper');
  p.handleMobileCommand('paper:Dotted');
  assert.equal(p.mobileSheet, '');
  for (const saved of [p.board.savePageJson(0), p.board.saveBoardJson()]) {
    const wire = JSON.parse(saved).Pages[0];
    assert.equal(wire.Background, 'Grid');
    assert.equal(wire.AndroidDotted, true);
    assert.equal(wire.GridSpacing, 54);
    const reader = new BoardDocument();
    reader.loadJson(saved);
    assert.equal(reader.Current.Paper, 'Dotted');
    assert.equal(reader.Current.GridSpacing, 54);
  }
  for (const name of ['White', 'Black', 'Green', 'Cream', 'Grid', 'Lined', 'Coordinate', 'Dotted']) {
    p.handleBoardCommand('paper');
    p.handleMobileCommand('paper:' + name);
    const copy = new BoardDocument();
    copy.loadJson(p.board.savePageJson(0));
    assert.equal(copy.Current.Paper, name);
  }
});

test('mobile Back walks through layers and pages, while Close returns directly to the board', () => {
  const p = page();
  p.openBoard();
  p.handleBoardCommand('more');
  p.handleMobileCommand('pages');
  p.handleMobileCommand('layers');
  p.handleMobileCommand('layerAdd');
  assert.equal(p.mobileSheet, 'layers');
  assert.equal(p.onBackPress(), true);
  assert.equal(p.mobileSheet, 'pages');
  p.handleMobileCommand('back');
  assert.equal(p.mobileSheet, 'more');
  p.handleMobileCommand('files');
  p.handleMobileCommand('dismiss');
  assert.equal(p.mobileSheet, '');
  p.handleBoardCommand('pages');
  p.onBackPress();
  assert.equal(p.mobileSheet, '');
});

test('gesture, layers, repeated pen taps and toolbar boundaries use actual UI command handlers', () => {
  const p = page();
  p.openBoard();
  p.handleBoardCommand('highlighter');
  assert.equal(p.paletteOpen, false);
  p.handleBoardCommand('highlighter');
  assert.equal(p.paletteOpen, true);
  p.handleAction('tools');
  assert.ok(!p.paletteOpen && p.toolsOpen);
  p.handleAction('gesture');
  assert.ok(!p.toolsOpen && p.settingsOpen && p.settingsCategoryOpen);
  assert.equal(p.settingsPage, 2);
  assert.equal(p.selectedId, 'highlighter');
  p.handleBoardCommand('layers');
  p.handleMobileCommand('layerAdd');
  assert.equal(p.activeInkLayer, 1);
  assert.equal(p.mobileSheet, 'layers');
  p.handleMobileCommand('layer:0');
  assert.equal(p.activeInkLayer, 0);
  assert.equal(p.mobileSheet, '');
  Object.assign(p, { barFrameX: 35, barFrameY: 160, barFrameW: 250, barFrameH: 56, barDragX: -800, barDragY: 500 });
  p.clampBarToWindow();
  assert.deepEqual([p.barDragX, p.barDragY], [-35, 24]);
});

test('ink layer actions share the page timeline, preserve objects and reject a stale confirmation', () => {
  const p = page();
  p.openBoard();
  p.refreshScene = () => p.syncHistoryButtons();
  const boardPage = p.board.Current;
  const c = p.controller;
  const ink = [stroke(), stroke(), stroke()];
  const text = [{ Text: 'A' }];
  boardPage.TextObjects = text;
  for (let i = 0; i < 3; i++) {
    if (i > 0) p.handleMobileCommand('layerAdd');
    assert.equal(p.activeInkLayer, i);
    assert.equal(c.InsertStrokes([ink[i]], 'layer ink'), true);
  }
  const layers = () => c.Document.Strokes.map(s => s.InkLayerIndex);
  assert.deepEqual(layers(), [0, 1, 2]);
  p.handleMobileCommand('layer:1');
  p.handleBoardCommand('layers');
  p.handleMobileCommand('layerDelete');
  assert.equal(p.yesNoOpen, true);
  assert.equal(p.onBackPress(), true);
  assert.equal(p.mobileSheet, 'layers');
  p.finishDecision(true);
  assert.deepEqual(c.Document.Strokes, ink);
  p.handleMobileCommand('layerDelete');
  p.switchBoardLayer(0);
  p.finishDecision(true);
  assert.deepEqual(c.Document.Strokes, ink);
  p.switchBoardLayer(1);
  p.handleMobileCommand('layerDelete');
  p.finishDecision(true);
  assert.equal(p.inkLayerCount, 2);
  assert.equal(p.activeInkLayer, 1);
  assert.deepEqual(layers(), [0, 1]);
  assert.equal(c.Document.Strokes[1], ink[2]);
  assert.equal(boardPage.TextObjects, text);
  p.undoAction();
  assert.equal(p.inkLayerCount, 3);
  assert.deepEqual(c.Document.Strokes, ink);
  assert.deepEqual(layers(), [0, 1, 2]);
  p.redoAction();
  p.handleMobileCommand('layerClear');
  p.finishDecision(true);
  assert.equal(p.inkLayerCount, 2);
  assert.equal(p.layerHasInk, false);
  assert.deepEqual(c.Document.Strokes, [ink[0]]);
  p.undoAction();
  p.undoAction();
  p.undoAction();
  assert.deepEqual(c.Document.Strokes, ink.slice(0, 2));
  p.undoAction();
  assert.equal(p.activeInkLayer, 1);
  assert.equal(p.inkLayerCount, 2);
  p.redoAction();
  assert.equal(p.activeInkLayer, 2);
  p.redoAction();
  assert.deepEqual(c.Document.Strokes, ink);
  assert.equal(boardPage.TextObjects, text);
  const copy = new BoardDocument();
  copy.loadJson(p.board.saveBoardJson());
  assert.equal(copy.Current.ActiveInkLayer, 2);
  assert.equal(copy.Current.Document.InkLayerCount, 3);
});

test('single finger navigation leaves the pen active and synchronizes the board or document without creating strokes', () => {
  for (const kind of ['board', 'pdf', 'docx', 'pptx']) {
    const p = page();
    if (kind === 'board') p.openBoard();
    else {
      start(p, kind);
      Object.assign(p, { windowWidth: 1200, windowHeight: 800, coursewareSize: [1200, 800], coursewareZoom: 2 });
      p.updateCoursewareTransform();
    }
    p.controller.Tool = InkTool.Pen;
    const point = (type, Id, X, Kind = PointerKind.Touch) => p.routeDocumentTouch(type, { Id, X, Y: 100, Kind });
    assert.equal(point(1, 5, 400), false);
    p.handleMobileCommand('fingerPan');
    assert.equal(p.settings.gesture.singleFingerPan, true);
    const origin = p.controller.ViewTransform.M31;
    assert.equal(point(1, 5, 400), true);
    assert.equal(point(2, 5, 384), true);
    assert.equal(p.controller.ViewTransform.M31, origin - 16);
    const zoom = p.controller.ViewTransform.M11;
    assert.ok(point(1, 6, 484) && point(2, 6, 504));
    assert.ok(p.controller.ViewTransform.M11 > zoom);
    assert.ok(point(3, 6, 504) && point(3, 5, 384));
    assert.equal(point(1, 1, 500, PointerKind.Pen), false);
    assert.equal(point(1, 1, 500, PointerKind.Mouse), false);
    assert.equal(p.controller.Tool, InkTool.Pen);
    assert.equal(p.controller.Document.Count, 0);
    p.handleMobileCommand('fingerPan');
    assert.equal(point(1, 1, 502), false);
  }
});

test('whiteboard finger navigation and the hand tool honor independent pinch settings', () => {
  for (const tool of [InkTool.Pen, InkTool.Pan]) {
    const p = page();
    p.openBoard();
    p.controller.Tool = tool;
    p.settings.gesture.singleFingerPan = tool === InkTool.Pen;
    p.settings.gesture.isEnableTwoFingerZoom = true;
    p.settings.gesture.isEnableTwoFingerTranslate = false;
    p.settings.gesture.isEnableTwoFingerRotation = true;
    p.applyGestures();
    p.controller.TransformCenterOption = 2;
    const touch = (type, Id, X, Y) => assert.equal(p.routeDocumentTouch(type, { Id, X, Y, Kind: PointerKind.Touch }), true);
    touch(1, 1, 50, 150);
    touch(1, 2, 150, 150);
    touch(2, 1, 110, 42);
    touch(2, 2, 110, 242);
    const view = p.controller.ViewTransform;
    assert.ok(Math.abs(view.M11) < 1e-8 && view.M12 > 1.8);
    assert.ok(Math.abs(100 * view.M11 + 150 * view.M21 + view.M31 - 100) < 1e-8);
    assert.ok(Math.abs(100 * view.M12 + 150 * view.M22 + view.M32 - 150) < 1e-8);
    touch(4, 2, 870, 570);
    assert.equal(p.controller.ViewTransform, view);
    assert.equal(p.pdfPanPoints.size, 0);
    assert.equal(p.controller.IsViewManipulating, false);
    assert.equal(p.controller.Document.Count, 0);
    assert.equal(p.controller.Tool, tool);
  }
});

test('single-page pinch, pan, cancellation and fit adjust the bitmap and the ink together', () => {
  for (const kind of ['pdf', 'docx', 'pptx']) {
    const p = page();
    start(p, kind);
    Object.assign(p, { windowWidth: 960, windowHeight: 700, coursewareSize: [1000, 600] });
    p.updateCoursewareTransform();
    const original = p.coursewareImageRect.slice();
    p.controller.Tool = InkTool.Pan;
    const touch = (type, Id, X, Y) => assert.equal(p.routeDocumentTouch(type, { Id, X, Y }), true);
    touch(1, 0, 480, 350);
    touch(1, 1, 570, 350);
    touch(2, 1, 660, 350);
    touch(3, 1, 660, 350);
    const x = p.coursewareImageRect[0];
    touch(2, 0, 498, 370);
    touch(4, 0, 498, 370);
    assert.equal(p.pdfPanPoints.size, 0);
    assert.equal(p.coursewareZoom, 2);
    assert.equal(p.coursewareImageRect[0], x + 18);
    const [left, top, width] = p.coursewareImageRect;
    const view = p.controller.ViewTransform;
    assert.deepEqual([view.M31, view.M32, view.M11 * 1000], [left, top, width]);
    p.fitCourseware();
    assert.deepEqual(p.coursewareImageRect, original);
    p.controller.Tool = InkTool.Pen;
    assert.equal(p.routeDocumentTouch(1, { Id: 0, X: 490, Y: 360 }), false);
  }
});

test('a failed or stale return from continuous PDF leaves the visible page intact and the toolbar responsive', async () => {
  for (const failed of ['null', 'throw', 'stale']) {
    const p = page();
    start(p, 'pdf');
    const layout = { pages: [] };
    let releases = 0;
    Object.assign(p, { pdfReading: layout, pdfReadingMode: 2, pdfPageSizes: [[20, 28], [20, 28]],
      clearPdfReading: () => assert.fail('cleared the existing view') });
    p.pdfSource.renderPage = async () => {
      if (failed === 'throw') throw new Error('bad preview');
      if (failed === 'null') return null;
      p.coursewareIndex = 0;
      return { release() { releases++; } };
    };
    await p.setPdfReadingMode(0);
    assert.equal(p.pdfReading, layout);
    assert.equal(p.pdfReadingMode, 2);
    assert.equal(p.coursewareBusy, false);
    assert.equal(releases, failed === 'stale' ? 1 : 0);
    assert.equal(p.toasts.length, failed === 'stale' ? 0 : 1);
  }
});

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
  const p = page({ CoursewarePdfSource: class {
    open() { return PdfOpenResult.PasswordRequired; }
    close() {}
  } });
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
  p.coursewarePassword = '';
  await p.unlockCoursewarePdf();
  assert.equal(p.coursewarePasswordError, false);
  assert.equal(p.coursewarePasswordOpen, true);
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

for (const [origin, activeLayer] of [['annotate', 1], ['board', 0], ['board', 1], ['side', 0], ['side', 1]]) {
  test(`${origin} layer ${activeLayer} survives chained Office and PDF switches with tool, selection and undo/redo`, async () => {
    const p = page(), c = p.controller;
    if (origin !== 'annotate') p.openBoard();
    if (origin === 'side') {
      p.sideBoard = new BoardDocument();
      p.toggleSideBoard();
    }
    const old = c.Document, oldBoard = p.board;
    old.restoreInkLayers(2);
    c.SetActiveInkLayer(activeLayer);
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
    assert.equal(c.ActiveInkLayer, activeLayer);
    assert.deepEqual(matrixToArray(c.ViewTransform), transform);
    assert.equal(c.History, history);
    assert.equal(c.History.UndoCount, 1);
    assert.equal(c.History.RedoCount, 1);
    assert.equal(p.selectedId, 'select');
    assert.equal(c.Tool, InkTool.Select);
    assert.equal(c.CloneMode, true);
    assert.equal(c.Selection[0], kept);
    assert.equal(c.SelectedElements.length, origin !== 'annotate' && activeLayer === 0 ? 1 : 0);
    if (origin !== 'annotate') {
      assert.equal(p.board.Current.Images[0].Id, 'visible');
      assert.ok(c.DrawingObjects.some(item => item.Element?.id() === 'visible'));
    }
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

test('Back while opening a large document abandons the candidate, including late PDF and Office render results', async () => {
  for (const stage of ['copy', 'pdf', 'office']) {
    let resolve;
    const wait = new Promise(done => { resolve = done; });
    let renders = 0, released = 0, discarded = 0;
    const p = page({
      importCoursewareFile: async () => stage === 'copy' ? await wait : 'fresh',
      CoursewarePdfSource: class {
        PageCount = 2;
        canAnnotate = true;
        open() { return PdfOpenResult.Opened; }
        close() { discarded++; }
        allowsRecovery() { return true; }
        pageSize() { return [100, 80]; }
        renderPage() { renders++; return wait; }
      }
    });
    p.openBoard();
    p.controller.InsertStrokes([stroke()], 'draft');
    const board = p.controller.Document;
    const history = p.controller.History;
    p.officeSource.open = () => { renders++; return wait; };
    p.officeSource.discard = async () => { discarded++; };
    p.loadEditablePdfInk = async file => file;
    const ext = stage === 'office' ? 'docx' : 'pdf';
    const task = p.openCourseware(false, { uri: uri + 'candidate.' + ext, format: ext });
    await tick();
    assert.ok(p.openingDocumentName.endsWith('.' + ext));
    assert.ok(p.coursewareBusy);
    assert.equal(renders, stage === 'copy' ? 0 : 1);
    assert.ok(p.onBackPress());
    assert.equal(p.openingDocumentName, '');
    assert.ok(p.boardOpen);
    const bitmap = { release: async () => { released++; } };
    resolve(stage === 'copy' ? 'fresh' : stage === 'pdf' ? bitmap : { page: { bitmap }, count: 2, index: 0 });
    await task;
    assert.equal(p.controller.Document, board);
    assert.equal(p.controller.History, history);
    assert.equal(board.Count, 1);
    assert.equal(discarded, stage === 'copy' ? 0 : 1);
    assert.equal(released, discarded);
    assert.deepEqual(p.deleted, ['courseware-test.' + ext]);
    assert.ok(!p.openingDocumentCancelled && !p.openingDocumentName && !p.coursewareBusy);
  }
});

test('PDF staging errors release every candidate and retain the current reader, recovery and source file', async () => {
  for (const failure of ['archive', 'secondPage', 'firstBitmap', 'changedInk', 'cancel']) {
    let closed = 0, released = 0;
    const p = page({ CoursewarePdfSource: class {
      PageCount = 2;
      canAnnotate = true;
      constructor(_, local) { this.local = local; }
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
    assert.equal(closed, failure === 'firstBitmap' ? 2 : 1);
    assert.equal(released, failure === 'changedInk' ? 1 : 0);
    const expectedDeleted = failure === 'firstBitmap' ? ['clean.pdf', 'clean.pdf'] : ['clean.pdf'];
    assert.deepEqual(p.deleted, failure === 'archive' || failure === 'cancel' ? [] : expectedDeleted);
    assert.equal(p.courseware, previous);
    assert.equal(p.coursewareReturn, point);
    assert.equal(p.coursewareSourcePath, '/sandbox/previous.docx');
  }
});

test('a blank native PDF preview retries locally before replacing the current document', async () => {
  const rendered = [], closed = [];
  const p = page({ CoursewarePdfSource: class {
    PageCount = 2;
    canAnnotate = true;
    constructor(_, local) { this.local = local; }
    open() { return PdfOpenResult.Opened; }
    allowsRecovery() { return true; }
    close() { closed.push(this.local); }
    pageSize() { return [100, 80]; }
    renderPage() {
      rendered.push(this.local);
      return this.local ? { release: noop } : null;
    }
  } });
  start(p);
  p.replacingSession = p.courseware;
  p.replacingVersions = p.courseware.captureVersions();
  assert.equal(await p.openPdfCourseware('/sandbox/input.pdf', 'fresh', 'input.pdf', '', null), true);
  assert.deepEqual(rendered, [false, true]);
  assert.deepEqual(closed, [false]);
  assert.equal(p.pdfSource.local, true);
});

test('PDF Kit failure falls back to the bundled reader and releases both readers if neither opens', async () => {
  for (const nativeStatus of [PdfOpenResult.Unavailable, PdfOpenResult.Invalid]) {
    for (const opened of [true, false]) {
      const openedReaders = [], closedReaders = [];
      const p = page({ CoursewarePdfSource: class {
        PageCount = 2;
        canAnnotate = true;
        constructor(_, local) { this.local = local; }
        open() {
          openedReaders.push(this.local);
          return this.local ? (opened ? PdfOpenResult.Opened : PdfOpenResult.Invalid) : nativeStatus;
        }
        close() { closedReaders.push(this.local); }
        allowsRecovery() { return true; }
        pageSize() { return [100, 80]; }
        renderPage() { return { release: noop }; }
      } });
      start(p);
      const previous = p.courseware;
      p.replacingSession = previous;
      p.replacingVersions = previous.captureVersions();
      const attempt = p.openPdfCourseware('/sandbox/input.pdf', 'fresh', 'input.pdf', '', null);
      if (opened) {
        assert.equal(await attempt, true);
        assert.equal(p.pdfSource.local, true);
        assert.equal(p.coursewareSourcePath, '/sandbox/input.pdf');
      } else {
        await assert.rejects(attempt, /app\.pdf\.openInvalid/);
        assert.equal(p.courseware, previous);
      }
      assert.deepEqual(openedReaders, [false, true]);
      assert.deepEqual(closedReaders, opened ? [false] : [false, true]);
    }
  }
});

test('the native PDF page limit is checked before allocating reader or recovery state', async () => {
  let closed = false;
  const p = page({ CoursewarePdfSource: class {
    PageCount = contract.pdf.maxPages + 1;
    open() { return PdfOpenResult.Opened; }
    allowsRecovery() { return true; }
    close() { closed = true; }
  } });
  p.restoreCoursewareBundle = async () => assert.fail('excessive page count reached recovery');
  await assert.rejects(p.openPdfCourseware('/sandbox/input.pdf', 'fresh', 'input.pdf', '', null), /app\.pdf\.openInvalid/);
  assert.equal(closed, true);
});
