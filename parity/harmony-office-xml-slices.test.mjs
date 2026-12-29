import assert from 'node:assert/strict';
import test from 'node:test';
import { readBoardZip, writeBoardZip } from '../harmony/core/src/main/ets/persistence/BoardZip.ts';
import { loadAdapter } from './node/arkts-adapter.mjs';

test('Harmony passes native XML an independently NUL-terminated buffer for each bounded ZIP entry', async () => {
  const xml = '<?xml version="1.0" encoding="utf-8" standalone="no"?><Package Version="1"/>';
  const encoded = new TextEncoder().encode(xml);
  const archive = writeBoardZip(new Map([['Slides/Slide_0.xml', encoded], ['Config.xml', encoded]]));
  const parts = await readBoardZip(archive, () => { throw new Error('Stored part unexpectedly requested inflation'); }, '');
  const stored = parts.get('Slides/Slide_0.xml');
  assert.ok(stored.byteOffset > 0 && stored.buffer === archive.buffer);

  const seen = [];
  const event = { START_TAG: 1, END_TAG: 2, END_DOCUMENT: 3, TEXT: 4, CDSECT: 5 };
  globalThis.harmonyXmlBoundaryNative = { EventType: event, XmlPullParser: class {
    constructor(view) {
      seen.push(view);
      // Emulate the native consumer reading until the terminator in the backing buffer.
      const native = new Uint8Array(view.buffer);
      assert.equal(native.indexOf(0), encoded.length);
      assert.equal(native.length, encoded.length + 1);
      assert.equal(new TextDecoder().decode(native.subarray(0, native.indexOf(0))), xml);
      assert.equal(view.byteOffset, 0);
      assert.equal(view.byteLength, encoded.length);
    }
    parseXml(options) {
      assert.equal(options.supportDoctype, false);
      assert.equal(options.ignoreNameSpace, true);
      options.tokenValueCallbackFunction(event.START_TAG, { getName: () => 'Package', getDepth: () => 1 });
      options.attributeWithTagCallbackFunction('Package', 'Version', '1');
      options.tokenValueCallbackFunction(event.END_TAG, {});
      options.tokenValueCallbackFunction(event.END_DOCUMENT, {});
    }
  } };
  try {
    const { readOfficeXml } = await loadAdapter(new URL('../harmony/entry/src/main/ets/pages/OfficeXml.ets', import.meta.url), {
      '@kit.ArkTS': 'export const xml = globalThis.harmonyXmlBoundaryNative;'
    });
    const padded = new Uint8Array(encoded.length + 1);
    padded.set(encoded);
    for (const bytes of [stored, padded.subarray(0, encoded.length), encoded]) {
      const document = readOfficeXml(bytes);
      assert.equal(document.name, 'Package');
      assert.equal(document.attribute('Version'), '1');
    }
    assert.notEqual(seen[0].buffer, archive.buffer);
    assert.notEqual(seen[1].buffer, padded.buffer);
    assert.notEqual(seen[2].buffer, encoded.buffer);
    assert.throws(() => readOfficeXml(stored, stored.length - 1));
    assert.equal(seen.length, 3);
  } finally {
    delete globalThis.harmonyXmlBoundaryNative;
  }
});
