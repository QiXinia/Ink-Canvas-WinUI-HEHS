import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';

test('Harmony camera and spectroscopy consent exposes distinct actions in limited-height layouts', () => {
  const source = readFileSync(new URL('../harmony/entry/src/main/ets/pages/LabCameraPreview.ets', import.meta.url), 'utf8');
  const consent = source.split('if (!this.authorized) {').at(-1).split('XComponent')[0];
  const cancel = consent.slice(consent.indexOf("Text(t('dialogs.common.cancel'))"),
    consent.indexOf("Text(t('app.presentation.labCameraStart'))"));
  const start = consent.slice(consent.indexOf("Text(t('app.presentation.labCameraStart'))"));
  assert.match(cancel, /textPrimary[\s\S]*minHeight: 44[\s\S]*surfaceAlt[\s\S]*accessibilityText\(t\('dialogs.common.cancel'\)\)[\s\S]*finish\(''\)/);
  assert.match(start, /Color.Black : Color.White[\s\S]*minHeight: 44[\s\S]*\.accent[\s\S]*accessibilityText\(t\('app.presentation.labCameraStart'\)\)[\s\S]*enabled\(!this.requesting\)[\s\S]*requestPermission\(\)/);
  assert.match(consent, /Scroll\(\)[\s\S]*labSpectrumHint[\s\S]*maxHeight: Math.max\(64, this.viewHeight - 16\)[\s\S]*BarState.Auto/);
  assert.doesNotMatch(consent, /\.height\(44\)|\.maxLines\(/);
});
