#!/usr/bin/env node
// Aggregate separate, immutable local test runs. No document text or local paths are exported.
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const artifacts = resolve(here, '../artifacts');
const read = path => readFileSync(path, 'utf8');
const json = path => JSON.parse(read(path));
const digest = value => createHash('sha256').update(value).digest('hex');
const hashFile = path => digest(readFileSync(path));
const sources = new Map([
  ['office', [20, 20, 20, 20, 1, 1]],
  ['office-holdout', [16, 16, 16, 16, 0, 0]],
  ['office-public', [6, 6, 6, 6, 0, 0]],
  ['office-field', [16, 16, 16, 16, 0, 0]],
  ['office-external', [15, 15, 16, 11, 0, 0]],
  ['office-teaching', [0, 9, 0, 6, 0, 0]]
]);
const formats = ['doc', 'docx', 'ppt', 'pptx', 'pps', 'ppsx'];
const dir = name => resolve(artifacts, 'current-' + name);
const pathFor = (name, file) => resolve(dir(name), file);
const extension = row => row.name.split('.').at(-1).toLowerCase();
const hasLayout = name => name === 'office' || name === 'office-holdout';

export function rendererDigest() {
  const contract = resolve(here, '../shared/courseware/contract.json');
  const assets = resolve(here, '../harmony/entry/src/main/resources/rawfile/courseware');
  const resources = Object.values(json(contract).resources).flat().sort();
  const checks = ['office-browser-cases.js', 'courseware-browser-cases.js', 'office-windows-ink.mjs'];
  return digest(JSON.stringify([hashFile(contract), ...resources.map(file => hashFile(resolve(assets, file))),
    ...checks.map(file => hashFile(resolve(here, file)))]));
}

function inputs(name, rows, seen) {
  assert(sources.has(name));
  const layout = hasLayout(name);
  const ref = pathFor(name, layout ? 'manifest.json' : 'reference.tsv');
  const hashes = [hashFile(ref)];
  const cases = layout ? json(ref) : read(ref).split(/\r?\n/).filter(Boolean).map(line => {
    const [name, hash, ...pages] = line.split('\t');
    return { name, hash, pages };
  });
  assert.equal(rows.length, cases.length, 'Missing documents for ' + name);
  for (const [i, row] of rows.entries()) {
    const expected = cases[i];
    assert.equal(row.name, expected.name, 'Document order for ' + name);
    if (row.opened) {
      assert.equal(row.expected, !layout && extension(row).startsWith('doc') ? null : expected.pages.length, row.name);
    }
    if (name === 'office-external' || name === 'office-teaching') assert.equal(row.derived, name === 'office-teaching');
    assert(row.name && !/[\\/:*\x00-\x1f]/.test(row.name) && formats.includes(extension(row)));
    const hash = hashFile(pathFor(name, row.name));
    if (!layout) assert.equal(hash, expected.hash, row.name);
    assert(!seen.has(hash), 'Duplicate document in ' + name + ': ' + row.name);
    seen.add(hash);
    hashes.push(hash);
    if (hasLayout(name)) {
      for (const [page, item] of expected.pages.entries()) {
        assert.equal(item.image, row.name + '-' + page + '.png');
        hashes.push(hashFile(pathFor(name, item.image)));
      }
    }
  }
  return digest(JSON.stringify(hashes));
}

function images(name, rows) {
  // A filtered --kind run also refreshes JPEGs. Detect out-of-date screenshots before reporting metrics.
  return digest(JSON.stringify(rows.flatMap(row =>
    row.pages.map((_, index) => hashFile(pathFor(name, row.name + '-' + index + '.jpg'))))));
}

export function recordOfficeRun(name, renderer, browser) {
  if (!sources.has(name)) return;
  assert.equal(renderer, rendererDigest(), 'Renderer changed during the benchmark');
  const path = pathFor(name, 'browser-report.json');
  const rows = json(path);
  const meta = { renderer, browser, report: hashFile(path), inputs: inputs(name, rows, new Set()) };
  if (hasLayout(name)) meta.images = images(name, rows);
  writeFileSync(pathFor(name, 'browser-run.json'), JSON.stringify(meta, null, 2) + '\n');
}

function stats(numbers) {
  if (!numbers.length) return null;
  assert(numbers.every(num => Number.isFinite(num) && num >= 0 && num <= 1.0000001));
  numbers.sort((a, b) => a - b);
  const at = q => numbers[Math.floor((numbers.length - 1) * q)];
  return { count: numbers.length, min: at(0), p10: at(0.1), median: at(0.5),
    mean: numbers.reduce((sum, value) => sum + value, 0) / numbers.length };
}

