import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, realpathSync, statSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const catalog = fileURLToPath(new URL('files.json', import.meta.url));
const upstream = JSON.parse(readFileSync(new URL('../office-public/files.json', import.meta.url), 'utf8'));
const dir = fileURLToPath(new URL('../../artifacts/current-office-field', import.meta.url));
const revision = '6776fd3a34045d7cb1b2f9539b34ef9dccddbc59';
const formats = ['doc', 'docx', 'ppt', 'pptx'];
const target = 16;
const digest = bytes => createHash('sha256').update(bytes).digest('hex');
const sourcePath = /^(?:document\/[A-Za-z][A-Za-z0-9 _-]+\.docx?|slideshow\/[A-Za-z][A-Za-z0-9 _-]+\.pptx?)$/;
assert.equal(upstream.revision, revision);

// These rules are applied to GitHub metadata, before consulting the app or POI.
// Restrict this independent check to conventionally named, small feature examples.
const subject = /(head|foot|list|number|table|note|bookmark|field|fld|page|picture|image|shape|sample|capitalized|equation|style|column|section|mark|range|drawing|comment|testdocument|withgif|watermark|unicode|align|rtl|chartex|delins|bullets|png|master|coloured|datetime|background|next_test_ppt|text|chart|geometry|theme|layout|with_japanese|present1|testppt|artistic|copy-slide)/i;
const excluded = /(fuzz|bug|issue|incorrect|npe|miss?ing|empty|crypto|corrupt|macro|password|protect|crash|audio|sound|music|video|ole2|olework|embed|external|encrypt|err|problem|enforced|attach|badzip|overlap|tika|shorterthan|truncated|zero-length|outoforder|url|withlinks|hyperlink|security|ai[o0]ob|typezero|entrynol|keyframes)/i;

function reject(item) {
  const { path, type, size } = item;
  if (type !== 'file' || !/^test-data\/(?:document\/[^/]+\.docx?|slideshow\/[^/]+\.pptx?)$/i.test(path)) return 'wrong-format';
  const name = path.split('/')[2];
  if (upstream.files.some(f => f.path === path.slice(10))) return 'existing';
  if (excluded.test(name)) return 'excluded-class';
  if (!sourcePath.test(path.slice(10)) || !subject.test(name)) return 'scope';
  if (size > 2_000_000 || size < 4096) return 'size';
  return '';
}

function local(name) {
  const out = join(dir, name);
  assert(/^[\w.-]+$/.test(name) && !name.startsWith('.'));
  mkdirSync(dir, { recursive: true });
  assert.equal(realpathSync(dir), dir);
  if (existsSync(out)) assert.equal(realpathSync(out), out);
  return out;
}

async function bytesFrom(url, limit) {
  const response = await fetch(url, { redirect: 'error', signal: AbortSignal.timeout(30000) });
  assert(response.ok, 'Download status ' + response.status + ' at ' + url);
  const chunks = [];
  let received = 0;
  for await (const chunk of response.body) {
    received += chunk.length;
    assert(received <= limit);
    chunks.push(chunk);
  }
  return Buffer.concat(chunks);
}

function validate(entry) {
  assert(sourcePath.test(entry.path) && entry.name === entry.path.split('/')[1].replaceAll(' ', '_'));
  assert(!reject({ ...entry, type: 'file', path: 'test-data/' + entry.path }));
  assert(Number.isInteger(entry.size) && /^[a-f0-9]{40}$/.test(entry.blob));
}

async function download(entry, fetchMissing) {
  validate(entry);
  const path = local(entry.name);
  const cached = existsSync(path);
  if (!cached && !fetchMissing) throw Error('Run --fetch to obtain ' + entry.name);
  if (cached) assert.equal(statSync(path).size, entry.size);
  const data = cached ? readFileSync(path) : await bytesFrom(
    'https://raw.githubusercontent.com/apache/poi/' + revision + '/test-data/' + encodeURI(entry.path), entry.size);
  assert.equal(data.length, entry.size);
  // The blob identity in the pinned tree is separate from the local SHA-256 used on every run.
  assert.equal(createHash('sha1').update('blob ' + data.length + '\0').update(data).digest('hex'), entry.blob);
  const hash = digest(data);
  if (entry.sha256) assert.equal(entry.sha256, hash);
  if (!cached) writeFileSync(path, data, { flag: 'wx' });
  return { ...entry, sha256: hash };
}

