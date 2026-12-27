// Fixture contents and reference text stay under ignored artifacts. The verifier is offline by default.
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, realpathSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import assert from 'node:assert/strict';

const manifest = JSON.parse(readFileSync(new URL('files.json', import.meta.url), 'utf8'));
const version = manifest.revision;
const folder = resolve(fileURLToPath(new URL('../../artifacts/current-office-public', import.meta.url)));
const digest = data => createHash('sha256').update(data).digest('hex');
const entries = manifest.files.map(({path, sha256}) => {
  assert(/^(document|slideshow)\/[\w -]+\.(docx?|pptx?)$/.test(path) && /^[a-f0-9]{64}$/.test(sha256));
  return { path, sha256, name: path.split('/')[1].replaceAll(' ', '_') };
});
assert(/^[a-f0-9]{40}$/.test(version) && new Set(entries.map(e => e.name)).size === 24);

function local(name) {
  const target = join(folder, name);
  assert.equal(realpathSync(folder), folder);
  if (existsSync(target)) assert.equal(realpathSync(target), target);
  return target;
}

function content(entry) {
  const bytes = readFileSync(local(entry.name));
  assert.equal(digest(bytes), entry.sha256, 'Sample changed: ' + entry.name);
  return bytes;
}

async function prepare(download) {
  mkdirSync(folder, { recursive: true });
  for (const entry of entries) {
    if (!existsSync(local(entry.name)) && download) {
      const url = 'https://raw.githubusercontent.com/apache/poi/' + version + '/test-data/' + encodeURI(entry.path);
      const response = await fetch(url, { redirect: 'error', signal: AbortSignal.timeout(60000) });
      assert(response.ok, 'Download failed: ' + entry.name);
      const chunks = [];
      let length = 0;
      for await (const chunk of response.body) {
        length += chunk.length;
        assert(length <= 2_000_000, 'Unexpected sample size');
        chunks.push(chunk);
      }
      const bytes = Buffer.concat(chunks);
      assert.equal(digest(bytes), entry.sha256, 'Sample checksum mismatch: ' + entry.name);
      writeFileSync(local(entry.name), bytes, {flag: 'wx'});
    }
    content(entry);
  }
  writeFileSync(local('verified.tsv'), entries.map(e => e.name + '\t' + e.sha256).join('\n') + '\n');
  console.log('Verified ' + entries.length + ' Apache POI examples at ' + version);
}

export function publicCases() {
  const lines = readFileSync(local('reference.tsv'), 'utf8').split(/\r?\n/).filter(Boolean);
  assert.equal(lines.length, entries.length);
  const cases = entries.map((entry, i) => {
    const [name, hash, ...parts] = lines[i].split('\t');
    assert(name === entry.name && hash === entry.sha256 && parts.length > 0 && parts.length <= 100);
    content(entry);
    return { name, public: true, pages: parts.map(base64 => ({ text: Buffer.from(base64, 'base64').toString('utf8') })) };
  });
  function serve(req, res, name) {
    const entry = entries.find(e => e.name === name);
    if (req.method !== 'GET' || (!entry && name !== 'manifest.json')) return res.writeHead(404).end();
    const mime = entry ? 'application/octet-stream' : 'application/json';
    res.writeHead(200, { 'Cache-Control': 'no-store', 'Content-Type': mime }).end(entry ? content(entry) : JSON.stringify(cases));
  }
  function summarize(rows) {
    assert(rows.length === entries.length && rows.every((row, i) => row.name === entries[i].name));
    writeFileSync(local('browser-report.json'), JSON.stringify(rows, null, 2) + '\n');
    const formats = ['doc', 'docx', 'ppt', 'pptx'].map(type => {
      const list = rows.filter(r => r.name.endsWith('.' + type));
      const count = key => list.filter(row => row[key] === true).length;
      return { type, files: list.length, opened: count('opened'), content: count('contents'), images: count('visible'),
        ink: count('annotations'), passed: count('passed') };
    });
    console.table(formats);
    for (const row of rows.filter(row => !row.passed)) {
      console.warn('FAIL', row.name, row.error ?? JSON.stringify({
        slides: row.expected, found: row.received, textRecall: row.textRecall, visible: row.visible, ink: row.annotations
      }));
    }
    assert(formats.every(row => row.files === 6 && row.passed / row.files >= 0.9), 'Public reading check failed');
  }
  return {serve, summarize};
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  await prepare(process.argv.includes('--fetch'));
}
