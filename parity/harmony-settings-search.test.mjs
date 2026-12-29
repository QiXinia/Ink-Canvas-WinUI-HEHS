import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import {
  SettingsPage, findSettingsItems, mobileSettingsItems, mobileShortcutItems, settingControlId, settingItemId
} from '../harmony/controls/src/main/ets/SettingsSearch.ts';

const raw = path => readFileSync(new URL(path, import.meta.url), 'utf8');
const settings = JSON.parse(raw('../parity/i18n/catalog/zh-Hans/settings.json'));
const controls = JSON.parse(raw('../parity/i18n/catalog/zh-Hans/controls.json'));
const translated = key => settings[key] ?? controls[key] ?? key;
const host = raw('../harmony/entry/src/main/ets/pages/Index.ets');
const phone = raw('../harmony/controls/src/main/ets/PhoneWorkspace.ets');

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

test('the same setting is applied by the selection popover and the Canvas category', () => {
  assert.match(host, /SettingToggle\('settings\.canvas\.fullRegion\.title'[\s\S]*?canvas\.requireFullRegionSelection = value/);
  assert.match(host, /onFull: \(full: boolean\)[\s\S]*?canvas\.requireFullRegionSelection = full/);
  assert.match(host, /if \(item\.page === SettingsPage\.Writing\) this\.writingSection = item\.section/);
  assert.match(host, /getRectangleById\(settingControlId\(this\.settingsFocusItem\)\)/);
});

test('More keeps the original advanced tools in one drawer and retains a short-window settings button', () => {
  assert.doesNotMatch(phone, /new PhoneTool\('tools'|this.ButtonItem\('tools'/);
  assert.match(phone, /settingsInMenuHeader\(\)[\s\S]*?this.ButtonItem\('settings'/);
  for (const command of ['toolPresets', 'replay', 'scoreboard', 'boardCloud', 'saveUink', 'aiCaptureFormula',
    'screenshot', 'desktopScreenCapture', 'renderHud']) {
    assert.ok(phone.includes(`new PhoneTool('${command}'`), command);
  }
});
