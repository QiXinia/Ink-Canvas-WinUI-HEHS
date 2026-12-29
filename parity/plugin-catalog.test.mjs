import assert from 'node:assert/strict';
import test from 'node:test';
import { readFileSync } from 'node:fs';
import { compare, outputs, validateCatalog, validateVisualizer } from '../tools/gen-plugin-catalog.mjs';
import { MobilePlugins } from '../harmony/features/src/main/ets/plugins/GeneratedPluginCatalog.ts';
import { PluginCatalog } from '../harmony/features/src/main/ets/plugins/PluginCatalog.ts';

const load = p => JSON.parse(readFileSync(new URL('../shared/plugins/' + p, import.meta.url), 'utf8'));
const providerId = 'inkcanvas.inkcast';
const consumerId = 'inkcanvas.easytier';
const labId = 'inkcanvas.physics-lab';

const rule = id => ({ id, minimumVersion: '', maximumVersionExclusive: '', capability: '', optional: false });
const plugin = (id, requirements = []) => ({ id, nameKey: 'app.test', version: '1.0.0', defaultEnabled: true,
  provides: [], requirements });

test('Advanced selection is a local capability that can be disabled independently', () => {
  const expansion = 'inkcanvas.shape-expansion';
  const ability = 'selection.transforms.v1';
  assert.equal(MobilePlugins.get(expansion).defaultEnabled, true);
  assert.equal(MobilePlugins.available(expansion, ability, [], []), true);
  assert.equal(MobilePlugins.available(expansion, ability, [expansion], []), false);
  assert.equal(MobilePlugins.available(expansion, ability, [], [expansion]), false);
  assert.equal(MobilePlugins.available(expansion, ability, [providerId, consumerId], ['inkcanvas.cloud-sync']), true);
  assert.equal(MobilePlugins.available('inkcanvas.analytic-geometry', ability, [], []), false);
  assert.equal(MobilePlugins.available('inkcanvas.analytic-geometry', 'geometry.construction.v1', [expansion], []), true);
});

test('The Windows manifests match the canonical catalog and both mobile builds', () => {
  for (const [file, content] of outputs())
    assert.equal(readFileSync(new URL('../' + file, import.meta.url), 'utf8').replaceAll('\r\n', '\n'), content);
  assert.equal(compare('2.0', '2.0.0.0'), 0);
  assert.ok(compare('1.10', '1.9') > 0);
});

test('The camera plugin contains only native actions and matches both pinned mobile releases', () => {
  const plugin = load('catalog.json').Plugins.find(p => p.Id === 'inkcanvas.visualizer');
  const path = 'plugins/visualizer-' + plugin.Version + '.icplugin';
  const bytes = readFileSync(new URL('../harmony/entry/src/main/resources/rawfile/' + path, import.meta.url));
  const digest = validateVisualizer(bytes, plugin);
  const files = [...outputs()].filter(([file]) => file.includes('GeneratedVisualizerRelease.'));
  assert.equal(files.length, 2);
  for (const [, source] of files) {
    assert.ok(source.includes(digest));
    assert.ok(source.includes('https://inkcanvas.chemwiki.xyz/' + path));
    assert.ok(source.includes('https://qixinia.github.io/Ink-Canvas-WinUI-HEHS/site/' + path));
    assert.ok(source.includes('= ' + bytes.length));
  }
  for (const edit of [
    p => { p.url = 'https://example.invalid/'; },
    p => { p.controls.live.push('eval'); },
    p => { p.controls.live[3] = p.controls.live[0]; },
    p => { p.controls.frozen = ['insert']; },
    p => { p.controls.script = ''; },
    p => { p.id = 'inkcanvas.inkcast'; },
    p => { p.apiVersion++; },
    p => { p.version = '4.1.0'; },
    p => { p.capability = 'unknown'; },
    p => { p.palette[0] = '#f00'; },
    p => { p.strokeWidths[0] = -1; },
    p => { p.strokeWidths.reverse(); }
  ]) {
    const modified = JSON.parse(bytes);
    edit(modified);
    assert.throws(() => validateVisualizer(Buffer.from(JSON.stringify(modified, null, 2) + '\n'), plugin));
  }
  assert.throws(() => validateVisualizer(Buffer.concat([bytes, bytes]), plugin));
  assert.throws(() => validateVisualizer(Buffer.alloc(32769), plugin));
});

