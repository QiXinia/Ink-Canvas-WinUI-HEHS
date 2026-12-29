import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { approveVisualizerPackage, parseVisualizerPackage, visualizerPackageIsNewer, VISUALIZER_PACKAGE_MAX_BYTES }
  from '../harmony/entry/src/main/ets/pages/VisualizerPackage.ts';
import { VisualizerRelease } from '../harmony/entry/src/main/ets/pages/GeneratedVisualizerRelease.ts';
import { loadAdapter } from './node/arkts-adapter.mjs';

const entry = '../harmony/entry/src/main/';
const fixture = readFileSync(new URL(entry + 'resources/rawfile/' + VisualizerRelease.path, import.meta.url));
const decoder = new TextDecoder('utf-8', { fatal: true });
const decode = data => decoder.decode(data);
const digest = async data => createHash('sha256').update(data).digest('hex');
const source = decode(fixture);
const edit = change => {
  const draft = JSON.parse(source);
  change(draft);
  return JSON.stringify(draft);
};
const approve = data => approveVisualizerPackage(data, VisualizerRelease, digest, decode);

test('the bundled, file and repository inputs require the same approved response bytes', async () => {
  const held = Buffer.concat([Buffer.from('header'), fixture, Buffer.from('trailer')]);
  const slice = held.subarray(6, 6 + fixture.length);
  const approved = await approve(slice);
  assert.equal(approved.raw, source);
  assert.equal(approved.manifest.version, VisualizerRelease.version);
  assert.deepEqual(approved.manifest.strokeWidths, [2, 4, 7]);
  assert.deepEqual(approved.manifest.palette, ['#E5484D', '#FFCC00', '#27AE60', '#3388FF', '#FFFFFF']);

  assert.equal(await approve(held), null);
  assert.equal(await approve(fixture.subarray(0, fixture.length - 1)), null);
  const altered = Buffer.from(source.replace('#E5484D', '#E5484C'));
  assert.equal(altered.length, fixture.length);
  assert.equal(await approve(altered), null);
  assert.equal(await approve(Buffer.alloc(VISUALIZER_PACKAGE_MAX_BYTES + 1)), null);
  assert.equal(await approveVisualizerPackage(fixture, { ...VisualizerRelease, version: '1.9.0' }, digest, decode), null);
});

test('resource configuration accepts all declared controls and rejects executable or malformed data', () => {
  assert.deepEqual(parseVisualizerPackage(source).controls.live,
    ['switch', 'torch', 'zoomOut', 'zoomIn', 'freeze', 'capture']);
  assert.deepEqual(parseVisualizerPackage(source).controls.frozen,
    ['resume', 'rotate', 'mirror', 'annotate', 'undo', 'insert', 'share']);
  for (const invalid of [null, '', '[]', '{', ' '.repeat(VISUALIZER_PACKAGE_MAX_BYTES + 1),
    edit(pack => { pack.url = 'https://example.invalid/'; }),
    edit(pack => { pack.code = 'startCamera()'; }),
    edit(pack => { pack.apiVersion = '1'; }),
    edit(pack => { pack.capability = 'visualizer.capture.v2'; }),
    edit(pack => { pack.id = 'inkcanvas.physics-lab'; }),
    edit(pack => { pack.controls.live.pop(); }),
    edit(pack => { pack.controls.live[0] = 'capture'; }),
    edit(pack => { pack.controls.live[0] = 'share'; }),
    edit(pack => { pack.controls.frozen = false; }),
    edit(pack => { pack.controls.hidden = 'redirect'; }),
    edit(pack => { pack.palette = ['#ffffff', '#FFFFFF']; }),
    edit(pack => { pack.palette = ['hsl(4,0,0)']; }),
    edit(pack => { pack.strokeWidths = [0, 6]; }),
    edit(pack => { pack.strokeWidths = [true, 6]; }),
    edit(pack => { pack.strokeWidths = [2, 2, 7]; }),
    edit(pack => { pack.version = '1.2.1-beta'; })]) assert.equal(parseVisualizerPackage(invalid), null);
  assert.ok(visualizerPackageIsNewer('1.10.0', '1.9.9'));
  assert.equal(visualizerPackageIsNewer('1.2.1', VisualizerRelease.version), false);
  assert.equal(visualizerPackageIsNewer('1.02.0', '1.1.0'), false);
});

