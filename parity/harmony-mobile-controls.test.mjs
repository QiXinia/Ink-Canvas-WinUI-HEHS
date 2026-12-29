import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import test from 'node:test';
import { InkTool } from '@inkcanvas/ink';
import { defaultCameraViewport } from '../harmony/entry/src/main/ets/pages/PaperCameraGeometry.ts';

const page = name => readFileSync(new URL(`../harmony/entry/src/main/ets/pages/${name}.ets`, import.meta.url), 'utf8');
const control = name => readFileSync(new URL(`../harmony/controls/src/main/ets/${name}.ets`, import.meta.url), 'utf8');
const methods = (source, names) => names.map(name => {
  const start = source.search(new RegExp(`^  private (async )?${name}\\(`, 'm'));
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
  const code = methods(source, ['changeView', 'resume', 'resumeCamera', 'confirmExit', 'hasStillChanges']);
  const previewClass = stripTypeScriptTypes(`class Preview { ${code} }`, { mode: 'transform' });
  const Preview = new Function('defaultCameraViewport', 't', `return ${previewClass}`)(defaultCameraViewport, key => key);
  let answer;
  const reopen = [];
  const ink = [{}];
  const still = {};
  const preview = Object.assign(new Preview(), { visible: true, inBackground: false, pending: '', visualizerPackage: {},
    active: {}, pointer: 7, stillPinchDistance: 90, still, ink, turns: 1, mirror: true, liveTurns: 1, liveMirror: true,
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

test('both selection outlines stay available on mobile and the quick tray filters the commands actually rendered', () => {
  const paths = control('SelectionRegionIcon');
  assert.match(paths, /C5 18 3 15/);
  assert.match(paths, /L19 4 L19 19 L4 19 Z/);
  for (const host of ['PhoneWorkspace', 'BoardDock', 'TabletWritingBar']) {
    assert.match(control(host), /SelectionRegionIcon\(\{ lasso: this\.lassoSelection/);
  }
  assert.match(control('SelectionModePanel'), /SelectionRegionIcon\(\{ lasso: id === 'lasso'/);
  const phone = control('PhoneWorkspace');
  assert.match(phone, /this\.primary\(\)\.map\(\(item: PhoneTool\): string => item\.id\)/);
  assert.match(phone, /this\.unavailableTools\.includes\('visualizer'\) \?[\s\S]{0,95}new PhoneTool\('paperScan'/);
});
