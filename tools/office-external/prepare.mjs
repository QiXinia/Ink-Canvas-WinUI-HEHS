// Only this offline fixture builder may opt into remote downloads. The browser uses verified local files.
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, realpathSync, statSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { setTimeout as delay } from 'node:timers/promises';

const data = fileURLToPath(new URL('../../artifacts/current-office-external', import.meta.url));
const teaching = fileURLToPath(new URL('../../artifacts/current-office-teaching', import.meta.url));
const catalog = fileURLToPath(new URL('files.json', import.meta.url));
export const sha256 = bytes => createHash('sha256').update(bytes).digest('hex');
const { sources, documents } = JSON.parse(readFileSync(new URL('candidates.json', import.meta.url), 'utf8'));
// Only nine DOCX files passed the pre-render safety checks. Preserve the first list and add
// a separate, frozen set of CJK and bidirectional examples before consulting the renderer.
const supplement = JSON.parse(readFileSync(new URL('supplement.json', import.meta.url), 'utf8'));
Object.assign(sources, supplement.sources);
documents.push(...supplement.documents);
const plan = sha256(JSON.stringify({ sources, documents }));
const previous = new Set(['field', 'public'].flatMap(s =>
  JSON.parse(readFileSync(new URL('../office-' + s + '/files.json', import.meta.url), 'utf8')).files.map(f => f.sha256)));
const formats = ['doc', 'docx', 'ppt', 'pptx'];
assert(documents.length <= 100 && documents.reduce((n, d) => n + d.size, 0) <= 22_000_000);
assert.equal(new Set(documents.map(d => d.name.toLowerCase())).size, documents.length);

export function local(name, derived = false) {
  assert(/^[\w-]+(?:\.[a-z]+)?$/.test(name));
  const root = derived ? teaching : data;
  mkdirSync(root, { recursive: true });
  assert.equal(realpathSync(root), root);
  const path = join(root, name);
  if (existsSync(path)) assert.equal(realpathSync(path), path);
  return path;
}

function urlFor(d) {
  assert(Number.isInteger(d.size) && d.size >= 4096 && d.size <= 2_000_000);
  assert(/^[\w-]+\.(?:pptx?|docx?)$/.test(d.name) && d.name.startsWith(d.source + '-'));
  assert(/^[a-zA-Z0-9_. -]+(?:\/[a-zA-Z0-9_. -]+)*\.(?:pptx?|docx?)$/.test(d.path));
  assert(!d.path.includes('..') && d.path.endsWith('.' + d.name.split('.').at(-1)));
  const source = sources[d.source];
  if (source.course) {
    assert(/^[a-z0-9-]+$/.test(source.course) && /^resources\/[\w-]+\/$/.test(d.resource));
    assert.equal(source.license, 'https://creativecommons.org/licenses/by-nc-sa/4.0/');
    return 'https://ocw.mit.edu/courses/' + source.course + '/' + d.path;
  }
  assert(/^[a-zA-Z0-9_-]+\/[a-zA-Z0-9_.-]+$/.test(source.repo));
  assert(/^[a-f0-9]{40}$/.test(source.revision) && /^[a-f0-9]{40}$/.test(d.blob));
  return 'https://raw.githubusercontent.com/' + source.repo + '/' + source.revision + '/' + encodeURI(d.path);
}

async function get(url, size) {
  const response = await fetch(url, { signal: AbortSignal.timeout(30000), redirect: 'error' });
  assert(response.ok, 'Unexpected status ' + response.status);
  const chunks = [];
  let count = 0;
  for await (const bytes of response.body) {
    count += bytes.length;
    assert(count <= size, 'Unexpected length');
    chunks.push(bytes);
  }
  assert.equal(count, size);
  return Buffer.concat(chunks);
}

function initialScreen(bytes) {
  // Avoid retaining media/active containers detected at intake. POI performs a second structural screen.
  const unsafe = /(?:\.(?:wav|mp3|mp4|wma|m[4p]a|midi?|avi|aac|flac|wmv|mov|ogg|webm)\b|vbaProject\.bin|\/activeX\/|EncryptedPackage)/i;
  if (unsafe.test(bytes.toString('latin1')) || unsafe.test(bytes.toString('utf16le'))) return 'active-or-media';
  return '';
}

