import assert from 'node:assert/strict';
import { existsSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import { rendererDigest } from '../check-mobile-office-results.mjs';
import { local, selected, sha256, teachingInputs } from './prepare.mjs';

const scripts = {
  Latin: /\p{Script=Latin}/u, Han: /\p{Script=Han}/u,
  Kana: /[\p{Script=Hiragana}\p{Script=Katakana}]/u, Arabic: /\p{Script=Arabic}/u,
  Cyrillic: /\p{Script=Cyrillic}/u, Hangul: /\p{Script=Hangul}/u, Hebrew: /\p{Script=Hebrew}/u
};

function corpus(files, derived) {
  const pathFor = name => local(name, derived);
  const renderer = rendererDigest();
  const references = readFileSync(pathFor('reference.tsv'));
  const lines = references.toString('utf8').split(/\r?\n/).filter(Boolean);
  assert(files.length && lines.length === files.length);
  const content = new Map();
  const cases = files.map((entry, i) => {
    const [name, hash, ...parts] = lines[i].split('\t');
    assert(name === entry.name && hash === entry.sha256 && parts.length && parts.length <= 40);
    const path = pathFor(name);
    assert.equal(statSync(path).size, entry.size);
    const bytes = readFileSync(path);
    assert.equal(sha256(bytes), hash, name);
    assert(!content.has(name));
    content.set(name, bytes);
    return { name, public: true, field: true,
      pages: parts.map(base64 => ({ text: Buffer.from(base64, 'base64').toString('utf8') })) };
  });
  function serve(req, res, name) {
    const manifest = name === 'manifest.json';
    if (req.method !== 'GET' || (!manifest && !content.has(name))) return res.writeHead(404).end();
    if (!manifest) console.log('Opening', files.findIndex(f => f.name === name) + 1, '/', files.length, name);
    const mime = manifest ? 'application/json' : 'application/octet-stream';
    res.writeHead(200, { 'Cache-Control': 'no-store', 'Content-Type': mime }).end(manifest ? JSON.stringify(cases) : content.get(name));
  }
  function summarize(rows) {
    assert(rows.length === files.length && rows.every((row, i) => row.name === files[i].name));
    for (const [i, row] of rows.entries()) {
      row.source = files[i].source;
      row.derived = derived;
      row.referenceChars = cases[i].pages.map(page =>
        page.text.normalize('NFKC').replace(/[^\p{L}\p{N}]/gu, '').length);
      const text = cases[i].pages.map(p => p.text).join(' ');
      row.scripts = Object.keys(scripts).filter(id => scripts[id].test(text));
    }
    const first = pathFor('browser-first.json');
    // Retain the unmodified first result even for a failed run, with the tested assets and document hashes.
    if (!existsSync(first)) writeFileSync(first, JSON.stringify({
      renderer, references: sha256(references),
      inputs: files.map(entry => entry.sha256), rows
    }, null, 2) + '\n', { flag: 'wx' });
    writeFileSync(pathFor('browser-report.json'), JSON.stringify(rows, null, 2) + '\n');
    const formats = derived ? ['docx', 'pptx'] : ['doc', 'docx', 'ppt', 'pptx'];
    const table = formats.map(type => {
      const list = rows.filter(r => r.name.endsWith('.' + type));
      const count = key => list.filter(r => r[key] === true).length;
      const withText = list.filter(r => r.referenceChars.some(x => x > 0));
      return { type, files: list.length, opened: count('opened'), pages: list.reduce((n, r) => n + r.pages.length, 0),
        textRefs: withText.length, matched: withText.filter(r => r.contents).length,
        countOk: type.startsWith('doc') ? null : count('pageCount'), visible: count('visible'),
        ink: count('annotations'), windows: count('windowsInk'), passed: count('passed') };
    });
    console.table(table);
    for (const row of rows.filter(r => !r.passed)) {
      console.warn('FAIL', row.name, row.error ?? JSON.stringify({
        slides: row.expected, found: row.received, textRecall: row.textRecall, visible: row.visible,
        ink: row.annotations, windows: row.windowsInk
      }));
    }
    assert.equal(sha256(readFileSync(pathFor('reference.tsv'))), sha256(references), 'Reference changed during the test');
    assert.equal(rendererDigest(), renderer, 'Renderer changed during the test');
    assert(table.every(r => r.files > 0 && r.passed / r.files >= 0.90), 'External reading check failed');
  }
  return { serve, summarize };
}

export function externalCases() {
  return corpus(selected(), false);
}

export function teachingCases() {
  const data = JSON.parse(readFileSync(new URL('teaching.json', import.meta.url), 'utf8'));
  const inputs = teachingInputs();
  assert.equal(data.files.length, inputs.length);
  for (const [i, row] of data.files.entries()) {
    const original = inputs[i];
    assert(row.input === original.name && row.inputHash === original.sha256 && row.source === original.source);
    if (row.status === 'selected') {
      assert(row.name === 'teaching-' + row.input && row.links > 0 && row.size <= 2_000_000);
    }
  }
  const files = data.files.filter(entry => entry.status === 'selected');
  assert.equal(new Set(files.map(f => f.sha256)).size, files.length);
  return corpus(files, true);
}
