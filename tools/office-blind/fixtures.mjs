// Blind evaluation only. Never mix these files with the development or generated suites.
import assert from 'node:assert/strict';
import { existsSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import { rendererDigest } from '../check-mobile-office-results.mjs';
import { digest, local, lock, pins } from './paths.mjs';

const formats = ['doc', 'docx', 'ppt', 'pptx'];
const all = (values, fn) => values.filter(fn).length;
function summarize(rows, verify) {
  return formats.map(type => {
    const files = rows.filter(r => r.name.endsWith('.' + type));
    const pages = files.flatMap(r => r.pages);
    const count = key => all(files, r => r[key] === true);
    return {
      type, files: files.length, opened: count('opened'), pageCount: count('pageCount'),
      expected: files.reduce((n, r) => n + r.expected, 0), actual: files.reduce((n, r) => n + (r.received ?? 0), 0),
      compared: pages.length, text90: all(pages, p => p.textRecall >= .90),
      layout65: all(pages, p => p.layout >= .65 && p.aspectError <= .05),
      layout90: all(pages, p => p.layout >= .90 && p.aspectError <= .05),
      ink: count('annotations'), windows: verify ? count('windowsInk') : null, passed: count('passed')
    };
  });
}

// Keep only measurements and fingerprints. In particular, parser errors may contain publisher text.
function measurements(source, keys) {
  const result = {};
  for (const key of keys) {
    const value = source[key];
    if (value === undefined || value === null) continue;
    assert(typeof value === 'boolean' || Number.isFinite(value), key);
    result[key] = value;
  }
  return result;
}

export function blindCases(verify = false) {
  const renderer = rendererDigest();
  const files = pins();
  const lockDigest = digest(readFileSync(lock));
  let inputSize = 0, outputSize = 0;
  const inputs = new Map(), outputs = new Set(['assistant.pptx']), received = new Map();
  const read = (name, limit, sha256) => {
    const path = local(name);
    assert(statSync(path).size <= limit, name);
    const data = readFileSync(path);
    assert((inputSize += data.length) <= 256 * 1024 * 1024);
    if (sha256) assert.equal(digest(data), sha256, name);
    return data;
  };
  const manifest = read('manifest.json', 4_000_000);
  const items = JSON.parse(manifest);
  assert.deepEqual(items.map(i => i.name), files.map(f => f.name));
  inputs.set('manifest.json', manifest);
  for (const [i, pin] of files.entries()) {
    const { name, office, pdf, count } = pin;
    const item = items[i];
    assert(/^[a-z0-9-]+\.(?:docx?|pptx?)$/.test(name) && count > 0 && count <= 40);
    assert(item.pages.length === count && !item.public && item.token?.length >= 2);
    // Real bytes only, including the passive-URL group. POI's stripped projection never reaches Edge.
    const actual = read(name, office.size, office.sha256);
    assert.equal(actual.length, office.size);
    inputs.set(name, actual);
    // Reference PDFs never go to the browser. They are only used by the offline reference step.
    read(name + '.pdf', pdf.size, pdf.sha256);
    const pieces = [item.token];
    for (const [p, page] of item.pages.entries()) {
      assert.equal(page.image, name + '-' + p + '.png');
      inputs.set(page.image, read(page.image, 1_000_000, page.sha256));
      outputs.add(name + '-' + p + '.jpg');
      pieces.push(page.aspect.toFixed(6) + ':' + page.sha256 + ':' + digest(page.text));
    }
    assert.equal(digest(pieces.join('\n')), pin.reference, name);
  }

  async function serve(req, res, name) {
    if (req.socket.remoteAddress !== '127.0.0.1') return res.writeHead(403).end();
    if (req.method === 'GET' && inputs.has(name)) {
      if (name.endsWith('.doc') || name.endsWith('.docx') || name.endsWith('.ppt') || name.endsWith('.pptx')) {
        console.log('Opening', name);
      }
      const type = name === 'manifest.json' ? 'application/json' :
        name.endsWith('.png') ? 'image/png' : 'application/octet-stream';
      return res.writeHead(200, { 'Content-Type': type, 'Cache-Control': 'no-store' }).end(inputs.get(name));
    }
    if (req.method !== 'POST' || !outputs.delete(name)) return res.writeHead(404).end();
    const chunks = [];
    let size = 0;
    for await (const chunk of req) {
      assert((size += chunk.length) <= 8 * 1024 * 1024);
      assert((outputSize += chunk.length) <= 600 * 1024 * 1024);
      chunks.push(chunk);
    }
    const data = Buffer.concat(chunks);
    assert(data.length >= 64 && data.readUInt16BE() === (name.endsWith('.jpg') ? 0xffd8 : 0x504b));
    if (name.endsWith('.jpg')) {
      writeFileSync(local(name), data);
      received.set(name, digest(data));
    }
    return res.writeHead(204).end();
  }

  function report(results, browser) {
    assert.equal(digest(readFileSync(lock)), lockDigest, 'Selection changed during the blind test');
    const rows = results.map((result, i) => {
      const { catalog, tier } = files[i];
      const summary = measurements(result, ['expected', 'received', 'opened', 'pageCount', 'hasText',
        'documentRecall', 'documentPrecision', 'annotations', 'windowsInk', 'contents', 'layout', 'passed']);
      if (result.error) summary.error = 'error-' + digest(String(result.error)).slice(0, 16);
      const pages = result.pages.map(p => measurements(p, ['width', 'height', 'layout', 'aspectError',
        'recall', 'precision', 'textRecall', 'notes']));
      return { name: result.name, catalog, tier, ...summary, pages };
    });
    assert.deepEqual(rows.map(r => r.name), files.map(f => f.name));
    for (const [i, row] of rows.entries()) {
      assert.equal(row.expected, files[i].count);
      assert(row.pages.length <= row.expected);
      for (const [index, page] of row.pages.entries()) {
        for (const key of ['textRecall', 'layout', 'aspectError']) {
          assert(Number.isFinite(page[key]) && page[key] >= 0, key);
        }
        const name = row.name + '-' + index + '.jpg';
        assert(received.has(name) && digest(readFileSync(local(name))) === received.get(name));
        page.jpeg = received.get(name);
      }
      if (row.passed) assert(row.opened && row.expected === row.received && row.pages.length === row.expected &&
        row.contents && row.layout && row.annotations && (!verify || row.windowsInk) &&
        row.pages.every(p => p.textRecall >= .90 && p.layout >= .65 && p.aspectError <= .05));
    }
    assert.equal(rendererDigest(), renderer, 'Renderer changed during this run');
    const table = summarize(rows, verify);
    const tiers = Object.fromEntries(['static', 'passive'].map(tier =>
      [tier, summarize(rows.filter(r => r.tier === tier), verify).filter(row => row.files)]));
    const evidence = { browser, renderer, verify, lock: lockDigest,
      manifest: digest(manifest), table, tiers, rows };
    const encoded = JSON.stringify(evidence, null, 2) + '\n';
    const first = local('browser-first.json');
    if (!existsSync(first)) writeFileSync(first, encoded, { flag: 'wx' });
    writeFileSync(local('browser-report.json'), encoded);
    console.table(table);
    for (const r of rows.filter(row => !row.passed)) {
      const pages = condition => r.pages.flatMap((p, i) => condition(p) ? [i + 1] : []);
      console.warn('FAIL', r.name, r.error ?? JSON.stringify({
        pages: [r.received, r.expected], text: pages(p => p.textRecall < .90),
        layout: pages(p => p.layout < .65 || p.aspectError > .05), ink: r.annotations, windows: r.windowsInk
      }));
    }
    assert(table.every(t => t.files > 0 && t.passed / t.files >= .90), 'Blind reading check failed');
  }
  return { serve, summarize: report };
}
