// A generated, local PPT exercises the converter's fallback when workers are unavailable.
import assert from 'node:assert/strict';
import { lstatSync, readFileSync, realpathSync } from 'node:fs';
import { resolve } from 'node:path';
import { legacyConverter } from '../office-wasm-node.mjs';

const root = resolve(import.meta.dirname, '../..');
const resources = resolve(root, 'harmony/entry/src/main/resources/rawfile/courseware');
const allowed = new Set(Object.values(JSON.parse(
  readFileSync(resolve(root, 'shared/courseware/contract.json'), 'utf8')).resources).flat());
const resource = (name, encoding) => {
  const path = resolve(resources, name);
  assert(allowed.has(name) && realpathSync(path) === path && lstatSync(path).isFile());
  return readFileSync(path, encoding);
};
const convert = legacyConverter(resource('x2t.wasm.gz'), resource('x2t.js', 'utf8'), resource('legacy-office.js', 'utf8'));
const path = resolve(root, 'artifacts/current-pptx-paired/review-poi/groups.ppt');
assert(realpathSync(path) === path && lstatSync(path).isFile() && lstatSync(path).size <= 100_000);
const bytes = readFileSync(path);
const offset = bytes.indexOf('bg1="dk1"');
assert(offset > 0 && bytes.lastIndexOf('bg1="dk1"') === offset, 'Regenerate the synthetic fixture');
const original = Buffer.from(bytes);
const first = await convert(bytes, 'ppt');
assert.deepEqual(bytes, original);
assert.equal(first.kind, 'pptx');
assert.equal(first.colorMaps?.size, 7);
assert.equal(first.colorMaps.get(1027).join(), 'dk1,lt1,dk2,lt2');
assert.equal(first.colorMaps.get(1026), first.colorMaps.get(1027));
// All role names are valid but two point to the same colour. There is no invertible
// assignment in that case. A previous document must not supply the missing value.
const ambiguous = Buffer.from(bytes);
ambiguous.write('bg1="lt1"', offset, 'ascii');
const second = await convert(ambiguous, 'ppt');
assert.equal(second.kind, 'pptx');
assert.equal(second.colorMaps, undefined);
assert.equal((await convert(first.bytes, 'ppt')).colorMaps, undefined);
const show = await convert(original, 'pps');
assert.equal(show.colorMaps?.get(1026)?.join(), 'dk1,lt1,dk2,lt2');
assert.notEqual(first.colorMaps, show.colorMaps);
console.log('Synthetic PPT, PPS, ambiguous master and OOXML passthrough passed outside a worker.');
