import assert from 'node:assert/strict';
import test from 'node:test';
import { MobilePlugins } from '../harmony/features/src/main/ets/plugins/GeneratedPluginCatalog.ts';
import { mobilePluginForCommand, readDisabledMobilePlugins, revokedMobilePlugins, writeDisabledMobilePlugins, PLUGIN_EASYTIER, PLUGIN_CLOUD,
  PLUGIN_INKCAST, PLUGIN_PHYSICS, PLUGIN_VISUALIZER } from '../harmony/entry/src/main/ets/pages/MobilePluginPreferences.ts';

const catalog = MobilePlugins.all();
const known = catalog.map(plugin => plugin.id);
const defaults = catalog.filter(plugin => !plugin.defaultEnabled).map(plugin => plugin.id);

test('Harmony bundled plugins keep first-launch defaults and distinguish an explicit opt-in', () => {
  assert.deepEqual(readDisabledMobilePlugins(null, known, defaults), [PLUGIN_EASYTIER]);
  const saved = writeDisabledMobilePlugins([PLUGIN_CLOUD, 'uninstalled.addon'], known);
  assert.deepEqual(readDisabledMobilePlugins(saved, known, defaults), [PLUGIN_CLOUD]);
  assert.deepEqual(readDisabledMobilePlugins(saved, [...known, 'inkcanvas.future'], [...defaults, 'inkcanvas.future']),
    [PLUGIN_CLOUD, 'inkcanvas.future']);
  assert.deepEqual(readDisabledMobilePlugins('{invalid json', known, defaults), [PLUGIN_EASYTIER]);
  assert.deepEqual(readDisabledMobilePlugins(JSON.stringify({ version: 1, known: [], disabled: [PLUGIN_CLOUD] }), known, defaults),
    [PLUGIN_EASYTIER]);
});

test('Harmony optional physics transports are gated without disabling local experiments', () => {
  const disabled = [PLUGIN_INKCAST, PLUGIN_CLOUD];
  assert.equal(MobilePlugins.ready(PLUGIN_PHYSICS, disabled, []), true);
  assert.equal(MobilePlugins.available(PLUGIN_INKCAST, 'inkcast.transport.v1', disabled, []), false);
  assert.equal(MobilePlugins.available(PLUGIN_CLOUD, 'presentation.cloud.v1', disabled, []), false);
  assert.equal(MobilePlugins.ready(PLUGIN_EASYTIER, disabled, []), false);
  assert.equal(MobilePlugins.ready(PLUGIN_EASYTIER, [], [PLUGIN_EASYTIER]), false);
  assert.equal(MobilePlugins.ready(PLUGIN_PHYSICS, [], [PLUGIN_PHYSICS]), false);
  assert.equal(mobilePluginForCommand('visualizer'), PLUGIN_VISUALIZER);
  assert.equal(mobilePluginForCommand('paperScan'), '');
  assert.equal(mobilePluginForCommand('openBoard'), '');
});

test('Harmony runtime revokes hard dependants, keeps optional consumers and persists the stop', () => {
  const ready = (id, disabled, missing) => MobilePlugins.ready(id, disabled, missing);
  const running = new Set([PLUGIN_PHYSICS, PLUGIN_INKCAST, PLUGIN_EASYTIER, PLUGIN_CLOUD]);
  const disabled = [PLUGIN_INKCAST];
  for (const id of revokedMobilePlugins(known, [], disabled, [], ready)) running.delete(id);
  assert.deepEqual([...running], [PLUGIN_PHYSICS, PLUGIN_CLOUD]);
  assert.equal(MobilePlugins.ready(PLUGIN_EASYTIER, disabled, []), false);
  assert.deepEqual(readDisabledMobilePlugins(writeDisabledMobilePlugins(disabled, known), known, defaults), disabled);
  assert.deepEqual(revokedMobilePlugins(known, disabled, disabled, [], ready), []);
});
