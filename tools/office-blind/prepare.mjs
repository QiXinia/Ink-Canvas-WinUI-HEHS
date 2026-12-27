// The only network-capable step. Only --fetch enables it. Keep untrusted downloads out of the browser.
import assert from 'node:assert/strict';
import { existsSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import { setTimeout as delay } from 'node:timers/promises';
import { catalogs, candidates, digest, json, local, pins, plan } from './paths.mjs';

const fetchData = process.argv.includes('--fetch');
const survey = process.argv.includes('--survey');
const admitted = survey ? [] : pins();
const seen = new Set(['public/files', 'field/files', 'external/files', 'external/teaching', 'paired/files'].flatMap(id => {
  const src = json(new URL('../office-' + id + '.json', import.meta.url));
  return (src.files ?? src.decisions).flatMap(f =>
    [f.sha256, f.inputHash, f.office?.sha256, f.pdf?.sha256].filter(Boolean));
}));
const allowed = new Set([
  'www.gov.uk', 'assets.publishing.service.gov.uk', 'www.vic.gov.au', 'content.vic.gov.au',
  'www.py4e.com', 'www.cs.umd.edu', 'www.cs.princeton.edu', 'www.grs.gov.hk'
]);
assert(candidates.length <= 100 && new Set(candidates.map(c => c.name)).size === candidates.length);
for (const c of candidates) {
  assert(Object.hasOwn(catalogs, c.catalog));
  assert(/^[a-z0-9-]+\.(?:docx?|pptx?)$/.test(c.name) && c.pages === null);
}
const active = /\.(?:wav|mp3|mp4|wma|m[4p]a|midi?|avi|aac|flac|wmv|mov|ogg|webm|exe|vbs|swf)\b|vbaProject\.bin|\/activeX\/|EncryptedPackage/i;
class Skip extends Error {}

async function download(url, limit) {
  if (!fetchData) throw Error('Missing blind source. Run with --fetch once.');
  const address = new URL(url);
  assert(address.protocol === 'https:' && allowed.has(address.host) &&
    !address.search && !address.hash && !address.username && !address.password);
  for (let attempt = 0; attempt < 3; attempt++) {
    try {
      const r = await fetch(address, { redirect: 'error', signal: AbortSignal.timeout(20000) });
      if (!r.ok) {
        await r.body?.cancel();
        if (r.status < 500) throw new Skip('http-' + r.status);
        throw new Error('server');
      }
      if (Number(r.headers.get('content-length')) > limit) {
        await r.body.cancel();
        throw new Skip('size-limit');
      }
      const chunks = [];
      let sum = 0;
      for await (const chunk of r.body) {
        if ((sum += chunk.length) > limit) throw new Skip('size-limit');
        chunks.push(chunk);
      }
      return Buffer.concat(chunks);
    } catch (e) {
      if (e instanceof Skip) throw e;
      if (attempt === 2) throw new Skip('unavailable');
      await delay(600 * (attempt + 1));
    }
  }
}

async function read(name, url, pin) {
  const file = local(name), pdf = name.endsWith('.pdf');
  const limit = pdf ? 5_000_000 : 2_000_000;
  const cached = existsSync(file);
  assert(url.toLowerCase().endsWith('.' + name.split('.').at(-1)));
  if (cached) assert(statSync(file).size <= limit, name);
  const bytes = cached ? readFileSync(file) : await download(url, limit);
  const result = { size: bytes.length, sha256: digest(bytes) };
  if (pin) assert.deepEqual(result, pin, name + ' changed since intake');
  const magic = pdf ? '255044462d' : name.endsWith('x') ? '504b0304' : 'd0cf11e0a1b11ae1';
  if (result.size < 4096 || !bytes.toString('hex', 0, magic.length / 2).startsWith(magic)) throw new Skip('header');
  if (!pdf && (active.test(bytes.toString('latin1')) || active.test(bytes.toString('utf16le')))) {
    throw new Skip('active-or-media');
  }
  if (seen.has(result.sha256)) throw new Skip('duplicate');
  seen.add(result.sha256);
  if (!cached) writeFileSync(file, bytes, { flag: 'wx' });
  return result;
}

// Check both links against the same publisher page. Never follow new links in that page.
async function listing(url) {
  const html = await download(url, 2_000_000);
  const links = new Set();
  const page = html.toString('utf8').replace(/<!--[\s\S]*?-->/g, '');
  for (const m of page.matchAll(/<a\s[^>]*?href=["']?([^"'\s>]+)/gi)) {
    try {
      links.add(new URL(m[1].replaceAll('&amp;', '&'), url).href);
    } catch {
      // Unrelated malformed anchors do not verify any source.
    }
  }
  return { hash: digest(html), links };
}
if (fetchData) {
  const evidence = [];
  for (const [id, url] of Object.entries(catalogs)) {
    const files = candidates.filter(c => c.catalog === id && (survey || admitted.some(a => a.name === c.name)));
    if (!files.length) continue;
    const { hash, links } = await listing(url);
    for (const file of files) {
      assert(links.has(file.office) && links.has(file.pdf), 'Missing publisher link for ' + file.name);
    }
    console.log('Publisher links verified', id, files.length);
    evidence.push({ id, url, hash, files: files.map(f => f.name) });
  }
  writeFileSync(local('listings.json'), JSON.stringify({ source: plan, evidence }, null, 2) + '\n');
}
const listings = json(local('listings.json'));
assert.equal(listings.source, plan, 'Publisher selection changed. Verify all publisher links again with --fetch.');
const verifiedLinks = new Set(listings.evidence.flatMap(e => e.files));
const intake = [];
for (const c of candidates) {
  const pin = admitted.find(f => f.name === c.name);
  if (!survey && !pin) continue;
  assert(verifiedLinks.has(c.name), 'No publisher evidence for ' + c.name);
  const row = { name: c.name, pages: c.pages, status: 'screen' };
  try {
    row.office = await read(c.name, c.office, pin?.office);
    row.pdf = await read(c.name + '.pdf', c.pdf, pin?.pdf);
  } catch (error) {
    if (!(error instanceof Skip) || !survey) throw error;
    row.status = (row.office ? 'pdf-' : 'office-') + error.message;
  }
  console.log(row.name, row.status, row.office?.size ?? '-', row.pdf?.size ?? '-');
  intake.push(row);
}
assert(intake.length === (survey ? candidates : admitted).length);
const verified = intake.filter(i => i.status === 'screen').map(i => [i.name, i.office.sha256, i.status].join('\t'));
assert(verified.length);
writeFileSync(local('verified.tsv'), verified.join('\n') + '\n');
writeFileSync(local('intake.json'), JSON.stringify({ source: plan, intake }, null, 2) + '\n');