test('Reject invalid or ambiguous cross-platform declarations before code generation', () => {
  for (const v of ['1', '1.0.0.0.0', '0.01', '1.-1', '1.0-beta', '2147483648.1', '1.1\n', '1.000', '1.0 '])
    assert.throws(() => compare(v, '1.0'), /version/i);
  const actions = [
    (provider, p) => p.Dependencies.push(provider.Id),
    (provider, p) => p.Requirements[0].Optional = true,
    (provider, p) => p.Requirements[0].MaximumVersionExclusive = '1.1',
    (provider, p) => p.Requirements[0].Capability = 'inkcast.transport.v2',
    (provider, p) => p.Requirements[0].MinimumVersion = '1.2',
    (provider, p) => provider.Dependencies.push(p.Id),
    (provider, p) => p.Requirements.push(p.Requirements[0]),
    (provider, p) => p.Id = provider.Id,
    provider => provider.Platforms.pop(),
    provider => provider.EntryAssembly = 'untrusted.dll',
    provider => provider.ApiVersion = 2,
    provider => provider.Provides = Array.from({ length: 33 }, (_, i) => 'test.' + i),
    provider => provider.Provides = ['presentation.viewer.v1', 'presentation.viewer.v1'],
    provider => provider.Provides = ['bad\nname'],
    provider => provider.NameKey = 'app.$malformed',
    provider => provider.Version = '01.2',
    provider => provider.id = 'test.other'
  ];
  for (const mutate of actions) {
    const data = load('catalog.json');
    mutate(...data.Plugins);
    assert.throws(() => validateCatalog(data), undefined, String(mutate));
  }
});

test('Bundled features stay local, EasyTier is opt-in and offline physics is independent', () => {
  const disabled = MobilePlugins.all().filter(p => !p.defaultEnabled).map(p => p.id);
  assert.deepEqual(disabled, [consumerId]);
  assert.equal(MobilePlugins.ready(consumerId, disabled, []), false);
  assert.equal(MobilePlugins.ready(consumerId, [], []), true);
  assert.equal(MobilePlugins.ready(consumerId, [providerId], []), false);
  assert.equal(MobilePlugins.available(consumerId, 'inkcast.easytier.v1', [], [providerId]), false);
  assert.equal(MobilePlugins.available(consumerId, 'inkcast.easytier.v1', [], []), true);
  assert.equal(MobilePlugins.available(consumerId, 'inkcast.pairing.v2', [], []), false);
  assert.equal(MobilePlugins.ready('untrusted.unknown', [], []), false);
  assert.equal(MobilePlugins.ready(labId, [providerId], ['inkcanvas.cloud-sync']), true);
  assert.deepEqual(MobilePlugins.inspect(labId, [providerId], ['inkcanvas.cloud-sync']).map(r => r.state),
    ['Disabled', 'Unavailable']);
  const exposed = MobilePlugins.get(consumerId);
  exposed.requirements[0].optional = true;
  exposed.provides.length = 0;
  assert.equal(MobilePlugins.ready(consumerId, [providerId], []), false);
  assert.equal(MobilePlugins.available(consumerId, 'inkcast.easytier.v1', [], []), true);
});

test('Named operations are scoped to the calling plugin and its direct compatible requirement', () => {
  const cloudId='inkcanvas.cloud-sync', cloud='presentation.cloud.v1', transport='inkcast.transport.v1';
  const use=(from,to,name,disabled=[],unavailable=[])=>MobilePlugins.canUse(from,to,name,disabled,unavailable);
  assert.equal(use(providerId,cloudId,cloud),true);
  assert.equal(use(labId,cloudId,cloud),true);
  assert.equal(use(labId,providerId,transport),true);
  assert.equal(use(consumerId,providerId,transport),true);
  assert.equal(use(consumerId,cloudId,cloud),false,'No access through a transitive dependency');
  assert.equal(use(labId,providerId,'inkcast.pairing.v2'),false,'An unrelated capability is not granted');
  assert.equal(use(labId,providerId,''),false);
  assert.equal(use(labId,providerId,transport,[labId]),false);
  assert.equal(use(labId,providerId,transport,[],[labId]),false);
  assert.equal(use(labId,providerId,transport,[providerId]),false);
  assert.equal(use(labId,cloudId,cloud,[providerId]),true);
  assert.equal(use(providerId,cloudId,cloud,[cloudId]),false);
  assert.equal(use(labId,cloudId,cloud,[],[cloudId]),false);
  assert.equal(use(labId,providerId,transport,[cloudId]),true);
  assert.equal(MobilePlugins.ready(labId,[providerId,cloudId],[]),true);
  assert.equal(MobilePlugins.ready(providerId,[cloudId],[]),true);
  assert.equal(MobilePlugins.ready(consumerId,[cloudId],[]),true);
  assert.equal(use(providerId,cloudId,cloud),true);
});

