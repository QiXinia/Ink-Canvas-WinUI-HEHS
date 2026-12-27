// Review previously measured Word files. Do not persist the converted DOCX or its text.
import assert from 'node:assert/strict';
import { readFileSync, lstatSync, writeFileSync, mkdirSync, realpathSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { spawnSync } from 'node:child_process';
import { legacyConverter } from '../office-wasm-node.mjs';
const classroom = process.argv.includes('--classroom');
const suite = new URL(classroom ? '../office-classroom/' : './', import.meta.url);
const { checkedInputs } = await import(new URL('cache.mjs', suite));
const { digest, json } = await import(new URL('paths.mjs', suite));

const filters = process.argv.slice(2).filter(f => f !== '--classroom');
assert(filters.every(f => /^[a-z0-9-]{1,64}$/.test(f)), 'Supply filename prefixes without extensions');
const baseline = json(new URL('./baseline.json', suite));
const { files, manifest, inputs, lockDigest } = checkedInputs();
assert.equal(baseline.lock, lockDigest);
assert.equal(baseline.references, digest(manifest));
assert.deepEqual(baseline.documents.map(d => d.name), files.map(f => f.name));
const resources = resolve(import.meta.dirname, '../../harmony/entry/src/main/resources/rawfile/courseware');
const read = (name, mode) => readFileSync(join(resources, name), mode);
const convert = legacyConverter(read('x2t.wasm.gz'), read('x2t.js', 'utf8'), read('legacy-office.js', 'utf8'));
const out = resolve(import.meta.dirname, '../../artifacts', classroom ? 'current-classroom-metrics' : 'current-word-metrics');
mkdirSync(out, { recursive: true });
assert.equal(realpathSync(out), out);
const selection = files.filter(f => /^[a-z0-9-]+\.docx?$/.test(f.name) &&
  (!filters.length || filters.some(p => f.name.startsWith(p))));
assert(selection.length);
for (const { name } of selection) {
  let bytes = inputs.get(name);
  if (name.endsWith('.doc')) {
    const result = await convert(new Uint8Array(bytes), 'doc');
    assert.equal(result.kind, 'docx');
    bytes = Buffer.from(result.bytes);
  }
  const script = join(import.meta.dirname, 'word_metrics.py');
  const proc = spawnSync(process.platform === 'win32' ? 'python.exe' : 'python3', ['-B', '-X', 'utf8', script],
    { input: bytes, encoding: 'utf8', windowsHide: true, maxBuffer: 16 * 1024 * 1024, timeout: 30000 });
  assert.equal(proc.status, 0, 'Could not read Word structure for ' + name);
  const data = JSON.parse(proc.stdout);
  const path = join(out, name + '.json');
  const stat = lstatSync(path, { throwIfNoEntry: false });
  if (stat) assert(stat.isFile() && stat.nlink === 1 && realpathSync(path) === path);
  writeFileSync(path, JSON.stringify(data));
  console.log(name, data.paragraphs.length, 'paragraphs,', data.tables.length, 'tables,', data.sections.length, 'sections');
}
