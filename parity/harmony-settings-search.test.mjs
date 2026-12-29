import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import test from 'node:test';
import { runInNewContext } from 'node:vm';
import { InkBrush } from '@inkcanvas/core';
import {
  SettingsPage, findSettingsItems, mobileSettingsItems, mobileShortcutItems, settingControlId, settingItemId,
  settingsPrerequisite, settingsPrerequisiteKey, settingsResultScope, settingsRevealOffset, settingsWritingBrush
} from '../harmony/controls/src/main/ets/SettingsSearch.ts';

const raw = path => readFileSync(new URL(path, import.meta.url), 'utf8');
const settings = JSON.parse(raw('../parity/i18n/catalog/zh-Hans/settings.json'));
const controls = JSON.parse(raw('../parity/i18n/catalog/zh-Hans/controls.json'));
const translated = key => settings[key] ?? controls[key] ?? key;
const host = raw('../harmony/entry/src/main/ets/pages/Index.ets');
const phone = raw('../harmony/controls/src/main/ets/PhoneWorkspace.ets');
const results = raw('../harmony/controls/src/main/ets/SettingsNavigation.ets');

test('deployed mobile settings search uses stable identities and real control routes', () => {
  const ids = new Set();
  for (const item of mobileSettingsItems) {
    assert.ok(!ids.has(item.id), item.id);
    ids.add(item.id);
    if (item.page !== SettingsPage.Shortcuts) {
      assert.equal(item.id, settingItemId(item.titleKey));
      assert.ok(host.includes(`'${item.titleKey}'`), item.titleKey);
    }
    assert.equal(settingControlId(item.id), `settings-item-${item.id}`);
  }
  assert.deepEqual(findSettingsItems('完全框住', translated, () => true).map(item => item.id), ['canvas.fullRegion']);
  assert.ok(findSettingsItems('压感', translated, () => true).some(item =>
    item.id === 'writing.hardwarePressure' && item.page === SettingsPage.Writing && item.section === 1));
  assert.ok(findSettingsItems('行间距', translated, () => true).some(item => item.id === 'writing.smartScript.lineSpacing'));
  assert.equal(findSettingsItems('无此选项1234', translated, () => true).length, 0);
  assert.equal(findSettingsItems('appearance.toolbar.desktop', translated, () => false).length, 0);
});

test('keyboard chords are discoverable by localized action title or full-width input', () => {
  assert.ok(findSettingsItems('Ｃｔｒｌ＋Ｚ', translated, () => true).some(item =>
    item.id === 'shortcuts.undo' && item.page === SettingsPage.Shortcuts));
  assert.ok(mobileShortcutItems.some(item => item.id === 'shortcuts.nextResult' && item.chord === 'F3'));
  assert.match(host, /if \(this.settingsOpen && ctrl && code === KeyCode.KEYCODE_F\)/);
});

