// Inspect the locked test set and its independent references. Do not import the viewer or a browser.
import assert from 'node:assert/strict';
import { checkedInputs } from './cache.mjs';
import { candidates, catalogs, digest, json, lock, occupied, plan, restricted, accessDenied } from './paths.mjs';

const { files, lockDigest, manifest, inputSize } = checkedInputs();
const frozen = json(lock);
assert.equal(frozen.source, plan);
assert.equal(frozen.files.length, candidates.length);
const initial = json(new URL('classroom.json', import.meta.url));
assert.deepEqual(candidates.slice(0, initial.candidates.length), initial.candidates);
for (const [id, link] of Object.entries(initial.catalogs)) assert.equal(catalogs[id], link);
const prior = ['public/files', 'field/files', 'external/files', 'external/teaching', 'paired/files', 'blind/files', 'validation/files']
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
// Independent recheck of the predeclared near-duplicate rule. No comparison uses viewer output.
const retained = new Set();
for (const [index, row] of frozen.files.entries()) {
  const original = candidates[index];
  assert.equal(row.name, original.name);
  assert.equal(row.catalog, original.catalog);
  assert.match(row.status, /^[a-z0-9-]+$/);
  assert(!['accepted', 'screen', 'pending'].includes(row.status));
  if (Object.hasOwn(restricted, original.catalog) || accessDenied.includes(row.name)) {
    assert.equal(row.status, restricted[original.catalog] ?? 'office-http-401');
    assert(!row.office && !row.pdf);
  }
  if (row.status === 'selected') retained.add(row.name);
  if (row.status === 'template-duplicate') {
    const { name, mode, common, total } = row.template;
    assert(retained.has(name) && ['literal', 'numbers'].includes(mode));
    assert(Number.isInteger(common) && Number.isInteger(total) && total > 0 && common <= total && common * 10 >= total * 9);
  } else assert.equal(row.template, undefined);
}
function nearestPair(fold) {
  const grams = JSON.parse(manifest).map(item => {
    let cleaned = item.pages.map(p => p.text).join('\n').normalize('NFKC').toLowerCase().replace(/[^\p{L}\p{N}]/gu, '');
    if (fold) cleaned = cleaned.replace(/\p{Nd}+/gu, '0');
    const characters = [...cleaned], counts = new Map();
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
      const total = Math.max(1, left.size, right.size);
      assert(shared * 10 < total * 9, 'Near duplicate ' + left.name + ' and ' + right.name);
      const fraction = shared / total;
      if (fraction > nearest.fraction) nearest = { fraction, names: [left.name, right.name] };
    }
  }
  return nearest;
}
const nearest = { literal: nearestPair(false), numbers: nearestPair(true) };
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
  nearest: JSON.stringify(nearest), storage: occupied(), inputSize, source: plan, lock: lockDigest, manifest: digest(manifest)
});