test('native installation reads only approved assets and a cancelled or invalid source leaves the previous record intact', async () => {
  const files = new Map([['chosen.icplugin', fixture]]);
  const pickerFilters = [];
  const destinations = [];
  let pickerFiles = ['chosen.icplugin'];
  let networkBytes = fixture;
  let networkResponse = (url => ({ responseCode: 200, result: new Uint8Array(networkBytes).buffer }));
  let requestClosed = 0;
  let finishDownload;
  let blockDownload = false;
  const storage = {
    fullPathPublic: name => name,
    exists: name => files.has(name),
    writeTextAtomic(name, data, durable) {
      assert.equal(durable, true);
      files.set(name, Buffer.from(data));
      return true;
    },
    delete: name => files.delete(name)
  };
  globalThis.__visualizerNativePackageFixture = {
    core: {
      fileIo: {
        OpenMode: { READ_ONLY: 0 },
        async open(path) { assert.ok(files.has(path)); return { fd: path }; },
        async stat(fd) { return { size: files.get(fd).length }; },
        async close() {}
      },
      picker: { DocumentViewPicker: class {
        async select(options) { pickerFilters.push(options); return pickerFiles; }
      } }
    },
    platform: {
      coursewareFileName: path => path,
      documentDataSha256: digest,
      readDocumentBuffer: async (path, size) => {
        const source = files.get(path);
        assert.equal(source.length, size);
        return new Uint8Array(source).buffer;
      }
    },
    http: {
      RequestMethod: { GET: 'GET' }, HttpDataType: { ARRAY_BUFFER: 'arraybuffer' },
      createHttp: () => ({
        async request(url, options) {
          destinations.push(url);
          assert.equal(options.maxLimit, VISUALIZER_PACKAGE_MAX_BYTES);
          assert.equal(options.maxRedirects, 0);
          if (blockDownload) await new Promise((_, reject) => { finishDownload = reject; });
          return networkResponse(url);
        },
        destroy() { requestClosed++; }
      })
    }
  };
  const moduleSource = new URL(entry + 'ets/pages/VisualizerPackageStore.ets', import.meta.url);
  try {
    const { VisualizerPackageStore, VisualizerPackageSource } = await loadAdapter(moduleSource, {
      '@kit.AbilityKit': 'export const common = {};',
      '@kit.ArkTS': `export const util = {
        TextEncoder: { create: () => ({ encodeInto: text => new TextEncoder().encode(text) }) },
        TextDecoder: { create: () => ({ decodeWithStream: data => new TextDecoder('utf-8', { fatal: true }).decode(data) }) }
      };`,
      '@kit.CoreFileKit': 'export const { fileIo, picker } = globalThis.__visualizerNativePackageFixture.core;',
      '@kit.NetworkKit': 'export const http = globalThis.__visualizerNativePackageFixture.http;',
      '@inkcanvas/platform': `export const { coursewareFileName, documentDataSha256, readDocumentBuffer } =
        globalThis.__visualizerNativePackageFixture.platform;`
    });
    const context = { resourceManager: { async getRawFileContent(path) {
      assert.equal(path, VisualizerRelease.path);
      return fixture;
    } } };
    const store = new VisualizerPackageStore();
    for (const source of [VisualizerPackageSource.Bundled, VisualizerPackageSource.Local, VisualizerPackageSource.Repository]) {
      const result = await store.install(context, source);
      assert.equal(result.cancelled, false);
      assert.equal(result.installed.source, source);
      assert.equal(store.save(storage, result.installed), true);
      const restored = await store.load(storage);
      assert.equal(restored.source, source);
      assert.equal(restored.raw, decode(fixture));
    }
    assert.deepEqual(pickerFilters, [{ maxSelectNumber: 1, fileSuffixFilters: ['.icplugin'] }]);
    assert.deepEqual(destinations, [VisualizerRelease.url]);
    pickerFiles = [];
    assert.deepEqual(await store.install(context, VisualizerPackageSource.Local), { installed: null, cancelled: true });
    pickerFiles = ['fake.json'];
    assert.deepEqual(await store.install(context, VisualizerPackageSource.Local), { installed: null, cancelled: false });
    networkBytes = Buffer.from(source.replace('#E5484D', '#E5484C'));
    assert.deepEqual(await store.install(context, VisualizerPackageSource.Repository), { installed: null, cancelled: false });
    assert.deepEqual(destinations.slice(-2), [VisualizerRelease.url, VisualizerRelease.mirrorUrl]);
    networkBytes = fixture;
    networkResponse = url => ({ responseCode: 200,
      result: new Uint8Array(url === VisualizerRelease.url ? Buffer.from('<html>proxy error</html>') : fixture).buffer });
    const fromMirror = await store.install(context, VisualizerPackageSource.Repository);
    assert.equal(fromMirror.installed?.raw, decode(fixture));
    assert.deepEqual(destinations.slice(-2), [VisualizerRelease.url, VisualizerRelease.mirrorUrl]);
    networkResponse = url => url === VisualizerRelease.url ?
      { responseCode: 302, header: { Location: 'https://example.invalid/foreign' }, result: new ArrayBuffer(0) } :
      { responseCode: 200, result: new Uint8Array(fixture).buffer };
    assert.equal((await store.install(context, VisualizerPackageSource.Repository)).installed?.raw, decode(fixture));
    assert.deepEqual(destinations.slice(-2), [VisualizerRelease.url, VisualizerRelease.mirrorUrl]);
    blockDownload = true;
    const requestsBeforeCancel = destinations.length;
    const pending = store.install(context, VisualizerPackageSource.Repository);
    store.cancelDownload();
    finishDownload(new Error('request destroyed'));
    assert.deepEqual(await pending, { installed: null, cancelled: true });
    assert.equal(destinations.length, requestsBeforeCancel + 1);
    assert.equal(requestClosed, destinations.length);
    assert.equal((await store.load(storage)).raw, decode(fixture));
    assert.equal(store.remove(storage), true);
    assert.equal(await store.load(storage), null);
  } finally {
    delete globalThis.__visualizerNativePackageFixture;
  }
});

