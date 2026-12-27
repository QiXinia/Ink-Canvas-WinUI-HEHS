// Exercise the actual legacy converter from the two local APKs without an ADB device.
// This checks file conversion and the embedded text marker. Layout and PDFium still need a device.
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import { legacyConverter } from './office-wasm-node.mjs';

const Zip = createRequire(import.meta.url)('../harmony/entry/src/main/resources/rawfile/courseware/jszip.min.js');
const output = new URL('../android/app/build/outputs/apk/', import.meta.url);
const load = async name => Zip.loadAsync(await readFile(new URL(name, output)));
const host = await load('officeProbe/app-officeProbe.apk');
const tests = await load('androidTest/officeProbe/app-officeProbe-androidTest.apk');
const input = name => tests.file('assets/office-device/' + name);
const cases = JSON.parse(await input('manifest.json').async('text'));
assert([8, 146].includes(cases.length));
const wasm = await host.file('assets/x2t.wasm.gzip').async('uint8array');
const glue = await host.file('assets/x2t.js').async('text');
const converter = await host.file('assets/legacy-office.js').async('text');
const convert = legacyConverter(wasm, glue, converter);

let converted = 0;
for (const item of cases) {
  const kind = item.name.split('.').at(-1);
  let bytes = await input(item.name).async('uint8array');
  if (['doc', 'ppt', 'pps'].includes(kind)) {
    assert.deepEqual([...bytes.slice(0, 8)], [208, 207, 17, 224, 161, 177, 26, 225]);
    const result = await convert(bytes, kind);
    assert.equal(result.kind, kind === 'doc' ? 'docx' : 'pptx');
    bytes = Buffer.from(result.bytes);
    converted++;
  }
  const office = await Zip.loadAsync(bytes);
  const xml = Object.keys(office.files).filter(path =>
    kind.startsWith('doc') ? path === 'word/document.xml' : /^ppt\/slides\/slide[0-9]+\.xml$/.test(path));
  assert.equal(xml.length, kind.startsWith('doc') ? 1 : item.pages.length, item.name);
  const text = (await Promise.all(xml.map(file => office.file(file).async('text')))).join('');
  assert(text.replaceAll(/<[^>]+>/g, '').includes(item.token), item.name + ' lost its marker');
}
assert.equal(converted * 2, cases.length);
console.log('Offline APK check passed for ' + converted + ' WASM conversions and ' + cases.length + ' XML text markers.');
