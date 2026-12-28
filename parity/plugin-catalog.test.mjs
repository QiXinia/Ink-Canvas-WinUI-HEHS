import assert from 'node:assert/strict';
import test from 'node:test';
import { readFileSync } from 'node:fs';
import { compare, outputs, validateCatalog } from '../tools/gen-plugin-catalog.mjs';
import { MobilePlugins } from '../harmony/features/src/main/ets/plugins/GeneratedPluginCatalog.ts';
import { PluginCatalog } from '../harmony/features/src/main/ets/plugins/PluginCatalog.ts';

const load = p => JSON.parse(readFileSync(new URL('../shared/plugins/' + p, import.meta.url), 'utf8'));
const providerId = 'inkcanvas.inkcast';
const consumerId = 'inkcanvas.easytier';
const labId = 'inkcanvas.physics-lab';
const rule = id => ({ id, minimumVersion: '', maximumVersionExclusive: '', capability: '', optional: false });
const plugin = (id, requirements = []) => ({ id, nameKey: 'app.test', version: '1.0.0', defaultEnabled: true,
  provides: [], requirements });

test('The Windows manifests match the canonical catalog and both mobile builds', () => {
  for (const [file, content] of outputs())
    assert.equal(readFileSync(new URL('../' + file, import.meta.url), 'utf8').replaceAll('\r\n', '\n'), content);
  assert.equal(compare('2.0', '2.0.0.0'), 0);
  assert.ok(compare('1.10', '1.9') > 0);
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
  });
}
