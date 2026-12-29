#!/usr/bin/env node
// The two WebView hosts must agree on assets and limits. Never generate a relaxed wildcard route.
import { readFileSync, writeFileSync, readdirSync } from 'node:fs';
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import assert from 'node:assert/strict';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const read = path => readFileSync(resolve(root, path), 'utf8').replaceAll('\r\n', '\n');
const source = JSON.parse(read('shared/courseware/contract.json'));
const check = process.argv.includes('--check');
const constants = {
  RENDERER_ORIGIN: source.origin, OFFICE_RENDERER_URL: source.origin + source.entry,
  CHUNK: source.chunkBytes, MAX_DOCUMENT: source.documentBytes, MAX_FRAME: source.pageResultChars, MAX_PAGES: source.maxPages,
  MAX_PDF_DOCUMENT: source.pdf.documentBytes, MAX_PDF_PAGES: source.pdf.maxPages,
  MAX_PDF_REVISION: source.pdf.inkRevisionBytes,
  SCAN_PAGE_LIMIT: source.scanner.pageLimit, SCAN_PAGE_CHARS: source.scanner.pageChars,
  SCAN_TEXT_LIMIT: source.scanner.galleryChars, SCAN_EDGE: source.scanner.maxEdge,
  SCAN_MIN_CROSS: source.scanner.minimumCross
};
const resources = Object.entries(source.resources).flatMap(([mime, files]) => files.map(name => [name, mime]));
const names = new Set(resources.map(([name]) => name));
assert.equal(names.size, resources.length);
assert.equal(source.origin, 'https://courseware.inkcanvas.invalid/');
assert(names.has(source.entry));
assert(resources.every(([name]) => /^[a-z0-9][a-z0-9.-]*\.(js|gz|html)$/.test(name)));
assert(source.methods.every(name => /^[a-z][a-zA-Z0-9]+$/.test(name)));
assert.equal(source.version, 1);
assert(source.chunkBytes > 0 && source.chunkBytes <= 196608);
assert(Number.isInteger(source.pdf.documentBytes) && source.pdf.documentBytes >= source.documentBytes);
assert(Number.isInteger(source.pdf.inkRevisionBytes) && source.pdf.inkRevisionBytes > 0 &&
  source.pdf.inkRevisionBytes < source.pdf.documentBytes);
assert(Number.isInteger(source.pdf.maxPages) && source.pdf.maxPages >= source.maxPages);
assert(source.scanner.pageChars <= source.pageResultChars && source.scanner.galleryChars < source.documentBytes);
assert(source.scanner.filters.length === 6 && source.scanner.filters.every(key => /^[A-Za-z.]+$/.test(key)));
assert.deepEqual(Object.keys(source.fileOpenTypes).sort(), [...Object.keys(source.types), 'pdf'].sort());
const openTypes = new Map(Object.entries(source.fileOpenTypes).map(([ext, type]) => [type, ext]));
assert.equal(openTypes.size, Object.keys(source.fileOpenTypes).length, 'Duplicate UTD');
const mimeTypes = { ...source.types, pdf: 'application/pdf' };
for (const [ext, type] of Object.entries(mimeTypes)) {
  if (!openTypes.has(type)) openTypes.set(type, ext); // PPT and PPS share a MIME type.
}
const header = '// Generated from shared/courseware/contract.json by tools/gen-courseware-contract.mjs. Do not edit.';
const quote = JSON.stringify;
const ts = [header, ...Object.entries(constants).map(([key, val]) => 'export const ' + key + ' = ' + quote(val) + ';'),
  'export const SCAN_FILTERS: string[] = ' + quote(source.scanner.filters) + ';',
  'export const OFFICE_TYPES: string[] = ' + quote(Object.keys(source.types)) + ';',
  'export const OPEN_DOCUMENT_TYPES: Map<string, string> = new Map([',
  [...openTypes].map(row => '  ' + quote(row)).join(',\n'), ']);',
  'export const RENDERER_ASSETS: Map<string, string> = new Map([',
  resources.map(row => '  ' + quote(row)).join(',\n'), ']);', ''].join('\n');
