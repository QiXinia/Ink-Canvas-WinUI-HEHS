#!/usr/bin/env node
import assert from 'node:assert/strict';
import { mkdirSync, realpathSync, renameSync, writeFileSync } from 'node:fs';
import { randomUUID } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { join } from 'node:path';
import contract from '../../shared/courseware/contract.json' with { type: 'json' };
import { launch } from '../office-bridge/host.mjs';
import { startImages } from './images.mjs';
import { calls, context, ensureClosed, intercept } from './kits.mjs';
import { loadProduction, sourceDigest } from './load.mjs';
import { recovery, stripInk } from './recovery.mjs';

const suite = process.argv[2] ?? 'smoke';
assert.ok(['smoke', 'full'].includes(suite) && process.argv.length <= 3, 'Expected smoke or full');
const expected = suite === 'smoke' ? [8, 18] : [146, 194];
const output = join(realpathSync(fileURLToPath(new URL('../../', import.meta.url))),
  'artifacts', 'current-harmony-office-bridge', suite);
mkdirSync(output, { recursive: true });
assert.equal(realpathSync(output), output);
function record(name, body) {
  const file = join(output, randomUUID() + '.tmp');
  writeFileSync(file, body, { flag: 'wx' });
  renameSync(file, join(output, name));
}
record('report.json', '{"complete":false}\n');
const production = await loadProduction();
const source = new production.OfficePageSource();
const resources = intercept(production.officeRendererResource, production.OFFICE_RENDERER_URL);
const adapter = sourceDigest();
const tests = await startImages(suite);
const cases = [];
let host;
try {
  assert.equal(tests.rows.length, expected[0]);
  assert.equal(tests.rows.reduce((sum, row) => sum + row.pages.length, 0), expected[1]);
  host = await launch(resources);
  const ctx = context(host, tests);
  for (const [index, item] of tests.rows.entries()) {
    const start = Date.now();
    const result = await production.runCase(ctx, source, item, index, '1');
    // runCase names its live-renderer check arkWeb on devices. This run uses Edge.
    const { arkWeb: bridgeReady, type, ...row } = result;
    row.legacy = /\.(doc|ppt|pps)$/.test(row.name);
    await stripInk(source, row);
    if (row.passed) await recovery(ctx, source, item, row);
    row.elapsedMs = Date.now() - start;
    cases.push({ ...row, bridgeReady });
    if (!row.passed || (index + 1) % 10 === 0 || suite === 'smoke')
      console.log(index + 1, row.name, row.stage, row.passed ? 'PASS' : 'FAIL');
    ensureClosed();
  }
} finally {
  try { await host?.close(); } finally { await tests.close(); }
}
assert.equal(sourceDigest(), adapter, 'ArkTS inputs changed during run');

const formats = {};
for (const row of cases) {
  const extension = row.name.split('.').at(-1);
  const stat = formats[extension] ??= { documents: 0, passed: 0, pages: 0 };
  stat.documents++;
  if (row.passed) stat.passed++;
  stat.pages += row.pages.length;
}
const pages = cases.flatMap(row => row.pages);
const min = Object.fromEntries(['textRecall', 'layout', 'colorOverlap', 'pdfLayout'].map(key =>
  [key, pages.length ? Math.min(...pages.map(page => page[key])) : null]));
const report = {
  platform: 'harmony', suite, complete: true, engine: 'Node ArkTS + desktop Edge + memory Kit adapters + Pillow + PyMuPDF',
  deviceTest: 'not-run', browser: host.browser, digest: host.digest, adapter, fixtureDigest: tests.info.digest,
  pillow: tests.info.pillow, pymupdf: tests.info.pymupdf, assets: Object.values(contract.resources).flat().length,
  documents: cases.length, passed: cases.filter(row => row.passed).length, pages: pages.length,
  recovered: cases.filter(row => row.recovered).length, edited: cases.filter(row => row.edited).length,
  cleaned: cases.filter(row => row.cleaned).length, failures: cases.filter(row => !row.passed).map(row => row.name),
  attachments: cases.filter(row => row.attachment).length, fingerprints: cases.filter(row => row.fingerprints).length,
  annotatedPages: cases.reduce((sum, row) => sum + row.inkPages, 0), formats, min, calls
};
record('cases.jsonl', cases.map(row => JSON.stringify(row)).join('\n') + '\n');
record('report.json', JSON.stringify(report, null, 2) + '\n');
console.log(report);
assert.equal(report.passed, expected[0], 'Document failure');
assert.equal(report.pages, expected[1], 'Incomplete page metrics');
assert.equal(report.annotatedPages, expected[1], 'Incomplete PDF ink');
assert.equal(report.cleaned, expected[0], 'Incomplete stamp removal');
assert.equal(report.recovered, suite === 'smoke' ? 4 : 6);
assert.equal(report.attachments, report.recovered);
assert.equal(report.edited, 2);
assert.equal(report.fingerprints, report.recovered - report.edited);
