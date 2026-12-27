// Inspect the locked test set and its independent references. Do not import the viewer or a browser.
import assert from 'node:assert/strict';
import { checkedInputs } from './cache.mjs';
import { candidates, catalogs, digest, json, lock, occupied, plan } from './paths.mjs';

const { files, lockDigest, manifest, inputSize } = checkedInputs();
const frozen = json(lock);
assert.equal(frozen.source, plan);
assert.equal(frozen.files.length, candidates.length);
const prior = ['public/files', 'field/files', 'external/files', 'external/teaching', 'paired/files', 'blind/files']
  .flatMap(key => {
    const archive = json(new URL('../office-' + key + '.json', import.meta.url));
    return archive.files ?? archive.decisions;
  });
const known = new Set(prior.flatMap(f =>
  [f.sha256, f.inputHash, f.office?.sha256, f.pdf?.sha256, f.poi, f.text, f.reference].filter(Boolean)));
for (const pin of files) {
  for (const hash of [pin.office.sha256, pin.pdf.sha256, pin.text, pin.poi, pin.reference]) {
    assert.match(hash, /^[a-f0-9]{64}$/);
    assert(!known.has(hash), 'Previously seen source or reference: ' + pin.name);
  }
}
for (const key of ['text', 'poi', 'reference']) {
  assert.equal(new Set(files.map(f => f[key])).size, files.length, 'Duplicate ' + key);
}
// Exact duplicates are forbidden above. Quantify residual template reuse without discarding any cases.
const grams = JSON.parse(manifest).map(item => {
  const characters = item.pages.map(p => p.text).join(' ').normalize('NFKC').toLowerCase().match(/[\p{L}\p{N}]/gu) ?? [];
  const counts = new Map();
  for (let i = 4; i < characters.length; i++) {
    const key = characters.slice(i - 4, i + 1).join('');
    counts.set(key, (counts.get(key) ?? 0) + 1);
  }
  return { name: item.name, size: Math.max(0, characters.length - 4), counts };
});
let nearest = { fraction: 0 };
for (const [i, left] of grams.entries()) {
  for (const right of grams.slice(i + 1)) {
    let shared = 0;
    for (const [gram, n] of left.counts) shared += Math.min(n, right.counts.get(gram) ?? 0);
    const fraction = shared / Math.max(1, left.size, right.size);
    if (fraction > nearest.fraction) nearest = { fraction, names: [left.name, right.name] };
  }
}
const count = (items, rule) => items.filter(rule).length;
const sum = rows => rows.reduce((n, f) => n + f.count, 0);
const table = ['doc', 'docx', 'ppt', 'pptx'].map(format => {
  const ofType = f => f.name.endsWith('.' + format);
  const selected = files.filter(ofType);
  const cases = count(candidates, ofType);
  return { format, cases, excluded: cases - selected.length, selected: selected.length, pages: sum(selected),
    passive: count(selected, f => f.tier === 'passive'), multiUp: count(selected, f => f.sheets),
    sites: new Set(selected.map(f => new URL(catalogs[f.catalog]).host)).size,
    required: Math.ceil(selected.length * 9 / 10) };
});
console.table(table);
const by = (records, key) => Object.fromEntries(Object.entries(Object.groupBy(records, key))
  .map(([name, rows]) => [name, rows.length]).sort(([a], [b]) => a.localeCompare(b)));
console.log({
  candidates: candidates.length, selected: files.length, pages: sum(files),
  languages: by(files, f => f.lang), reasons: by(frozen.files, f => f.status),
  nearest, storage: occupied(), inputSize, source: plan, lock: lockDigest, manifest: digest(manifest)
});