async function survey(fromCache) {
  const rejected = {};
  const list = [];
  for (const directory of ['document', 'slideshow']) {
    const path = local(directory + '.json');
    const metadata = fromCache ? JSON.parse(readFileSync(path, 'utf8')) :
      JSON.parse(await bytesFrom('https://api.github.com/repos/apache/poi/contents/test-data/' + directory +
        '?ref=' + revision, 2_000_000));
    assert(metadata.length > 0 && metadata.length < 1000);
    if (!fromCache) writeFileSync(path, JSON.stringify(metadata.map(({ path, size, sha, type }) => ({ path, size, sha, type }))));
    for (const item of metadata) {
      const reason = reject(item);
      if (reason) { rejected[reason] = (rejected[reason] ?? 0) + 1; continue; }
      const path = item.path.slice(10), name = path.split('/')[1].replaceAll(' ', '_');
      list.push({ path, name, size: item.size, blob: item.sha });
    }
  }
  assert.equal(new Set(list.map(x => x.name.toLowerCase())).size, list.length);
  list.sort((a, b) => formats.indexOf(a.name.split('.').at(-1)) - formats.indexOf(b.name.split('.').at(-1)) ||
    (digest(a.path) < digest(b.path) ? -1 : 1));
  const planned = { revision, target, rejected, files: list };
  writeFileSync(local('planned.json'), JSON.stringify(planned, null, 2) + '\n');
  console.log('Plan frozen before retrieval:', list.length, rejected);
  const output = Array(list.length);
  let index = 0;
  await Promise.all(Array.from({ length: 3 }, async () => {
    while (index < list.length) {
      const i = index++;
      const record = await download(list[i], true);
      output[i] = record;
      if ((i + 1) % 16 === 0) console.log('Verified through index', i + 1);
    }
  }));
  writeFileSync(local('survey.json'), JSON.stringify({ ...planned, files: output }, null, 2) + '\n');
  stage(output);
}

function stage(records) {
  const rows = records.map(x => x.name + '\t' + x.sha256 + '\t' +
    (upstream.files.some(f => f.sha256 === x.sha256) ? 'existing-content' : 'screen'));
  writeFileSync(local('verified.tsv'), rows.join('\n') + '\n');
  console.log('Verified', rows.length, 'files at', revision);
}

function lock() {
  const survey = JSON.parse(readFileSync(local('survey.json'), 'utf8'));
  const lines = readFileSync(local('screening.tsv'), 'utf8').split(/\r?\n/).filter(Boolean);
  assert.equal(lines.length, survey.files.length);
  const selected = [], screenedOut = [], reserve = [];
  const count = Object.fromEntries(formats.map(type => [type, 0]));
  for (const [i, line] of lines.entries()) {
    const [name, hash, status] = line.split('\t');
    const entry = survey.files[i];
    assert.equal(entry.name, name);
    assert.equal(entry.sha256, hash);
    assert(/^[\w-]+$/.test(status));
    const type = name.split('.').at(-1);
    if (status === 'selected') {
      assert(++count[type] <= target);
      selected.push(entry);
    } else if (status === 'reserve') {
      assert.equal(count[type], target);
      reserve.push(entry.path);
    } else {
      screenedOut.push({ path: entry.path, reason: status });
    }
  }
  assert(formats.every(type => count[type] >= 10));
  const meta = { revision, target, candidates: lines.length, rejected: survey.rejected,
    choicesDigest: digest(lines.join('\n')), screenedOut, reserve };
  const json = JSON.stringify(meta, null, 2).slice(0, -2) + ',\n  "files": [\n    ' +
    selected.map(entry => JSON.stringify(entry)).join(',\n    ') + '\n  ]\n}\n';
  // Never overwrite a previously tested list just because a re-run encountered different exclusions.
  if (existsSync(catalog)) assert.equal(readFileSync(catalog, 'utf8').replaceAll('\r\n', '\n'), json, 'Manifest drift');
  else writeFileSync(catalog, json, { flag: 'wx' });
  console.log('Frozen pre-render selection', count, 'screened out', screenedOut.length, 'reserve', reserve.length);
}

