#!/usr/bin/env node
// Compare the two local bridge runs only after each platform's own acceptance checks.
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { mkdirSync, readFileSync, realpathSync, renameSync, statSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { join } from 'node:path';
import contract from '../../shared/courseware/contract.json' with { type: 'json' };
import { rendererDigest } from '../check-mobile-office-results.mjs';
import { sourceDigest as androidDigest } from '../office-android-bridge/source.mjs';
import { loadProduction, sourceDigest } from '../office-harmony-bridge/load.mjs';

const suite = process.argv[2] ?? 'smoke';
assert.ok(['smoke', 'full'].includes(suite) && process.argv.length <= 3, 'Expected smoke or full');
const [documents, pages, recovered] = suite === 'smoke' ? [8, 18, 4] : [146, 194, 6];
const artifacts = join(realpathSync(fileURLToPath(new URL('../../', import.meta.url))), 'artifacts');
const output = join(artifacts, 'current-office-bridge');
mkdirSync(output, { recursive: true });
assert.equal(realpathSync(output), output);
function save(record) {
  const path = join(output, randomUUID() + '.tmp');
  writeFileSync(path, JSON.stringify(record, null, 2) + '\n', { flag: 'wx' });
  renameSync(path, join(output, suite + '.json'));
}
save({ complete: false });
const digest = rendererDigest();
const assets = Object.values(contract.resources).flat().length;

function results(platform) {
  const folder = join(artifacts, 'current-' + platform + '-office-bridge', suite);
  function read(name) {
    const file = join(folder, name);
    assert.equal(realpathSync(file), file);
    assert.ok(statSync(file).size < 1024 * 1024);
    return readFileSync(file, 'utf8');
  }
  const report = JSON.parse(read('report.json'));
  assert.ok(report.complete && report.platform === platform && report.suite === suite, platform + ' run incomplete');
  assert.equal(report.digest, digest);
  assert.equal(report.assets, assets);
  assert.match(report.fixtureDigest, /^[0-9a-f]{64}$/);
  assert.deepEqual(report.failures, []);
  assert.equal(report.documents, documents);
  assert.equal(report.passed, documents);
  assert.equal(report.pages, pages);
  assert.equal(report.annotatedPages, pages);
  assert.equal(report.calls.stripPdfInk, documents);
  assert.equal(report.calls.pdfInk, platform === 'harmony' ? 2 * documents : documents);
  assert.equal(report.recovered, recovered);
  assert.equal(report.edited, 2);
  const rows = read('cases.jsonl').trim().split(/\r?\n/).map(JSON.parse);
  assert.equal(rows.length, documents);
  assert.equal(new Set(rows.map(row => row.name)).size, documents);
  const formats = {};
  const minimum = {};
  for (const row of rows) {
    assert.match(row.name, /^(?:word-[a-z]+\.docx?|slides-[a-z]+\.(?:ppt|pps)x?)$/);
    assert.ok(row.stage === 'complete' && row.pages.length > 0 && row.pages.length === row.inkPages, row.name);
    const kind = row.name.split('.').at(-1);
    const group = formats[kind] ??= { documents: 0, passed: 0, pages: 0 };
    group.documents++;
    group.passed++;
    group.pages += row.pages.length;
    if (/^(?:word-mixed|slides-multipage)\./.test(row.name)) assert.equal(row.recovered, true, row.name);
    if (row.name.startsWith('word-mixed.')) assert.equal(row.edited, true, row.name);
    if (platform === 'harmony')
      assert.ok(row.passed && row.cleaned && row.search && row.returned && row.thumbnail && row.bridgeReady &&
        row.expected === row.received && row.received === row.pdfPages && row.pdfPages === row.inkPages, row.name);
    else assert.ok(row.complete && row.searchHits > 0, row.name);
    for (const page of row.pages) {
      assert.match(page.jpegSha256, /^[0-9a-f]{64}$/);
      assert.ok(page.printed > 0 && page.textRecall >= .9 && page.textRecall <= 1 && page.layout >= .65 &&
        page.aspectError >= 0 && page.aspectError <= .05 && page.colorOverlap >= .2 &&
        (platform === 'harmony' ? page.pdfLayout >= .6 : page.passed), row.name);
      for (const key of Object.keys(report.min)) minimum[key] = Math.min(minimum[key] ?? Infinity, page[key]);
    }
  }
  assert.deepEqual(minimum, report.min);
  assert.deepEqual(formats, report.formats);
  return { report, rows };
}

const android = results('android');
const harmony = results('harmony');
await loadProduction();
assert.equal(android.report.adapter, androidDigest(), 'Android adapter or sources changed');
assert.equal(harmony.report.adapter, sourceDigest(), 'Harmony adapter or sources changed');
assert.equal(harmony.report.browser, android.report.browser, 'Different Edge versions');
assert.equal(harmony.report.fixtureDigest, android.report.fixtureDigest, 'Different source documents');
assert.deepEqual(harmony.report.formats, android.report.formats);
let matching = 0, sameRecall = 0;
const maxSamplingDelta = { layout: 0, colorOverlap: 0 };
const differences = [];
for (const [index, document] of harmony.rows.entries()) {
  const peer = android.rows[index];
  assert.equal(document.name, peer.name);
  assert.equal(document.pages.length, peer.pages.length, document.name);
  for (const [page, a] of document.pages.entries()) {
    const b = peer.pages[page];
    const text = Math.abs(a.textRecall - b.textRecall) < 1e-9;
    if (text) sameRecall++;
    for (const key of Object.keys(maxSamplingDelta))
      maxSamplingDelta[key] = Math.max(maxSamplingDelta[key], Math.abs(a[key] - b[key]));
    const image = a.width === b.width && a.height === b.height && a.jpegSha256 === b.jpegSha256;
    if (image) matching++;
    if (!image || !text)
      differences.push({ name: document.name, page: page + 1, size: [a.width, a.height, b.width, b.height],
        sameJpeg: a.jpegSha256 === b.jpegSha256, sameTextRecall: text });
  }
}
assert.equal(harmony.rows.reduce((total, row) => total + row.pages.length, 0), pages);
save({
  complete: true, suite, deviceTest: 'not-run', browser: harmony.report.browser, digest, assets,
  adapters: { android: android.report.adapter, harmony: harmony.report.adapter },
  fixtureDigest: harmony.report.fixtureDigest, documents, pages, formats: harmony.report.formats,
  passed: !differences.length, sameDimensionsAndJpeg: matching, sameTextRecall: sameRecall, maxSamplingDelta, differences,
  recoveredPerPlatform: recovered, editedPerPlatform: 2,
  annotatedPagesPerPlatform: pages, cleanBackgroundsPerPlatform: pages,
  minimum: { android: android.report.min, harmony: harmony.report.min }
});
console.log(suite, documents, 'documents,', matching, '/', pages, 'matching page dimensions and exported JPEGs');
assert.equal(matching, pages, 'Review differences in the cross-platform report');
assert.equal(sameRecall, pages, 'Text recall differs across platforms');