export function summarizeOffice(rows) {
  const pages = rows.flatMap(row => row.pages);
  const texts = rows.filter(row => row.hasText);
  const count = key => rows.filter(row => row[key] === true).length;
  const textMetric = row => row.textRecall ?? Math.min(...row.pages.map(p => p.textRecall));
  return { documents: rows.length, opened: count('opened'), pages: pages.length, passed: count('passed'),
    exactPageCountChecked: rows.filter(row => Number.isInteger(row.expected)).length,
    annotations: count('annotations'), windowsInk: count('windowsInk'),
    windowsInkPages: rows.reduce((sum, row) => sum + (row.windowsInk ? row.received : 0), 0),
    textChecked: texts.length, textPassed: texts.filter(row => row.contents).length,
    acceptanceRecall: stats(texts.map(textMetric)),
    documentRecall: stats(texts.map(row => row.documentRecall)),
    documentPrecision: stats(texts.map(row => row.documentPrecision)),
    layoutAbove90: pages.filter(page => page.layout >= 0.90).length,
    layoutF1: stats(pages.filter(page => 'layout' in page).map(page => page.layout)) };
}

function collect(requireWindows, includeExternal) {
  const output = { renderer: rendererDigest(), sources: {}, formats: {} };
  const all = [], synthetic = [], original = [], seen = new Set();
  output.failures = [];
  for (const [name, target] of sources) {
    if (!includeExternal && ['office-external', 'office-teaching'].includes(name)) continue;
    const path = pathFor(name, 'browser-report.json');
    const rows = json(path);
    const meta = json(pathFor(name, 'browser-run.json'));
    assert.equal(meta.renderer, output.renderer, 'Rerun with current assets: --' + name);
    assert.equal(meta.report, hashFile(path), 'Changed report for ' + name);
    assert.deepEqual(formats.map(type => rows.filter(r => extension(r) === type).length), target, 'Missing cases in ' + name);
    assert.equal(meta.inputs, inputs(name, rows, seen), 'Changed inputs for ' + name);
    if (hasLayout(name)) assert.equal(meta.images, images(name, rows), 'Rerun with current page images: --' + name);
    for (const row of rows) {
      if (row.passed !== true) output.failures.push({ set: name, file: row.name });
      assert(!requireWindows || row.windowsInk === true, 'Missing Windows check for ' + row.name);
      if (row.passed !== true) continue;
      assert(row.opened && row.pageCount && row.contents && row.annotations && row.received > 0 &&
        row.received === row.pages.length && (row.expected === null || row.expected === row.received), row.name);
      assert(row.pages.every(page => page.width > 0 && page.height > 0), row.name);
      if (hasLayout(name)) {
        assert(row.layout && row.pages.every(p => p.layout >= .65 && p.aspectError <= .05 && p.textRecall >= .90), row.name);
      } else {
        assert(row.visible && row.textRecall >= .90 && row.pages.some(p => p.printed > 0) &&
          row.pages.every(p => !p.nonEmpty || p.printed > 0), row.name);
      }
    }
    for (const type of formats) {
      const matched = rows.filter(row => extension(row) === type);
      assert(matched.filter(row => row.passed === true).length >= matched.length * .90, name + ' ' + type);
    }
    output.sources[name] = { ...meta, ...summarizeOffice(rows) };
    // Never add sanitized variants of teaching material to the independent originals.
    if (name !== 'office-teaching') {
      all.push(...rows);
      (hasLayout(name) ? synthetic : original).push(...rows);
    }
  }
  for (const type of formats) output.formats[type] = summarizeOffice(all.filter(row => extension(row) === type));
  output.synthetic = summarizeOffice(synthetic);
  output.publicOriginals = summarizeOffice(original);
  output.overall = summarizeOffice(all);
  return output;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const report = collect(process.argv.includes('--windows-ink'), process.argv.includes('--external'));
  const bySet = { ...report.sources, ...report.formats,
    synthetic: report.synthetic, 'public-originals': report.publicOriginals, 'combined-excl-teaching': report.overall };
  console.table(Object.entries(bySet).map(([set, r]) => ({ set, documents: r.documents, pages: r.pages, passed: r.passed,
    text: r.textPassed + '/' + r.textChecked, minRecall: r.acceptanceRecall?.min.toFixed(3),
    medianF1: r.layoutF1?.median.toFixed(3), windowsInk: r.windowsInkPages })));
  writeFileSync(resolve(artifacts, 'current-office-results.json'), JSON.stringify(report, null, 2) + '\n');
}
