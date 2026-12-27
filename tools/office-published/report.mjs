// Keep the initial defect list even when later checks pass. No source document, excerpt or image is exported.
import assert from 'node:assert/strict';
import { readFileSync, writeFileSync } from 'node:fs';
import { rendererDigest } from '../check-mobile-office-results.mjs';
import { checkedInputs } from './cache.mjs';
import { digest, json } from './paths.mjs';

export function publishedReport(paths, freeze = process.argv.includes('--freeze')) {
  const { suite, local, baseline } = paths;
  const name = local(freeze ? 'browser-first.json' : 'browser-report.json');
  const run = json(name);
  const { files: source, manifest, lockDigest } = checkedInputs(paths);
  assert.equal(lockDigest, run.lock);
  assert.equal(digest(manifest), run.manifest);
  if (!freeze) assert.equal(rendererDigest(), run.renderer, 'Rerun --office-' + suite + ' with current assets');
  assert.deepEqual(run.rows.map(row => row.name), source.map(f => f.name));
  assert.equal(run.verify, true, 'Include --windows-ink');
  const round = value => Number.isFinite(value) ? Number(value.toFixed(5)) : null;
  const documents = run.rows.map((r, i) => {
    assert(r.expected === source[i].count && r.pages.length <= r.expected);
    assert.equal(r.catalog, source[i].catalog);
    assert.equal(r.tier, source[i].tier);
    assert.equal(r.lang, source[i].lang);
    for (const [j, page] of r.pages.entries()) {
      if (!freeze) assert.equal(digest(readFileSync(local(r.name + '-' + j + '.jpg'))), page.jpeg);
      for (const key of ['textRecall', 'layout', 'aspectError']) assert(Number.isFinite(page[key]) && page[key] >= 0);
    }
    const failed = check => r.pages.flatMap((p, index) => check(p) ? [index + 1] : []);
    const text = failed(p => p.textRecall < .90);
    const layout = failed(p => p.layout < .65 || p.aspectError > .05);
    if (r.passed) assert(r.expected === r.received && r.pages.length === r.expected && !text.length && !layout.length &&
      r.contents && r.opened && r.annotations && r.windowsInk, r.name);
    return {
      name: r.name, catalog: r.catalog, tier: r.tier, lang: r.lang, expected: r.expected, actual: r.received ?? 0, compared: r.pages.length,
      recall: round(r.documentRecall), precision: round(r.documentPrecision),
      text, layout, passed: r.passed, ink: !!(r.annotations && r.windowsInk)
    };
  });
  const formats = ['doc', 'docx', 'ppt', 'pptx'].map(type => {
    const family = documents.filter(r => r.name.endsWith('.' + type));
    const passed = family.filter(r => r.passed).length;
    assert(family.length > 0);
    return { type, files: family.length, passed, required: Math.ceil(family.length * .90),
      passRate: round(passed / family.length), met: passed * 10 >= family.length * 9 };
  });
  const clean = { formats, renderer: run.renderer, lock: run.lock, references: run.manifest, browser: run.browser.match(/Edg\/[\d.]+/)?.[0],
    report: digest(readFileSync(name)), documents };
  const encoded = JSON.stringify(clean, null, 2) + '\n';
  if (freeze) writeFileSync(baseline, encoded, { flag: 'wx' });
  else writeFileSync(local('summary.json'), encoded);
  console.table(run.table);
  console.table(formats);
  const pages = run.rows.flatMap(r => r.pages);
  const sum = key => documents.reduce((total, r) => total + r[key], 0);
  console.log({
    passed: documents.filter(r => r.passed).length, documents: documents.length,
    expected: sum('expected'), compared: sum('compared'), actual: sum('actual'),
    pageMatches: pages.filter(p => p.textRecall >= .90 && p.layout >= .65 && p.aspectError <= .05).length,
    inkPages: documents.reduce((n, r) => n + (r.ink ? r.actual : 0), 0)
  });
}