const ktMap = rows => rows.map(([key, val]) => '        ' + quote(key) + ' to ' + quote(val)).join(',\n');
const kt = [header, 'package hehs.inkcanvas.qiqi.features', '', 'internal object OfficeContract {',
  ...Object.entries(constants).map(([key, val]) => '    const val ' + key + ' = ' + quote(val)),
  '    val scanFilters = listOf(' + source.scanner.filters.map(key => quote(key)).join(', ') + ')',
  '    val types = mapOf(', ktMap(Object.entries(source.types)), '    )',
  '    val assets = mapOf(', ktMap(resources), '    )',
  '    val methods = setOf(', source.methods.map(name => '        ' + quote(name)).join(',\n'), '    )', '}', ''].join('\n');
const js = [header, 'window.scanContract = Object.freeze(' + quote(source.scanner, null, 2) + ');', ''].join('\n');
const pdfJs = [header, ...['CHUNK', 'MAX_PDF_DOCUMENT', 'MAX_PDF_PAGES', 'MAX_PDF_REVISION']
  .map(key => 'export const ' + key + ' = ' + quote(constants[key]) + ';'), ''].join('\n');
const generated = new Map([
  ['harmony/entry/src/main/resources/rawfile/courseware/scan-contract.js', js],
  ['harmony/entry/src/main/resources/rawfile/pdf-fallback/limits.js', pdfJs],
  ['harmony/entry/src/main/ets/pages/OfficeContract.ts', ts],
  ['android/app/src/main/java/hehs/inkcanvas/qiqi/features/OfficeContract.kt', kt]
]);
for (const [path, content] of generated) {
  if (check) assert.equal(read(path), content, 'Stale generated contract ' + path);
  else writeFileSync(resolve(root, path), content);
}
if (check) {
  const harmony = JSON.parse(read('harmony/entry/src/main/module.json5').replace(/^\s*\/\/.*$/gm, '')).module;
  const entry = harmony.abilities.find(item => item.name === harmony.mainElement);
  const routes = entry.skills.find(item => item.actions.includes('ohos.want.action.viewData'))?.uris;
  // ENB is handled by the native board importer and never sent to the Office renderer.
  const boardTypes = ['hehs.inkcanvas.qiqi.enb', 'application/vnd.inkcanvas.enb', 'application/x-enb'];
  const fileTypes = [...Object.values(source.fileOpenTypes), ...boardTypes];
  assert.deepEqual(routes, fileTypes.map(type => ({ scheme: 'file', type, linkFeature: 'FileOpen' })),
    'HarmonyOS FileOpen routes must match supported document types');
  const filters = read('android/app/src/main/AndroidManifest.xml').match(/<intent-filter>[\s\S]*?<\/intent-filter>/g);
  for (const action of ['VIEW', 'SEND']) {
    const filter = filters.find(value => value.includes('android.intent.action.' + action + '"'));
    assert(filter?.includes('android.intent.category.DEFAULT'), 'Missing default Android ' + action + ' route');
    for (const type of new Set([...Object.values(mimeTypes), ...boardTypes.filter(value => value.includes('/'))])) {
      assert(filter.includes('android:mimeType="' + type + '"'), 'Missing ' + type + ' in Android ' + action);
    }
  }
  const base = 'harmony/entry/src/main/resources/rawfile/courseware/';
  const present = readdirSync(resolve(root, base)).filter(name => /\.(js|html|wasm\.gz)$/.test(name));
  assert.deepEqual(present.sort(), [...names].sort(), 'WebView assets have drifted');
  const html = read(base + source.entry);
  for (const [, name] of html.matchAll(/<script\s+src="([^"]+)"/g)) assert(names.has(name), 'Script not declared: ' + name);
  const bridge = read(base + 'renderer.js').split('window.courseware = {').at(-1);
  const methods = [...bridge.matchAll(/^    ([A-Za-z]+)\(/gm)].map(match => match[1]);
  assert.deepEqual(methods.sort(), source.methods.sort(), 'Unexpected bridge methods');
  assert(read('android/app/build.gradle').includes(base.slice(0, -1)), 'Android must package the same engine');
}
console.log('Office v' + source.version + ' · ' + names.size + ' assets · ' + source.methods.length + ' methods · ' +
  Object.keys(source.types).length + ' formats · ' + (check ? 'verified' : 'generated'));
