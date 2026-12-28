import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import test from 'node:test';
import { PluginCatalog } from '../harmony/features/src/main/ets/plugins/PluginCatalog.ts';
import { MobilePlugins } from '../harmony/features/src/main/ets/plugins/GeneratedPluginCatalog.ts';

const cloud = 'inkcanvas.cloud-sync';
const lab = 'inkcanvas.physics-lab';
const inkcast = 'inkcanvas.inkcast';
const transport = 'inkcast.transport.v1';
const presentation = 'presentation.cloud.v1';

function rule(id, capability, optional = true) {
  return { id, capability, minimumVersion: '1.0', maximumVersionExclusive: '2.0', optional };
}

function plugin(id, provides, requirements = [], version = '1.1.0') {
  return { id, provides, requirements, version, nameKey: id, defaultEnabled: true };
}

test('Harmony grants an optional capability only along a ready, exact, direct dependency rule', () => {
  const local = plugin(inkcast, [transport], [rule(cloud, presentation)]);
  const experiments = plugin(lab, ['physics.chart.v1'], [rule(inkcast, transport), rule(cloud, presentation)]);
  const provider = plugin(cloud, [presentation, 'internal.unrelated']);
  const catalog = new PluginCatalog([local, experiments, provider]);
  for (const pair of [[lab, inkcast, transport], [lab, cloud, presentation], [inkcast, cloud, presentation]]) {
    const [consumer, upstream, feature] = pair;
    assert.equal(catalog.canUse(consumer, upstream, feature, [], []), true);
    assert.equal(catalog.canUse(consumer, upstream, feature, [consumer], []), false);
    assert.equal(catalog.canUse(consumer, upstream, feature, [upstream], []), false);
    assert.equal(catalog.canUse(consumer, upstream, feature, [], [upstream]), false);
  }
  assert.equal(catalog.canUse(lab, cloud, 'internal.unrelated', [], []), false);
  assert.equal(catalog.canUse(lab, cloud, presentation + ' ', [], []), false);
  assert.equal(catalog.canUse(lab, cloud, '', [], []), false);
  assert.equal(catalog.ready(lab, [inkcast, cloud], []), true);
  assert.equal(catalog.ready(inkcast, [cloud], []), true);

  const legacy = new PluginCatalog([plugin(lab, [], [rule(cloud, '')]), provider]);
  assert.equal(legacy.canUse(lab, cloud, presentation, [], []), false);
  const tooNew = new PluginCatalog([experiments, plugin(cloud, [presentation], [], '2.0')]);
  assert.equal(tooNew.ready(lab, [], []), true);
  assert.equal(tooNew.canUse(lab, cloud, presentation, [], []), false);
  const blockedConsumer = new PluginCatalog([plugin(lab, [], [rule(cloud, presentation), rule('required', 'missing', false)]), provider]);
  assert.equal(blockedConsumer.canUse(lab, cloud, presentation, [], []), false);
});

test('changing a lab dependency updates browser capabilities and stops only an affected publication', () => {
  const page = readFileSync(new URL('../harmony/entry/src/main/ets/pages/PhysicsLabPanel.ets', import.meta.url), 'utf8');
  const method = page.match(/^  private sharingAvailabilityChanged\([^]*?^  }/m)?.[0];
  assert.ok(method);
  const Panel = new Function(`return ${stripTypeScriptTypes(`class Panel { ${method} }`)}`)();
  const reports = [];
  const physics = Object.assign(new Panel(), { ready: true, shareGrant: { target: 'lab' }, lanShare: true, cloudShare: false,
    stopSharing(notify) { reports.push(['stop', this.shareGrant.target, notify]); this.shareGrant = null; },
    configure(restore) { reports.push(['configure', restore, this.lanShare, this.cloudShare]); } });
  physics.sharingAvailabilityChanged();
  assert.deepEqual(reports, [['configure', false, true, false]]);
  physics.lanShare = false;
  physics.sharingAvailabilityChanged();
  assert.deepEqual(reports, [['configure', false, true, false], ['stop', 'lab', true], ['configure', false, false, false]]);
});

test('revoking an optional provider refreshes presentation tools and closes only the bound mobile sessions', () => {
  const source = readFileSync(new URL('../harmony/entry/src/main/ets/pages/Index.ets', import.meta.url), 'utf8');
  const methods = ['refreshMobilePluginTools', 'labShareAvailable', 'cloudWatchAvailable', 'cloudScreenAvailable'].map(name => {
    const method = source.match(new RegExp(`^  private ${name}\\([^]*?^  }`, 'm'))?.[0];
    assert.ok(method, `Missing native gate ${name}`);
    return method;
  }).join('\n');
  const Shell = new Function('MobilePlugins', 'PLUGIN_PHYSICS', 'PLUGIN_INKCAST', 'PLUGIN_CLOUD', 'mobilePluginForCommand', 'canIUse',
    `return ${stripTypeScriptTypes(`class Shell { ${methods} }`)}`)(MobilePlugins, lab, inkcast, cloud,
    id => id === 'physicsLab' ? lab : id === 'inkCast' ? inkcast : cloud, () => true);
  const stops = [];
  const shell = Object.assign(new Shell(), {
    disabledMobilePlugins: [], unavailableMobilePlugins: () => [],
    mobilePluginReady(id) { return MobilePlugins.ready(id, this.disabledMobilePlugins, []); },
    cloudWatchOpen: true, cloudScreenOpen: true, physicsPairing: true, physicsCloudOpen: false, physicsCloud: null,
    cloudViewerNavigation: { suspend() { stops.push('viewer'); } },
    stopCloudScreen() { stops.push('screen'); this.cloudScreenOpen = false; },
    stopLabPairing() { stops.push(this.physicsPairing ? 'lan' : 'lab-cloud'); this.physicsPairing = false; this.physicsCloudOpen = false; }
  });
  assert.equal(shell.cloudWatchAvailable(), true);
  assert.equal(shell.labShareAvailable('lab'), true);
  assert.equal(shell.labShareAvailable('cloud'), true);
  assert.equal(shell.labShareAvailable('unrecognized'), false);
  shell.disabledMobilePlugins = [cloud];
  shell.refreshMobilePluginTools();
  assert.deepEqual(stops, ['viewer', 'screen']);
  assert.equal(shell.physicsPairing, true);
  assert.equal(shell.physicsLabAvailable, true);

  shell.disabledMobilePlugins = [inkcast];
  shell.refreshMobilePluginTools();
  assert.deepEqual(stops, ['viewer', 'screen', 'lan']);
  assert.equal(shell.labShareAvailable('cloud'), true);
  assert.equal(shell.physicsLabAvailable, true);
  shell.physicsCloudOpen = true;
  shell.unavailableMobilePlugins = () => [cloud];
  shell.refreshMobilePluginTools();
  assert.deepEqual(stops, ['viewer', 'screen', 'lan', 'lab-cloud']);
  assert.equal(shell.physicsLabAvailable, true);
});