function entries() {
  const data = JSON.parse(readFileSync(catalog, 'utf8'));
  assert.equal(data.revision, revision);
  assert.equal(data.target, target);
  assert.equal(data.files.length + data.screenedOut.length + data.reserve.length, data.candidates);
  assert.equal(new Set(data.files.map(f => f.sha256)).size, data.files.length);
  assert.equal(new Set(data.files.map(f => f.name.toLowerCase())).size, data.files.length);
  for (const entry of data.files) {
    validate(entry);
    assert(/^[0-9a-f]{64}$/.test(entry.sha256) && !upstream.files.some(f => f.sha256 === entry.sha256));
  }
  return data.files;
}

export function fieldCases() {
  const files = entries();
  const lines = readFileSync(local('reference.tsv'), 'utf8').split(/\r?\n/).filter(Boolean);
  assert.equal(lines.length, files.length);
  const content = new Map();
  const cases = files.map((entry, index) => {
    const [name, hash, ...parts] = lines[index].split('\t');
    assert(name === entry.name && hash === entry.sha256 && parts.length >= 1 && parts.length <= 40);
    const path = local(name);
    assert.equal(statSync(path).size, entry.size);
    const bytes = readFileSync(path);
    assert.equal(digest(bytes), hash);
    content.set(name, bytes);
    return { name, public: true, field: true, pages: parts.map(part => ({ text: Buffer.from(part, 'base64').toString('utf8') })) };
  });
  function serve(req, res, name) {
    const manifest = name === 'manifest.json';
    if (req.method !== 'GET' || (!manifest && !content.has(name))) return res.writeHead(404).end();
    const mime = manifest ? 'application/json' : 'application/octet-stream';
    res.writeHead(200, { 'Cache-Control': 'no-store', 'Content-Type': mime }).end(manifest ? JSON.stringify(cases) : content.get(name));
  }
  function summarize(rows) {
    assert(rows.length === files.length && rows.every((row, i) => row.name === files[i].name));
    for (const [i, row] of rows.entries()) {
      row.referenceChars = cases[i].pages.map(page =>
        page.text.normalize('NFKC').replace(/[^\p{L}\p{N}]/gu, '').length);
      row.hasText = row.referenceChars.some(n => n > 0);
    }
    writeFileSync(local('browser-report.json'), JSON.stringify(rows, null, 2) + '\n');
    const byFormat = formats.map(type => {
      const list = rows.filter(r => r.name.endsWith('.' + type));
      const count = key => list.filter(row => row[key] === true).length;
      return { type, files: list.length, opened: count('opened'), pages: list.reduce((n, r) => n + r.pages.length, 0),
        textRefs: count('hasText'), matched: list.filter(r => r.hasText && r.contents === true).length,
        countOk: type.startsWith('doc') ? null : count('pageCount'), visible: count('visible'),
        ink: count('annotations'), passed: count('passed') };
    });
    console.table(byFormat);
    for (const row of rows.filter(row => !row.passed)) {
      console.warn('FAIL', row.name, row.error ?? JSON.stringify({
        slides: row.expected, found: row.received, textRecall: row.textRecall, visible: row.visible, ink: row.annotations
      }));
    }
    assert(byFormat.every(row => row.files >= 10 && row.passed / row.files >= 0.90), 'Field reading check failed');
  }
  return { serve, summarize };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  if (process.argv.includes('--survey')) await survey(process.argv.includes('--metadata-cache'));
  else if (process.argv.includes('--lock')) lock();
  else {
    const files = entries();
    for (const entry of files) await download(entry, process.argv.includes('--fetch'));
    stage(files);
  }
}
