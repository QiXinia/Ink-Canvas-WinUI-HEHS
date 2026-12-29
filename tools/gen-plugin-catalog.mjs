// One declarative manifest for native plugin identities. No runtime code loading.
import { readFileSync, writeFileSync, mkdirSync, readdirSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';

const root = fileURLToPath(new URL('../', import.meta.url));
const loc = p => resolve(root, p);
const read = p => readFileSync(loc(p), 'utf8').replaceAll('\r\n', '\n');
const schema = JSON.parse(read('shared/plugins/catalog.schema.json'));
const id = new RegExp(schema.$defs.id.pattern);
const version = new RegExp(schema.$defs.version.pattern);
const key = new RegExp(schema.$defs.plugin.properties.NameKey.pattern);

function checkObject(item, def) {
  assert.ok(item && typeof item === 'object' && !Array.isArray(item), 'Expected an object');
  for (const prop of def.required) assert.ok(Object.hasOwn(item, prop), 'Missing ' + prop);
  for (const prop of Object.keys(item)) assert.ok(Object.hasOwn(def.properties, prop), 'Unknown field ' + prop);
}
function bounded(values, max, valid) {
  assert.ok(Array.isArray(values) && values.length <= max && new Set(values).size === values.length &&
    values.every(valid), 'Invalid, excessive or duplicate entries');
}
function identifier(s) { return typeof s === 'string' && id.test(s); }
function parts(v) {
  assert.ok(typeof v === 'string' && v.length <= 43 && version.test(v), 'Invalid plugin version');
  const a = v.split('.').map(Number);
  assert.ok(a.every(n => n <= 2147483647), 'Version component too large');
  return a.concat([0, 0]).slice(0, 4);
}
export function compare(a, b) {
  const x = parts(a), y = parts(b);
  for (let i = 0; i < 4; i++) if (x[i] !== y[i]) return x[i] - y[i];
  return 0;
}
function rules(p) {
  return p.Dependencies.map(k => p.Requirements.find(r => r.Id === k) ?? { Id: k })
    .concat(p.Requirements.filter(r => r.Optional));
}

export function validateCatalog(data) {
  checkObject(data, schema);
  assert.equal(data.SchemaVersion, 1);
  if (data.$schema !== undefined) assert.equal(data.$schema, './catalog.schema.json');
  const plugins = data.Plugins;
  assert.ok(Array.isArray(plugins) && plugins.length >= 1 && plugins.length <= 256);
  const map = new Map();
  for (const p of plugins) {
    checkObject(p, schema.$defs.plugin);
    assert.ok(identifier(p.Id) && !map.has(p.Id), 'Invalid or repeated plugin ID');
    map.set(p.Id, p);
    assert.equal(p.ApiVersion, 1);
    assert.ok(typeof p.NameKey === 'string' && p.NameKey.length <= 128 && key.test(p.NameKey));
    assert.equal(typeof p.DefaultEnabled, 'boolean');
    parts(p.Version);
    bounded(p.Platforms, 3, platform => ['android', 'harmony', 'windows'].includes(platform));
    assert.ok(p.Platforms.length > 0);
    bounded(p.Provides, 32, identifier);
    bounded(p.Dependencies, 32, v => identifier(v) && p.Id !== v);
    assert.ok(Array.isArray(p.Requirements) && p.Requirements.length <= 32);
    for (const r of p.Requirements) {
      checkObject(r, schema.$defs.requirement);
      assert.ok(r.Optional === undefined || typeof r.Optional === 'boolean');
      assert.equal(p.Dependencies.includes(r.Id), !r.Optional, 'Required IDs must also be in Dependencies');
      assert.ok(r.Capability === undefined || identifier(r.Capability));
      if (r.MinimumVersion !== undefined) parts(r.MinimumVersion);
      if (r.MaximumVersionExclusive !== undefined) parts(r.MaximumVersionExclusive);
      if (r.MinimumVersion && r.MaximumVersionExclusive)
        assert.ok(compare(r.MinimumVersion, r.MaximumVersionExclusive) < 0, 'Empty version interval');
    }
    bounded(p.Requirements.map(r => r.Id), 32, v => identifier(v) && p.Id !== v);
    assert.ok(rules(p).length <= 32);
  }
  // A portable build must actually be able to start its complete required graph on each target.
  const depths = new Map();
  function depth(p, ancestors) {
    assert.ok(!ancestors.includes(p.Id), 'Dependency cycle: ' + p.Id);
    if (depths.has(p.Id)) return depths.get(p.Id);
    let result = 1;
    for (const r of rules(p)) {
      if (r.Optional) continue;
      const provider = map.get(r.Id);
      assert.ok(provider && p.Platforms.every(t => provider.Platforms.includes(t)), 'Missing provider ' + r.Id);
      assert.ok(!r.Capability || provider.Provides.includes(r.Capability), 'Missing capability ' + r.Capability);
      assert.ok((!r.MinimumVersion || compare(provider.Version, r.MinimumVersion) >= 0) &&
        (!r.MaximumVersionExclusive || compare(provider.Version, r.MaximumVersionExclusive) < 0),
        'Incompatible provider ' + r.Id);
      result = Math.max(result, 1 + depth(provider, [...ancestors, p.Id]));
    }
    assert.ok(result <= 64, 'Dependency graph too deep');
    depths.set(p.Id, result);
    return result;
  }
  for (const p of plugins) depth(p, []);
  return plugins;
}

function checkWindows(plugins) {
  const desktop = new Map();
  for (const item of readdirSync(loc('src'), { withFileTypes: true })) {
    if (!item.isDirectory() || !item.name.startsWith('InkCanvas.Modules.')) continue;
    if (!readdirSync(loc('src/' + item.name)).includes('module.json')) continue;
    const manifest = JSON.parse(read('src/' + item.name + '/module.json'));
    assert.ok(!desktop.has(manifest.Id), 'Duplicate desktop identity ' + manifest.Id);
    desktop.set(manifest.Id, manifest);
  }
  for (const p of plugins.filter(v => v.Platforms.includes('windows'))) {
    const native = desktop.get(p.Id);
    assert.ok(native, 'Windows module missing for ' + p.Id);
    for (const field of ['Id', 'NameKey', 'Version', 'ApiVersion', 'Provides', 'Dependencies', 'Requirements'])
      assert.deepEqual(native[field] ?? [], p[field], p.Id + ' Windows manifest drift: ' + field);
  }
}
function build(plugins, kotlin) {
  const q = s => JSON.stringify(s ?? '');
  const list = a => kotlin ? 'listOf(' + a.join(', ') + ')' : '[' + a.join(', ') + ']';
  const make = (type, entries) => kotlin ? type + '(' + Object.values(entries).join(', ') + ')' :
    '{ ' + Object.entries(entries).map(([k, v]) => k + ': ' + v).join(', ') + ' }';
  const items = plugins.filter(p => p.Platforms.includes(kotlin ? 'android' : 'harmony')).map(p => {
    const requirements = rules(p).map(r => make('MobileRequirement', {
      id: q(r.Id), minimumVersion: q(r.MinimumVersion), maximumVersionExclusive: q(r.MaximumVersionExclusive),
      capability: q(r.Capability), optional: r.Optional === true
    }));
    return '    ' + make('MobilePlugin', { id: q(p.Id), nameKey: q(p.NameKey), version: q(p.Version),
      defaultEnabled: p.DefaultEnabled, provides: list(p.Provides.map(q)), requirements: list(requirements) });
  });
  const start = '// Generated by tools/gen-plugin-catalog.mjs from shared/plugins/catalog.json. Do not edit.\n';
  return kotlin ? start + 'package hehs.inkcanvas.qiqi.plugins\n\n' +
    'internal object MobilePlugins : PluginCatalog(listOf(\n' + items.join(',\n') + '\n))\n' :
    start + "import { PluginCatalog } from './PluginCatalog';\nimport type { MobilePlugin, MobileDependency } from './PluginCatalog';\n" +
    "export type { MobilePlugin, MobileRequirement, MobileDependency } from './PluginCatalog';\n\n" +
    'const catalog: PluginCatalog = new PluginCatalog([\n' + items.join(',\n') + '\n]);\n\n' +
    'export class MobilePlugins {\n' +
    '  static all(): MobilePlugin[] { return catalog.all(); }\n' +
    '  static get(id: string): MobilePlugin | undefined { return catalog.get(id); }\n' +
    '  static ready(id: string, disabled: string[], unavailable: string[]): boolean {\n' +
    '    return catalog.ready(id, disabled, unavailable);\n  }\n' +
    '  static available(id: string, capability: string, disabled: string[], unavailable: string[]): boolean {\n' +
    '    return catalog.available(id, capability, disabled, unavailable);\n  }\n' +
    '  static canUse(consumerId: string, providerId: string, capability: string, disabled: string[], unavailable: string[]): boolean {\n' +
    '    return catalog.canUse(consumerId, providerId, capability, disabled, unavailable);\n  }\n' +
    '  static inspect(id: string, disabled: string[], unavailable: string[]): MobileDependency[] {\n' +
    '    return catalog.inspect(id, disabled, unavailable);\n  }\n}\n';
}

// A package describes controls already compiled into the host. Never execute or dereference its values.
export function validateVisualizer(bytes, plugin) {
  assert.ok(bytes.length > 0 && bytes.length <= 32768, 'Invalid plugin resource size');
  const data = JSON.parse(new TextDecoder('utf-8', { fatal: true }).decode(bytes));
  assert.ok(Buffer.from(JSON.stringify(data, null, 2) + '\n').equals(bytes), 'Expected canonical UTF-8 without duplicate keys');
  assert.deepEqual(Object.keys(data), ['schema', 'id', 'version', 'apiVersion', 'capability', 'controls', 'palette', 'strokeWidths']);
  assert.equal(data.schema, 'inkcanvas.mobile.plugin.v1');
  assert.equal(data.id, plugin.Id);
  assert.equal(data.version, plugin.Version);
  assert.equal(data.apiVersion, plugin.ApiVersion);
  assert.ok(plugin.Platforms.includes('android') && plugin.Platforms.includes('harmony'));
  assert.ok(plugin.Provides.includes(data.capability) && data.capability === 'visualizer.capture.v1');
  assert.deepEqual(Object.keys(data.controls), ['live', 'frozen']);
  for (const [mode, required] of Object.entries({
    live: ['switch', 'torch', 'zoomOut', 'zoomIn', 'freeze', 'capture'],
    frozen: ['resume', 'rotate', 'mirror', 'annotate', 'undo', 'insert', 'share']
  })) {
    bounded(data.controls[mode], required.length, v => required.includes(v));
    assert.equal(data.controls[mode].length, required.length);
  }
  bounded(data.palette, 5, v => typeof v === 'string' && /^#[0-9A-F]{6}$/.test(v));
  bounded(data.strokeWidths, 3, v => Number.isInteger(v) && v >= 1 && v <= 20);
  assert.equal(data.palette.length, 5);
  assert.equal(data.strokeWidths.length, 3);
  assert.deepEqual(data.strokeWidths, data.strokeWidths.slice().sort((a, b) => a - b));
  return createHash('sha256').update(bytes).digest('hex');
}

function releaseFiles(plugins) {
  const plugin = plugins.find(p => p.Id === 'inkcanvas.visualizer');
  const path = 'plugins/visualizer-' + plugin.Version + '.icplugin';
  const bytes = readFileSync(loc('harmony/entry/src/main/resources/rawfile/' + path));
  const sha256 = validateVisualizer(bytes, plugin);
  const fields = { path, url: 'https://inkcanvas.chemwiki.xyz/' + path,
    mirrorUrl: 'https://qixinia.github.io/Ink-Canvas-WinUI-HEHS/site/' + path,
    sha256, size: bytes.length, version: plugin.Version };
  const header = '// Generated by tools/gen-plugin-catalog.mjs. Only this resource may be installed.\n';
  const kt = Object.entries(fields).map(([k, v]) => '    const val ' + k + ' = ' + JSON.stringify(v));
  const ts = Object.entries(fields).map(([k, v]) => '  static readonly ' + k + ': ' + typeof v + ' = ' + JSON.stringify(v) + ';');
  return [
    ['android/app/src/main/java/hehs/inkcanvas/qiqi/plugins/GeneratedVisualizerRelease.kt', header +
      'package hehs.inkcanvas.qiqi.plugins\n\ninternal object VisualizerRelease {\n' + kt.join('\n') + '\n}\n'],
    ['harmony/entry/src/main/ets/pages/GeneratedVisualizerRelease.ts', header +
      'export class VisualizerRelease {\n' + ts.join('\n') + '\n}\n']
  ];
}

export function outputs() {
  const source = read('shared/plugins/catalog.json');
  const data = JSON.parse(source);
  assert.equal(source, JSON.stringify(data, null, 2) + '\n', 'Catalog must use canonical JSON without duplicate fields');
  const plugins = validateCatalog(data);
  checkWindows(plugins);
  for (const language of ['zh-Hans', 'en-US']) {
    const keys = new Set();
    const folder = 'parity/i18n/catalog/' + language + '/';
    for (const file of readdirSync(loc(folder)).filter(name => name.endsWith('.json')))
      for (const k of Object.keys(JSON.parse(read(folder + file)))) keys.add(k);
    for (const p of plugins) assert.ok(keys.has(p.NameKey), 'Missing localized name ' + p.NameKey);
  }
  return new Map([
    ...releaseFiles(plugins),
    ['android/app/src/main/java/hehs/inkcanvas/qiqi/plugins/GeneratedPluginCatalog.kt', build(plugins, true)],
    ['harmony/features/src/main/ets/plugins/GeneratedPluginCatalog.ts', build(plugins, false)]
  ]);
}
if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const check = process.argv[2] === '--check';
  if (process.argv.length > 3 || process.argv[2] && !check) throw new Error('Usage: node tools/gen-plugin-catalog.mjs [--check]');
  for (const [file, text] of outputs()) {
    if (check) assert.equal(read(file), text, 'Stale catalog: ' + file);
    else {
      mkdirSync(dirname(loc(file)), { recursive: true });
      writeFileSync(loc(file), text, 'utf8');
    }
  }
  console.log('Plugin catalog OK (Windows, Android, HarmonyOS)');
}