test('A provider version change suspends only the incompatible route', () => {
  const all=MobilePlugins.all(), cloudId='inkcanvas.cloud-sync', service='presentation.cloud.v1';
  const cloud=all.find(p=>p.id===cloudId);
  for(const [version,ok] of [['1.0.0.9',false],['1.0.1',true],['1.10.0',true],['2.0',false]]) {
    cloud.version=version;
    const routes=new PluginCatalog(all);
    assert.equal(routes.available(cloudId,service,[],[]),true);
    for(const consumer of [labId,providerId]){
      assert.equal(routes.ready(consumer,[],[]),true);
      assert.equal(routes.canUse(consumer,cloudId,service,[],[]),ok);
      assert.equal(routes.inspect(consumer,[],[]).find(d=>d.id===cloudId).state,ok?'Ready':'IncompatibleVersion');
    }
    assert.equal(routes.canUse(labId,providerId,'inkcast.transport.v1',[],[]),true);
  }
  const hosted={...plugin('test.service'),provides:['test.api']};
  const optional={...rule(hosted.id),capability:'test.api',optional:true};
  const local=plugin('test.local',[optional,rule('test.missing')]);
  const legacy=plugin('test.legacy',[rule(hosted.id)]);
  const catalog=new PluginCatalog([hosted,local,legacy]);
  assert.equal(catalog.canUse(local.id,hosted.id,'test.api',[],[]),false,'Consumer lacks another required plugin');
  assert.equal(catalog.ready(legacy.id,[],[]),true);
  assert.equal(catalog.canUse(legacy.id,hosted.id,'test.api',[],[]),false,'ID-only dependencies do not grant named requests');
});

test('ArkTS rejects hard cycles and revokes transitive dependants without following optional edges', () => {
  const a = plugin('test.a', [rule('test.b')]);
  const b = plugin('test.b', [rule('test.c')]);
  const c = plugin('test.c', [rule('test.a')]);
  const cyclic = new PluginCatalog([a, b, c]);
  c.requirements[0].optional = true;
  assert.equal(cyclic.inspect('test.a', [], [])[0].state, 'Cycle');
  assert.equal(cyclic.ready('test.b', [], []), false);
  const network = new PluginCatalog([a, b, c]);
  assert.equal(network.ready('test.a', [], []), true);
  assert.equal(network.ready('test.a', [], ['test.c']), false);
  assert.equal(network.ready('test.a', ['test.c'], []), false);
  assert.equal(network.inspect('test.c', [], [])[0].state, 'Ready');
  assert.equal(network.ready('test.c', ['test.a'], []), true);
  assert.throws(() => new PluginCatalog([a, a]));
});

for (const v of load('dependency-cases.json')) {
  test('Portable dependency case · ' + v.name, () => {
    const provider = { ...plugin(providerId), version: v.version, provides: v.provided ? [v.provided] : [] };
    const consumer = plugin(consumerId, [{ id: providerId, minimumVersion: v.minimum, maximumVersionExclusive: v.maximum,
      capability: v.capability, optional: v.optional }]);
    const runtime = new PluginCatalog(v.providerState === 'NotInstalled' ? [consumer] : [provider, consumer]);
    const disabled = v.providerState === 'Disabled' ? [providerId] : [];
    const unavailable = v.providerState === 'Running' ? [] : [providerId];
    assert.equal(runtime.inspect(consumerId, disabled, unavailable)[0].state, v.expected);
    assert.equal(runtime.ready(consumerId, disabled, unavailable), v.optional || v.expected === 'Ready');
    assert.equal(runtime.canUse(consumerId, providerId, v.capability, disabled, unavailable),
      v.capability !== '' && v.expected === 'Ready');
    assert.equal(runtime.canUse(consumerId, providerId, 'presentation.viewer.v1', disabled, unavailable), false);
  });
}
