import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import {
  SettingsPage, findSettingsItems, mobileSettingsItems, mobileShortcutItems, settingControlId, settingItemId, settingsResultScope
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
  assert.match(results, /accessibilityText\(this.label\(item.titleKey\) \+ '[^']+' \+ this.context\(item\)\)/);
  assert.match(host, /getFocusController\(\).clearFocus\(\);\s*this.selectSettingsPage\(item.page\)/);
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
  assert.match(host, /if \(item\.page === SettingsPage\.Writing\) this\.writingSection = item\.section/);
  assert.match(host, /getRectangleById\(settingControlId\(this\.settingsFocusItem\)\)/);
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
