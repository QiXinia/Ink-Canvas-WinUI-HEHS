import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import test from 'node:test';
import { InkTool } from '@inkcanvas/ink';
import { cameraSideControls, cameraSourcePoint, cameraViewportPoint, defaultCameraViewport, panCameraViewport }
  from '../harmony/entry/src/main/ets/pages/PaperCameraGeometry.ts';

const page = name => readFileSync(new URL(`../harmony/entry/src/main/ets/pages/${name}.ets`, import.meta.url), 'utf8');
const control = name => readFileSync(new URL(`../harmony/controls/src/main/ets/${name}.ets`, import.meta.url), 'utf8');
const methods = (source, names) => names.map(name => {
  const start = source.search(new RegExp(`^  (private )?(async )?${name}\\(`, 'm'));
  assert.ok(start >= 0, name);
  return source.slice(start, source.indexOf('\n  }', start) + 4);
}).join('\n');

test('presentation auto-clear is independent of whether selection ink is painted and leaves PDF and Word ink intact', () => {
  const source = page('Index');
  const hostClass = stripTypeScriptTypes(`class Host { ${methods(source, ['enterMouseMode'])} }`, { mode: 'transform' });
  const Host = new Function('InkTool', `return ${hostClass}`)(InkTool);
  for (const [mode, kind, protect, expected] of [
    ['annotate', '', true, 1], ['courseware', 'pptx', false, 1], ['courseware', 'pptx', true, 0],
    ['courseware', 'pdf', false, 0], ['courseware', 'docx', false, 0]
  ]) {
    let clears = 0;
    const host = Object.assign(new Host(), { mode, isPresentation: () => kind === 'pptx', canSnapshotInk: () => false,
      controller: { Tool: InkTool.Pen, Document: { Count: 1 }, ClearSelection() {}, Clear() { clears++; } },
      settings: { automation: { isAutoClearWhenExitingWritingMode: true }, behavior: {
        isNoClearStrokeOnSelectWhenInPowerPoint: protect, isShowStrokeOnSelectInPowerPoint: true
      } } });
    host.enterMouseMode();
    assert.equal(clears, expected, `${mode}/${kind}/${protect}`);
    assert.equal(host.controller.Tool, InkTool.Pan);
  }
  const skin = source.match(/SettingToggle\('settings.presentation.noClearOnSelect.title'[^]*?\n    \}\)/)[0];
  assert.doesNotMatch(skin, /isShowStrokeOnSelectInPowerPoint/);
  assert.match(source, /this\.settings = parseSettings\(settingsText\);[\s\S]{0,180}mainBoard\.Background = this\.settings\.canvas\.usingWhiteboard/);
  assert.match(source, /this\.controller\.Palm\.PptGestureEligible = this\.mode === 'courseware' && v/);
});

test('the frozen photo keeps its ink on cancellation and resuming restores the live orientation', async () => {
  const source = page('LivePaperPreview');
  const code = methods(source, ['changeView', 'resume', 'resumeCamera', 'requestCamera', 'confirmExit', 'hasStillChanges']);
  const previewClass = stripTypeScriptTypes(`class Preview { ${code} }`, { mode: 'transform' });
  const Preview = new Function('defaultCameraViewport', 't', `return ${previewClass}`)(defaultCameraViewport, key => key);
  let answer;
  const reopen = [];
  const ink = [{}];
  const still = {};
  const preview = Object.assign(new Preview(), { visible: true, inBackground: false, pending: '', visualizerPackage: {},
    active: {}, pointer: 7, stillPinchDistance: 90, still, ink, turns: 1, mirror: true, liveTurns: 1, liveMirror: true, hasLiveView: true,
    clearStill() { this.still = null; this.ink = []; }, start(...args) { reopen.push(args); }, info: { index: 2 },
    redrawStill() {}, updateSharedStill() {}, getUIContext: () => ({ getPromptAction: () => ({
      showDialog: () => new Promise(resolve => { answer = resolve; })
    }) })
  });
  preview.changeView(2, false);
  assert.equal(preview.pointer, -1);
  assert.equal(preview.active, null);
  assert.equal(preview.stillPinchDistance, 0);
  assert.equal(preview.ink, ink);
  preview.resume();
  answer({ index: 0 });
  await Promise.resolve();
  assert.equal(preview.still, still);
  assert.equal(reopen.length, 0);
  preview.resume();
  answer({ index: 1 });
  await Promise.resolve();
  assert.deepEqual(reopen, [[2, true]]);
  assert.equal(preview.turns, 1);
  assert.equal(preview.mirror, true);
});