test('the host presents the four native sections and never applies package styling to scans', () => {
  const index = readFileSync(new URL(entry + 'ets/pages/Index.ets', import.meta.url), 'utf8');
  const settings = index.slice(index.indexOf('  SettingsExtensions()'), index.indexOf('  private NativeExtensionSettings()'));
  assert.deepEqual([...settings.matchAll(/SettingSection\(t\('settings\.extensions\.section\.(\w+)'\)\)/g)].map(match => match[1]),
    ['native', 'external', 'available', 'repository']);
  assert.match(index, /if \(this\.installedVisualizer !== null\) return true;\s*this\.visualizerPackageStatus = '';\s*this\.visualizerInstallerOpen = true;\s*return false;/);
  const scan = readFileSync(new URL(entry + 'ets/pages/PaperScanPanel.ets', import.meta.url), 'utf8');
  assert.match(scan, /visualizerPackage: this\.cameraEntry \? this\.visualizerPackage : null/);
  const preview = readFileSync(new URL(entry + 'ets/pages/LivePaperPreview.ets', import.meta.url), 'utf8');
  assert.match(preview, /paperStillJpeg\(still, this\.ink\.slice\(\), this\.turns \* 90, this\.mirror, 1800, 92\)/);
  assert.match(preview, /shareVisualizerJpeg\(context, new Uint8Array\(data\), canShare\)/);
});