async function obtain(entry, download) {
  const url = urlFor(entry);
  const file = local(entry.name);
  const cached = existsSync(file);
  if (!cached && !download) throw Error('Missing verified document. Run prepare.mjs --fetch first.');
  let bytes;
  if (cached) {
    assert.equal(statSync(file).size, entry.size);
    bytes = readFileSync(file);
  } else {
    for (let attempt = 0; attempt < 3; attempt++) {
      try {
        bytes = await get(url, entry.size);
        break;
      } catch (error) {
        if (attempt === 2 || error instanceof assert.AssertionError) throw error;
        await delay(750 * (attempt + 1));
      }
    }
  }
  if (entry.blob) {
    const git = createHash('sha1').update('blob ' + bytes.length + '\0').update(bytes).digest('hex');
    assert.equal(git, entry.blob, 'Unexpected upstream blob');
  }
  const hash = sha256(bytes);
  if (entry.sha256) assert.equal(hash, entry.sha256, entry.name);
  const status = previous.has(hash) ? 'duplicate' : initialScreen(bytes);
  if (!cached && !status) writeFileSync(file, bytes, { flag: 'wx' });
  return { name: entry.name, sha256: hash, status: status || 'screen' };
}

function counts(files) {
  return Object.fromEntries(formats.map(type => [type, files.filter(f => f.name.endsWith('.' + type)).length]));
}

function decisions() {
  const lock = JSON.parse(readFileSync(catalog, 'utf8'));
  assert.equal(lock.plan, plan);
  assert.equal(lock.decisions.length, documents.length);
  return documents.map((entry, index) => {
    const { name, sha256: hash, status } = lock.decisions[index];
    assert(name === entry.name && /^[a-f0-9]{64}$/.test(hash));
    urlFor(entry);
    return { ...entry, sha256: hash, status };
  });
}

export function selected() {
  const files = decisions().filter(d => d.status === 'selected');
  assert(files.every(f => !previous.has(f.sha256)));
  assert.equal(new Set(files.map(f => f.sha256)).size, files.length);
  return files;
}

export function teachingInputs() {
  return decisions().filter(row => sources[row.source].course && row.name.endsWith('x') &&
    row.status === 'active-or-linked');
}

async function prepare(survey, download, courses) {
  assert(!(survey && courses), 'Choose either the full survey or the teaching inputs');
  const entries = courses ? teachingInputs() : survey ? (existsSync(catalog) ? decisions() : documents) : selected();
  const records = new Array(entries.length);
  const errors = [];
  let cursor = 0;
  await Promise.all(Array.from({ length: 3 }, async () => {
    while (cursor < entries.length) {
      const i = cursor++;
      try {
        records[i] = await obtain(entries[i], download);
        if ((i + 1) % 10 === 0) console.log('Verified through index', i + 1);
      } catch (e) {
        errors.push([entries[i].name, e.cause?.code || e.message]);
      }
    }
  }));
  if (errors.length) throw Error('Incomplete retrieval ' + JSON.stringify(errors));
  const seen = new Set();
  for (const row of records) {
    if (seen.has(row.sha256)) row.status = 'duplicate';
    seen.add(row.sha256);
    assert(survey || row.status === 'screen');
  }
  if (!courses) writeFileSync(local('verified.tsv'), records.map(d => [d.name, d.sha256, d.status].join('\t')).join('\n') + '\n');
  console.log('Verified', counts(records));
}

function lock() {
  const lines = readFileSync(local('screening.tsv'), 'utf8').split(/\r?\n/).filter(Boolean);
  assert.equal(lines.length, documents.length, 'Rebuild references for the full survey first');
  const decisions = lines.map((line, i) => {
    const [name, hash, status] = line.split('\t');
    assert.equal(documents[i].name, name);
    assert(/^[a-f0-9]{64}$/.test(hash) && /^[\w-]+$/.test(status));
    return { name, sha256: hash, status };
  });
  const json = '{\n  "plan": "' + plan + '",\n  "decisions": [\n    ' +
    decisions.map(d => JSON.stringify(d)).join(',\n    ') + '\n  ]\n}\n';
  if (existsSync(catalog)) assert.equal(readFileSync(catalog, 'utf8').replaceAll('\r\n', '\n'), json, 'Catalog drift');
  else writeFileSync(catalog, json, { flag: 'wx' });
  console.log('Frozen before first render', counts(selected()));
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  if (process.argv.includes('--lock')) lock();
  else await prepare(process.argv.includes('--survey'), process.argv.includes('--fetch'), process.argv.includes('--teaching'));
}