test('selection launchers use the Windows icon and the lasso chooser uses the Windows mode contour', () => {
  const paths = control('SelectionRegionIcon');
  assert.match(paths, /iconSize: number = 24/);
  assert.match(paths, /Canvas\(this\.canvas\)\.width\(this\.iconSize\)\.height\(this\.iconSize\)/);
  assert.match(paths, /moveTo\(5, 22\)[\s\S]*bezierCurveTo\(24, 31, 34, 8, 19, 4\)[\s\S]*bezierCurveTo\(2, -1, -1, 16, 10, 22\)[\s\S]*bezierCurveTo\(15, 25, 20, 20, 15, 17\)/);
  for (const host of ['PhoneWorkspace', 'BoardDock', 'TabletWritingBar', 'DocumentTools']) {
    const source = host === 'DocumentTools' ? page(host) : control(host);
    assert.match(source, /WindowsGlyph\.SelectWpf/);
    assert.match(source, /id === 'select' && this\.active\(id\) && this\.lassoSelection\) \{\s*SelectionRegionIcon/);
  }
  assert.match(page('Index'), /id === 'select' && this\.selectedId === 'select' && this\.lassoSelection\) \{\s*SelectionRegionIcon/);
  assert.match(page('DocumentTools'), /'select', t\('board\.toolbar\.select'\), WindowsGlyph\.SelectWpf/);
  assert.match(control('SelectionModePanel'), /id === 'lasso'\) \{\s*SelectionRegionIcon/);
  assert.match(control('FloatingBar'), /button\.Id === 'select'[\s\S]{0,300}codepoint: WindowsGlyph\.SelectOverlay/);
  assert.match(control('FloatingBar'), /button\.Id === 'select' && this\.selectedId === 'select' && this\.lassoSelection\) \{\s*SelectionRegionIcon/);
  const phone = control('PhoneWorkspace');
  assert.match(phone, /this\.primary\(\)\.map\(\(item: PhoneTool\): string => item\.id\)/);
  assert.match(phone, /this\.unavailableTools\.includes\('visualizer'\) \?[\s\S]{0,95}new PhoneTool\('paperScan'/);
});

test('the BoardDock uses the desktop command glyphs and keeps paper and side board distinct', () => {
  const dock = control('BoardDock');
  assert.match(dock, /'pen', t\('board\.dock\.pen'\), WindowsGlyph\.Pen,/);
  assert.match(dock, /'more', t\('board\.toolbar\.more'\), WindowsGlyph\.Tools,/);
  assert.match(dock, /'paper', t\('board\.toolbar\.canvas'\), WindowsGlyph\.ColorBackground,/);
  assert.match(dock, /'boardSide', t\('board\.window\.sideBoardTitle'\), WindowsGlyph\.BoardWpf,/);
  const options = control('SelectionBar');
  for (const glyph of ['Copy', 'Color', 'Add', 'Subtract', 'Restart', 'Assistant', 'LRSwitch', 'Back', 'Close']) {
    assert.match(options, new RegExp(`WindowsGlyph\\.${glyph}\\b`));
  }
  assert.doesNotMatch(options, /Text\(fallback\)|'\\u219[45]'|[⧉↶✎]/u);
});

test('default illustration-only bars preserve visible labels by explicit preference and retain named long-press targets', () => {
  const source = page('Index');
  for (const bar of ['BoardDock', 'TabletWritingBar', 'DocumentTools']) {
    const direct = bar === 'DocumentTools' ? page(bar) : control(bar);
    assert.match(direct, /showLabels: boolean = false/);
    assert.match(direct, /LongPressGesture\(\{ repeat: false, duration: 420 \}\)/);
    assert.match(direct, /\.bindTips\(/);
    assert.match(direct, /\.accessibilityText\(/);
    assert.match(source, new RegExp(`${bar}\\(\\{[\\s\\S]{0,500}?showLabels: this\\.settings\\.appearance\\.isEnableDisPlayFloatBarText`));
  }
  assert.match(control('PhoneWorkspace'), /rail && this\.showToolbarLabels/);
});

test('command glyphs require registered project fonts and calculator operators remain literal inputs', () => {
  const glyphs = control('IconGlyph');
  assert.match(glyphs, /this\.fontReady && this\.useIconFont && this\.glyph\(\)\.char !== ''/);
  assert.match(glyphs, /inkIconReady && options\.useIconFont === true/);
  const fonts = page('InkIconFonts');
  assert.match(fonts, /fonts\.registerFont[\s\S]*fonts\.registerFont[\s\S]*setInkIconReady\(true\)/);
  const calculator = page('ClassroomPanel');
  assert.match(calculator, /\['4', '5', '6', '×'\]/);
  assert.match(calculator, /key === 'backspace'\) this\.expression = this\.expression\.slice\(0, -1\)/);
  assert.match(calculator, /WindowsGlyph\.(?:Backspace|Add|Subtract)/g);
  assert.doesNotMatch(calculator, /⌫|this\.Key\('[+−]', /u);
  for (const viewer of ['CloudPresentationViewer', 'PaperComparisonPane']) {
    const source = page(viewer);
    assert.match(source, /WindowsGlyph\.ZoomOut[\s\S]*WindowsGlyph\.ZoomIn[\s\S]*WindowsGlyph\.FitPage/);
    assert.doesNotMatch(source, /fallback:\s*.*[+−↔]/u);
  }
});

test('classroom controls and lottery block touches with a separate backdrop beneath their interactive content', () => {
  for (const name of ['ClassroomPanel', 'LotteryPanel']) {
    const source = page(name);
    assert.match(source, /Stack\(\{ alignContent: Alignment.Center \}\) \{\s*Row\(\)[^\n]*HitTestMode\.Block\)\s*Column/);
    assert.doesNotMatch(source, /\}\.(?:[^\r\n]*\.)?hitTestBehavior\(HitTestMode\.Block\)/);
  }
});

test('classroom and lottery actions read their changing state when ArkUI updates each button', () => {
  const classroom = page('ClassroomPanel');
  assert.match(classroom, /\.enabled\(available\(\)\)\.focusable\(available\(\)\)/);
  assert.match(classroom, /this\.Key\('', t\('dialogs.common.delete'\), false, \(\) => this\.expression\.length > 0/);
  assert.match(classroom, /this\.Key\('=', '=', true, \(\) => this\.expression\.length > 0/);
  assert.match(classroom, /this\.Key\(t\('board.toolbar.undo'\), t\('board.toolbar.undo'\), false, \(\) => this\.canUndo/);
  const lottery = page('LotteryPanel');
  assert.match(lottery, /Text\(label\(\)\)/);
  assert.match(lottery, /\.accessibilityText\(label\(\)\)\.focusable\(enabled\(\)\)\.enabled\(enabled\(\)\)/);
  assert.match(lottery, /this\.Action\(\(\) => this\.noRepeat \?/);
  assert.match(lottery, /this\.Action\(\(\) => this\.single \?/);
  assert.match(lottery, /this\.onDraw, \(\) => !this\.busy\)/);
});

test('an installed visualizer can open a local image before any camera request', async () => {
  const source = page('LivePaperPreview');
  const code = methods(source, ['aboutToAppear', 'surfaceAttached', 'requestCamera', 'chooseGallery', 'rememberLiveView', 'hasStillChanges']);
  const previewClass = stripTypeScriptTypes(`class Preview { ${code} }`, { mode: 'transform' });
  const options = [];
  const previewBitmap = { size: { width: 40, height: 50 }, bitmap: { async release() {} } };
  const cameraCalls = [];
  const fakePicker = { DocumentViewPicker: class {
    async select(request) { options.push(request); return ['file://photo.png']; }
  } };
  const nativeCodec = { Base64Helper: class { decodeSync(value) { return Buffer.from(value, 'base64'); } } };
  const Preview = new Function('display', 'picker', 'readBoardPhoto', 'openPaperStill', 'util', 'SCAN_EDGE', 't', `return ${previewClass}`)(
    { on() {} }, fakePicker, async () => ({ data: 'AA==' }), async () => previewBitmap, nativeCodec, 1800, key => key);
  const fakePreview = config => Object.assign(new Preview(), {
    visualizerPackage: config, visible: true, inBackground: false, pending: '', picking: false, confirmingBack: false,
    still: null, active: null, ink: [], turns: 0, mirror: false, generation: 0, ready: false,
    surface: { getXComponentSurfaceId: () => 'surface' }, navigation: { bind() {} }, resizeSurface() {},
    start(...args) { cameraCalls.push(args); }, stopCamera() {}, clearStill() { this.still = null; },
    info: { index: 0 }, getUIContext: () => ({ getHostContext() { return {}; } })
  });
  const visualizer = fakePreview({ strokeWidths: [2, 4, 7] });
  visualizer.aboutToAppear();
  visualizer.surfaceAttached();
  assert.equal(visualizer.cameraRequested, false);
  assert.equal(visualizer.opening, false);
  assert.deepEqual(cameraCalls, []);
  await visualizer.chooseGallery(true);
  assert.equal(visualizer.still, previewBitmap);
  assert.equal(visualizer.galleryStill, true);
  assert.equal(visualizer.generation, 1);
  assert.equal(visualizer.cameraRequested, false);
  assert.equal(visualizer.penWidth, 1);
  assert.deepEqual(cameraCalls, []);
  assert.match(options[0].fileSuffixFilters[0], /\.jpg,\.jpeg,\.png/);
  visualizer.still = null;
  visualizer.requestCamera(false);
  assert.deepEqual(cameraCalls, [[0, false]]);

  const scanner = fakePreview(null);
  scanner.aboutToAppear();
  scanner.surfaceAttached();
  assert.equal(scanner.cameraRequested, true);
  assert.deepEqual(cameraCalls, [[0, false], [0]]);
});

test('installed pen colors and widths reach frozen ink in the rotated source coordinates', () => {
  const touchType = { Down: 0, Move: 1, Up: 2, Cancel: 3 };
  const source = page('LivePaperPreview');
  const code = methods(source, ['inkTouch', 'visualizerAllows', 'penColors']);
  const previewClass = stripTypeScriptTypes(`class Preview { ${code} }`, { mode: 'transform' });
  const Preview = new Function('TouchType', 'cameraSourcePoint', 'cameraViewportPoint', `return ${previewClass}`)(
    touchType, cameraSourcePoint, cameraViewportPoint);
  const preview = Object.assign(new Preview(), {
    still: {}, turns: 1, mirror: true, streamFrames: false, active: null, pointer: -1, ink: [], annotating: true,
    pending: '', liveInkCanvas: { width: 200, height: 100 }, inkCanvas: { width: 0, height: 0 },
    stillView: { zoom: 2, x: 0, y: 0 }, color: 1, penWidth: 2,
    visualizerPackage: { controls: { frozen: ['annotate'] }, palette: ['#E5484D', '#27AE60'], strokeWidths: [2, 4, 7] },
    queueActiveInk() {}, cancelInkFrame() {}, redrawActiveInk() {}, updateSharedStill() {}
  });
  const touch = (type, x, y) => ({ type: touchType[type], changedTouches: [{ id: 6, x, y }],
    touches: type === 'Up' ? [] : [{ id: 6, x, y }], stopPropagation() {} });
  preview.inkTouch(touch('Down', 130, 30));
  assert.equal(preview.active.color, '#27AE60');
  assert.equal(preview.active.width, 7 / 200);
  const spot = cameraViewportPoint(preview.stillView, 130 / 200, 30 / 100);
  assert.deepEqual(preview.active.points[0], cameraSourcePoint(spot.x, spot.y, 90, true));
  preview.inkTouch(touch('Up', 175, 40));
  assert.equal(preview.ink.length, 1);
  assert.equal(preview.ink[0].color, '#27AE60');
  assert.equal(preview.ink[0].width, 7 / 200);
});

test('frozen view pans without annotating at zoom and preserves a side dock after a landscape inset', () => {
  const touchType = { Down: 0, Move: 1, Up: 2 };
  const source = page('LivePaperPreview');
  const previewClass = stripTypeScriptTypes(`class Preview { ${methods(source, ['panStill'])} }`, { mode: 'transform' });
  const Preview = new Function('TouchType', 'panCameraViewport', `return ${previewClass}`)(touchType, panCameraViewport);
  const preview = Object.assign(new Preview(), { stillView: { zoom: 2, x: 0, y: 0 }, stillPanPointer: -1,
    stillPanPoint: null, changeStillViewport(view) { this.stillView = view; } });
  const event = (type, x, y) => ({ type: touchType[type], changedTouches: [{ id: 3, x, y }],
    touches: type === 'Up' ? [] : [{ id: 3, x, y }], stopPropagation() {} });
  preview.panStill(event('Down', 10, 5), 100, 100);
  preview.panStill(event('Move', 40, -15), 100, 100);
  assert.deepEqual(preview.stillView, { zoom: 2, x: 0.3, y: -0.2 });
  preview.panStill(event('Up', 100, -100), 100, 100);
  assert.deepEqual(preview.stillView, { zoom: 2, x: 0.5, y: -0.5 });
  assert.equal(preview.stillPanPointer, -1);
  assert.equal(preview.stillPanPoint, null);
  const dock = cameraSideControls(500 - 32, 320);
  assert.ok(dock >= 130);
  assert.ok(500 - 32 - dock - 28 >= 300);
});