test('Search uses localized setting sections and keeps homonyms distinguishable', () => {
  assert.ok(findSettingsItems('书写 压感', translated, () => true).some(item => item.id === 'writing.hardwarePressure'));
  const selection = findSettingsItems('随写美化 行间距', translated, () => true);
  assert.ok(selection.some(item => item.id === 'writing.smartScript.lineSpacing'));
  const sameTitle = 'example.sameTitle';
  const first = { id: 'writing.example', page: SettingsPage.Writing, titleKey: sameTitle, section: 1 };
  const second = { ...first, id: 'writing.exampleEraser', section: 3 };
  const label = key => key === sameTitle ? '相同标题' : translated(key);
  assert.deepEqual(findSettingsItems('相同标题', label, () => true, [first, second, first]), [first, second]);
  assert.notEqual(settingsResultScope(first, label), settingsResultScope(second, label));
  assert.deepEqual(findSettingsItems('相同标题 ' + translated('settings.writing.section.dynamics'), label, () => true,
    [first, second]), [first]);
  assert.match(results, /accessibilityText\(this.label\(item.titleKey\) \+ '[^']+' \+ this.context\(item\)/);
  assert.match(host, /getFocusController\(\).clearFocus\(\);\s*this.selectSettingsPage\(item.page\)/);
});

test('search exposes real sections and explains settings controlled by another switch', () => {
  const names = [
    ['canvas.fullRegion', 'settings.canvas.section.selection'],
    ['canvas.alignmentAngle', 'settings.canvas.section.autoAlign'],
    ['gesture.twoFingerRotate', 'settings.touch.section.twoFinger'],
    ['advanced.touchMultiplier', 'settings.touch.section.adaptation'],
    ['appearance.glass', 'settings.appearance.section.material'],
    ['presentation.bottomPanel', 'settings.presentation.section.navigation'],
    ['archive.retentionDays', 'settings.archive.section.retention']
  ];
  for (const [id, key] of names) {
    const item = mobileSettingsItems.find(candidate => candidate.id === id);
    assert.equal(item?.sectionKey, key);
    assert.ok(host.includes(`this.SettingSection(t('${key}'))`), key);
    assert.ok(settingsResultScope(item, translated).endsWith(translated(key)));
  }
  assert.deepEqual(settingsPrerequisite('canvas.alignmentAngle', false, false),
    { titleKey: 'settings.canvas.autoAlign.title', enable: true });
  assert.deepEqual(settingsPrerequisite('writing.highlighterWidth', false, true),
    { titleKey: 'settings.writing.highlighterFollow.title', enable: false });
  assert.equal(settingsPrerequisite('canvas.alignmentAngle', false, true), undefined);
  assert.equal(settingsPrerequisite('writing.highlighterWidth', true, false), undefined);
  assert.notEqual(settingsPrerequisiteKey(true), settingsPrerequisiteKey(false));
  assert.match(host, /settingsFocusItem = prerequisite === undefined \? item.id : settingItemId\(prerequisite.titleKey\)/);
  assert.match(results, /Text\(this.requirement\(item\)\)/);
});

test('each independently saved brush color is searchable in its corresponding writing pane', () => {
  for (const [key, brush, section] of [
    ['controls.colorPalette.penColors', InkBrush.Pen, 'settings.writing.section.pen'],
    ['settings.writing.inkWashColor.title', InkBrush.InkWash, 'settings.writing.section.inkWash'],
    ['controls.colorPalette.highlighterColors', InkBrush.Highlighter, 'settings.writing.section.highlighter']
  ]) {
    const title = translated(key);
    const item = findSettingsItems(title, translated, () => true).find(entry => entry.titleKey === key);
    assert.equal(item?.section, 0);
    assert.equal(settingsWritingBrush(item.titleKey), brush);
    assert.ok(settingsResultScope(item, translated).endsWith(translated(section)));
  }
});

test('a settings reveal brings clipped controls fully into view without moving a visible control', () => {
  assert.equal(settingsRevealOffset(0, 238, 55, 272), 226);
  assert.equal(settingsRevealOffset(100, -20, 52, 120), 68);
  assert.equal(settingsRevealOffset(100, -102, 52, 120), 0);
  assert.equal(settingsRevealOffset(0, 105, 52, 135), 93);
  assert.equal(settingsRevealOffset(90, 30, 50, 160), undefined);
  assert.equal(settingsRevealOffset(90, 0, 180, 160), undefined);
  assert.equal(settingsRevealOffset(90, 0, 0, 160), undefined);
  assert.equal(settingsRevealOffset(90, NaN, 52, 160), undefined);
});

test('the actual settings handler waits for layout, reveals the prerequisite and cancels a stale request', () => {
  const source = host.replaceAll('\r', '');
  const handlers = ['focusSetting', 'scrollToSetting', 'recordSettingsViewport', 'recordSettingsRow'].map(name => {
    const start = source.indexOf('  private ' + name + '(');
    return source.slice(start, source.indexOf('\n  }', start) + 4);
  });
  const code = stripTypeScriptTypes('class SearchPage {\n' + handlers.join('\n') + '\n}', { mode: 'transform' });
  const scheduled = [];
  const scrolled = [];
  const toasts = [];
  const page = runInNewContext(code + '\nnew SearchPage()', {
    setTimeout: task => scheduled.push(task), SettingsPage, settingItemId, settingControlId,
    settingsPrerequisiteKey, settingsRevealOffset, settingsWritingBrush,
    promptAction: { showToast: toast => toasts.push(toast.message) },
    t: (key, name) => key + ':' + name
  });
  let offset = 0;
  Object.assign(page, {
    settingsOpen: true,
    settingsRevealRequest: 0,
    settingsRows: new Map(),
    selectSettingsPage(category) { this.settingsPage = category; },
    shortWritingSettings: () => ({ previewWidth: 0 }),
    settingsItemTitle: key => key,
    settingsScroller: {
      currentOffset: () => ({ yOffset: offset }),
      scrollTo({ yOffset }) { offset = yOffset; scrolled.push(yOffset); }
    },
    getUIContext: () => ({ getFocusController: () => ({ clearFocus() {} }) })
  });
  const width = mobileSettingsItems.find(item => item.id === 'writing.highlighterWidth');
  page.focusSetting({ ...width, prerequisite: settingsPrerequisite(width.id, false, true) });
  assert.equal(page.settingsFocusItem, 'writing.highlighterFollow');
  assert.equal(page.settingsPage, SettingsPage.Writing);
  assert.deepEqual(toasts, ['settings.search.prerequisiteDisable:settings.writing.highlighterFollow.title']);
  assert.deepEqual(scrolled, []);
  page.recordSettingsViewport({ globalPosition: { y: '50vp' }, height: '250vp' });
  page.recordSettingsViewport({ globalPosition: {}, height: 200 });
  page.recordSettingsRow('writing.highlighterFollow', { globalPosition: {}, height: 60 });
  assert.equal(page.settingsRows.size, 0);
  page.recordSettingsRow('writing.highlighterFollow', { globalPosition: { y: 274 }, height: 52 });
  while (scheduled.length > 0) scheduled.shift()();
  assert.deepEqual(scrolled, [212]);

  offset = 0;
  page.focusSetting({ ...width, prerequisite: settingsPrerequisite(width.id, false, true) });
  page.settingsRevealRequest++;
  while (scheduled.length > 0) scheduled.shift()();
  assert.deepEqual(scrolled, [212]);
});

test('settings ranking keeps direct matches ahead of category terms and honors mixed context', () => {
  const labels = new Map([
    ['settings.writing.inkStyle.title', 'Ink style'],
    ['settings.writing.hardwarePressure.title', 'Use hardware pressure'],
    ['settings.writing.pressureCurve.title', 'Pressure curve'],
    ['settings.writing.pressureSensitivity.title', 'Pressure sensitivity'],
    ['settings.nav.writing', 'Writing'],
    ['settings.nav.writing.keywords', 'pen pressure stylus'],
    ['settings.writing.section.dynamics', 'Stroke dynamics']
  ]);
  const label = key => labels.get(key) ?? translated(key);
  const ranked = findSettingsItems('pressure', label, () => true).map(item => item.id);
  for (const id of ['writing.hardwarePressure', 'writing.pressureCurve', 'writing.pressureSensitivity']) {
    assert.ok(ranked.includes(id) && ranked.indexOf(id) < ranked.indexOf('writing.inkStyle'));
  }
  assert.ok(ranked.indexOf('writing.pressureCurve') < ranked.indexOf('writing.hardwarePressure'));
  assert.equal(findSettingsItems('stroke dynamics hardware pressure', label, () => true)[0]?.id, 'writing.hardwarePressure');
  assert.equal(findSettingsItems('ctrl+z', label, () => true)[0]?.id, 'shortcuts.undo');
});

test('the same setting is applied by the selection popover and the Canvas category', () => {
  assert.match(host, /SettingToggle\('settings\.canvas\.fullRegion\.title'[\s\S]*?canvas\.requireFullRegionSelection = value/);
  assert.match(host, /onFull: \(full: boolean\)[\s\S]*?canvas\.requireFullRegionSelection = full/);
  assert.match(host, /if \(item\.page === SettingsPage\.Writing\) \{\s*this.writingSection = item\.section;\s*this.settingsBrush = settingsWritingBrush\(item\.titleKey\)/);
  assert.match(host, /this.settingsRows.get\(this.settingsFocusItem\)/);
});

test('More keeps advanced tools in one drawer and keeps settings accessible in the header', () => {
  assert.doesNotMatch(phone, /new PhoneTool\('tools'|this.ButtonItem\('tools'/);
  assert.match(phone, /settingsInMenuHeader\(\)[\s\S]*?this.ButtonItem\('settings'/);
  for (const command of ['toolPresets', 'replay', 'scoreboard', 'boardCloud', 'saveUink', 'aiCaptureFormula',
    'screenshot', 'desktopScreenCapture', 'renderHud']) {
    assert.ok(phone.includes(`new PhoneTool('${command}'`), command);
  }
  assert.match(phone, /activeTab\(\) === 'view' && this.allowInkCommands/);
  assert.match(phone, /Scroll\(this.menuScroller\)[\s\S]*?activeTab\(\) === 'quick' && this.priorityTools\(\)/);
  assert.match(phone, /if \(this.inlineMoreTabs\(\)\) \{\s*this.MoreTabs\(\)/);
  assert.doesNotMatch(phone, /this.MoreFooter\(/);
  const boardCommands = phone.slice(phone.indexOf("if (this.physicsLabAvailable && this.mode !== 'board')"),
    phone.indexOf("tools.push(new PhoneTool('shareCanvas'"));
  assert.equal((boardCommands.match(/new PhoneTool\('files'/g) ?? []).length, 1);
  assert.doesNotMatch(boardCommands, /new PhoneTool\('(courseware|saveBoard|saveEnb|boardLibrary)'/);
});

test('Visualizer leaves its parent open until successful insertion and its modal blocks underlying taps', () => {
  const mobile = host.slice(host.indexOf('private handleMobileCommand('), host.indexOf('private handleBoardCommand('));
  assert.match(mobile, /if \(id === 'visualizer'\) \{\s*this.handleAction\(id\);\s*return;\s*\}\s*const previous = this.mobileSheet/);
  const back = host.slice(host.indexOf('onBackPress(): boolean'), host.indexOf('private toolOptions('));
  assert.ok(back.indexOf('if (this.visualizerInstallerOpen)') < back.indexOf('if (this.mobileSheet)'));
  assert.ok(back.indexOf('if (this.scanOpen)') < back.indexOf('if (this.mobileSheet)'));
  assert.match(host, /closeVisualizerParentAfterInsert\(\)[\s\S]*?if \(!this.scanOpen \|\| !this.scanCameraFirst\) return/);
  assert.match(raw('../harmony/entry/src/main/ets/pages/VisualizerInstallPanel.ets'), /\.hitTestBehavior\(HitTestMode.BLOCK_HIERARCHY\)/);
  assert.match(raw('../harmony/entry/src/main/ets/pages/PaperScanPanel.ets'), /\.hitTestBehavior\(HitTestMode.BLOCK_HIERARCHY\)/);
});
