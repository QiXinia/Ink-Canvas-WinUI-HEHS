import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { loadAdapter } from './node/arkts-adapter.mjs';

const catalog = JSON.parse(readFileSync(new URL('./i18n/locales.json', import.meta.url), 'utf8'));
const { currentLanguage, isRightToLeft, languageTags, languageNativeName, setLanguage, t } = await loadAdapter(
  new URL('../harmony/core/src/main/ets/i18n/I18n.ts', import.meta.url), {
    '@kit.LocalizationKit': 'export const i18n = { System: { getSystemLocale: () => "fr-CA" } };'
  });
const read = tag => {
  const locale = catalog.locales.find(item => item.tag === tag);
  assert.ok(locale && !locale.builtIn.harmony);
  return readFileSync(new URL('../language-packs/' + locale.packId + '/strings.json', import.meta.url), 'utf8');
};
const key = 'settings.appearance.language.title';

test('Harmony language picker uses all shipped names, packs and right-to-left flags', () => {
  assert.deepEqual(languageTags(), catalog.locales.map(l => l.tag));
  let loads = 0;
  for (const locale of catalog.locales) {
    assert.ok(locale.platforms.includes('harmony'));
    assert.equal(languageNativeName(locale.tag), locale.nativeName);
    setLanguage(locale.tag, tag => { loads++; return read(tag); });
    assert.equal(currentLanguage(), locale.tag);
    assert.equal(isRightToLeft(), locale.rtl);
    assert.notEqual(t(key), key);
    if (!locale.builtIn.harmony) assert.equal(t(key), JSON.parse(read(locale.tag))[key]);
  }
  assert.equal(loads, catalog.locales.filter(l => !l.builtIn.harmony).length);
});

test('system language resolves before loading, reuses the selected pack and falls back per key', () => {
  let calls = [];
  const loader = tag => { calls.push(tag); return JSON.stringify({ [key]: 'Français' }); };
  setLanguage('en-US', loader);
  const fallback = t('settings.appearance.language.auto');
  setLanguage('auto', loader);
  setLanguage('fr-FR', loader);
  assert.equal(currentLanguage(), 'fr-FR');
  assert.equal(t(key), 'Français');
  assert.equal(t('settings.appearance.language.auto'), fallback);
  setLanguage('zh-HK', loader);
  assert.equal(currentLanguage(), 'zh-Hant-HK');
  assert.deepEqual(calls, ['fr-FR']);
});

test('unavailable or malformed packs fall back to built-in English without retaining old language', () => {
  setLanguage('de-DE', read);
  assert.equal(currentLanguage(), 'de-DE');
  for (const bad of ['{}', 'broken', '[]', 'null', '{"bad":0}', '"string"']) {
    setLanguage('ar', () => bad);
    assert.equal(currentLanguage(), 'en-US');
    assert.equal(isRightToLeft(), false);
  }
  setLanguage('de-DE', () => { throw new Error('missing file'); });
  assert.equal(currentLanguage(), 'en-US');
  let opened = false;
  setLanguage('../fr-FR', () => { opened = true; return '{}'; });
  assert.equal(opened, false);
  assert.equal(currentLanguage(), 'en-US');
});
