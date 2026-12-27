// Audit the independent Office/PDF pairs together without changing any first-run scores.
// node tools/check-office-published.mjs
import assert from 'node:assert/strict';
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { rendererDigest } from './check-mobile-office-results.mjs';

assert.equal(process.argv.length, 2, 'This check takes no arguments and cannot freeze a baseline');
const suites = ['paired', 'blind', 'validation'];
if (existsSync(new URL('./office-classroom/baseline.json', import.meta.url))) suites.push('classroom');
const renderer = rendererDigest(), records = [], evidence = {};
const files = new Set(), refs = new Set();
const formats = ['doc', 'docx', 'ppt', 'pptx'];
for (const suite of suites) {
  const base = new URL('./office-' + suite + '/', import.meta.url);
  // Verify every input, page raster, reference and report with its own adapter.
  await import(new URL('report.mjs', base));
  const { local, json, digest, pins } = await import(new URL('paths.mjs', base));
  const baseline = json(new URL('baseline.json', base));
  const current = json(local('summary.json'));
  const run = json(local('browser-report.json'));
  assert.equal(run.renderer, renderer);
  assert.equal(current.renderer, renderer);
  assert.equal(current.report, digest(readFileSync(local('browser-report.json'))));
  assert.equal(current.references, baseline.references);
  assert.equal(current.lock, baseline.lock);
  if (existsSync(local('browser-first.json'))) {
    assert.equal(baseline.report, digest(readFileSync(local('browser-first.json'))));
  }
  assert.deepEqual(current.documents.map(d => [d.name, d.expected]), baseline.documents.map(d => [d.name, d.expected]));
  evidence[suite] = { firstEngine: baseline.renderer, firstReport: baseline.report, references: current.references,
    report: current.report, browser: current.browser };
  const selected = pins();
  assert.equal(selected.length, run.rows.length);
  for (const [index, row] of run.rows.entries()) {
    const entry = selected[index], extension = row.name.split('.').at(-1);
    assert.equal(entry.name, row.name);
    assert(formats.includes(extension) && row.expected === entry.count && entry.count > 0);
    assert.match(entry.office.sha256, /^[0-9a-f]{64}$/);
    assert.match(entry.reference, /^[0-9a-f]{64}$/);
    assert(!files.has(entry.office.sha256) && !refs.has(entry.reference), 'Repeated document or reference: ' + row.name);
    files.add(entry.office.sha256);
    refs.add(entry.reference);
    const ink = row.annotations === true && row.windowsInk === true;
    const matches = row.pages.filter(p => p.textRecall >= .90 && p.layout >= .65 && p.aspectError <= .05).length;
    if (row.passed) {
      assert(row.opened && row.pageCount && row.received === entry.count && matches === entry.count && ink);
    }
    records.push({ suite, extension, row, first: baseline.documents[index], ink, matches });
  }
}

function analyze(rows) {
  const count = test => rows.filter(test).length;
  const total = number => rows.reduce((sum, r) => sum + number(r), 0);
  const pages = rows.flatMap(r => r.row.pages);
  const min = key => pages.length ? Math.min(...pages.map(p => p[key])) : null;
  const pass = count(r => r.row.passed);
  return {
    files: rows.length, opened: count(r => r.row.opened), first: count(r => r.first.passed), pass,
    expected: total(r => r.row.expected), actual: total(r => r.row.received ?? 0), compared: pages.length,
    matches: total(r => r.matches), ink: total(r => r.ink ? r.row.received : 0),
    exactCount: count(r => r.row.received === r.row.expected),
    text90: pages.filter(p => p.textRecall >= .90).length,
    layout65: pages.filter(p => p.layout >= .65 && p.aspectError <= .05).length,
    layout90: pages.filter(p => p.layout >= .90 && p.aspectError <= .05).length,
    minRecall: min('textRecall'), minLayout: min('layout'),
    // Diagnostic only. Neither metric replaces the pre-registered whole-document threshold.
    precision90: count(r => r.row.documentPrecision >= .90),
    strictLayout: count(r => r.row.passed && r.row.pages.every(p => p.layout >= .90)),
    atLeast90: rows.length > 0 && pass * 10 >= rows.length * 9
  };
}
const groups = {};
for (const suite of [...suites, 'combined']) {
  const members = suite === 'combined' ? records : records.filter(r => r.suite === suite);
  const group = groups[suite] = {};
  for (const type of formats) group[type] = analyze(members.filter(r => r.extension === type));
  group.all = analyze(members);
}
const failures = records.filter(r => !r.row.passed).map(({ suite, row, first, ink }) => ({
  suite, name: row.name, passedInitially: first.passed, expected: row.expected, actual: row.received ?? 0,
  text: row.pages.flatMap((p, i) => p.textRecall < .90 ? [i + 1] : []),
  layout: row.pages.flatMap((p, i) => p.layout < .65 || p.aspectError > .05 ? [i + 1] : []), ink
}));
const output = { renderer, evidence, groups, failures };
writeFileSync(new URL('../artifacts/current-office-published.json', import.meta.url), JSON.stringify(output, null, 2) + '\n');
console.table(Object.entries(groups).flatMap(([suite, data]) =>
  Object.entries(data).map(([type, row]) => ({ suite, type, files: row.files, first: row.first, pass: row.pass,
    expected: row.expected, matches: row.matches, layout90: row.layout90, ink: row.ink, atLeast90: row.atLeast90 }))));
console.log('Below the original threshold:', failures.map(f => f.name));
if (suites.some(name => formats.some(type => !groups[name][type].atLeast90))) process.exitCode = 1;
