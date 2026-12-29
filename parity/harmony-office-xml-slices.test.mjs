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
  let expected = xml;
  const event = { START_TAG: 1, END_TAG: 2, END_DOCUMENT: 3, TEXT: 4, CDSECT: 5 };
  globalThis.harmonyXmlBoundaryNative = { EventType: event, XmlPullParser: class {
    constructor(view) {
      seen.push(view);
      // Emulate the native consumer reading until the terminator in the backing buffer.
      const native = new Uint8Array(view.buffer);
      const physicalSize = native.length - 1;
      assert.equal(native.indexOf(0), physicalSize);
      assert.equal(new TextDecoder().decode(native.subarray(0, physicalSize)), expected);
      assert.equal(view.byteOffset, 0);
      assert.equal(view.byteLength, physicalSize);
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
      '@kit.ArkTS': `export const xml = globalThis.harmonyXmlBoundaryNative;
        export const util = {
          TextDecoder: { create: (label, options) => { const decoder = new TextDecoder(label, options); return { decodeToString: data => decoder.decode(data) }; } },
          TextEncoder: { create: () => ({ encodeInto: text => new TextEncoder().encode(text) }) }
        };`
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
    const encoder = new TextEncoder();
    assert.throws(() => readOfficeXml(encoder.encode(xml + '\0<Package/>')), /Office XML/);
    readOfficeXml(encoder.encode('\uFEFF' + xml));
    expected = '<Package Version="1"/>';
    readOfficeXml(encoder.encode(expected));
    const utf16 = (text, be) => {
      const output = new Uint8Array(2 + text.length * 2);
      const view = new DataView(output.buffer);
      view.setUint16(0, 0xfeff, !be);
      for (let i = 0; i < text.length; i++) view.setUint16(i * 2 + 2, text.charCodeAt(i), !be);
      return output;
    };
    expected = '<?xml version="1.0" encoding="utf-8"?><Package>写字😀</Package>';
    for (const be of [false, true]) {
      const input = utf16(expected.replace('utf-8', be ? 'UTF-16BE' : 'UTF-16'), be);
      readOfficeXml(input);
      assert.throws(() => readOfficeXml(input.subarray(0, input.length - 1)), /Office XML/);
      assert.throws(() => readOfficeXml(utf16(expected.replace('写字', '写\0字').replace('utf-8', 'UTF-16'), be)), /Office XML/);
      assert.throws(() => readOfficeXml(utf16(expected, be)), /Office XML/);
      const long = utf16('<Package>' + '字'.repeat(100) + '</Package>', be);
      assert.throws(() => readOfficeXml(long, long.length), /Office XML/);
    }
  } finally {
    delete globalThis.harmonyXmlBoundaryNative;
  }
});
