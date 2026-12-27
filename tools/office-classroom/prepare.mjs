// The only network-capable step. Only --fetch enables it. Keep untrusted downloads out of the browser.
import assert from 'node:assert/strict';
import { existsSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import { setTimeout as delay } from 'node:timers/promises';
import { catalogs, candidates, digest, json, local, pins, plan, occupied, languages, accessDenied, restricted } from './paths.mjs';

const fetchData = process.argv.includes('--fetch');
const survey = process.argv.includes('--survey');
const admitted = survey ? [] : pins();
const seen = new Set(['public/files', 'field/files', 'external/files', 'external/teaching', 'paired/files', 'blind/files', 'validation/files'].flatMap(id => {
  const src = json(new URL('../office-' + id + '.json', import.meta.url));
  return (src.files ?? src.decisions).flatMap(f =>
    [f.sha256, f.inputHash, f.office?.sha256, f.pdf?.sha256].filter(Boolean));
}));
const allowed = new Set([
  'archive.cone.informatik.uni-freiburg.de',
  'cdn.serc.carleton.edu',
  'cin.ufpe.br',
  'comp.anu.edu.au',
  'courses.cs.vt.edu',
  'courses.grainger.illinois.edu',
  'cs.uwaterloo.ca',
  'cseweb.ucsd.edu',
  'denki.nara-edu.ac.jp',
  'eml.berkeley.edu',
  'fm.ee.ibaraki.ac.jp',
  'fsw01.bcc.cuny.edu',
  'homes.di.unimi.it',
  'jvo.nao.ac.jp',
  'ls.wim.uni-mannheim.de',
  'okazaki.issp.u-tokyo.ac.jp',
  'overbye.engr.tamu.edu',
  'people.cs.pitt.edu',
  'people.eecs.berkeley.edu',
  'people.umass.edu',
  'profs.ic.uff.br',
  'sandiway.arizona.edu',
  'serc.carleton.edu',
  'sites.math.washington.edu',
  'speech.ee.ntu.edu.tw',
  'stat.sys.i.kyoto-u.ac.jp',
  'users.polytech.unice.fr',
  'users.ssc.wisc.edu',
  'web.cs.wpi.edu',
  'web.eecs.umich.edu',
  'web.iss.u-tokyo.ac.jp',
  'web.stanford.edu',
  'www.akita-pu.ac.jp',
  'www.cis.uni-muenchen.de',
  'www.cksh.tp.edu.tw',
  'www.cl.cam.ac.uk',
  'www.cs.auckland.ac.nz',
  'www.cs.ise.shibaura-it.ac.jp',
  'www.cs.ubc.ca',
  'www.cs.utoronto.ca',
  'www.csd.uwo.ca',
  'www.csie.ntu.edu.tw',
  'www.economics.utoronto.ca',
  'www.economicsnetwork.ac.uk',
  'www.eecg.utoronto.ca',
  'www.eecis.udel.edu',
  'www.eecs.umich.edu',
  'www.eecs.yorku.ca',
  'www.eoas.ubc.ca',
  'www.jica.go.jp',
  'www.kportal.caa.go.jp',
  'www.math.utah.edu',
  'www.matlab.nitech.ac.jp',
  'www.nlpi.edu.tw',
  'www.pp.rhul.ac.uk',
  'www.qsr.mlit.go.jp',
  'www.uni-ulm.de',
  'www2.cs.sfu.ca'
]);
const { candidates: pairs } = await import('../office-paired/sources.mjs');
const earlier = ['blind', 'validation'].flatMap(key => json(new URL('../office-' + key + '/sources.json', import.meta.url)).candidates);
const seenUrls = new Set([...pairs, ...earlier].flatMap(c => [c.office, c.pdf]));
const sizeLimit = 384 * 1024 ** 2;
let usage = occupied();
assert(usage <= 960 * 1024 ** 2 && (!survey || usage < sizeLimit));
assert(candidates.length <= 500 && new Set(candidates.map(c => c.name)).size === candidates.length);
assert(accessDenied.every(name => candidates.some(c => c.name === name)));
for (const c of candidates) {
  assert(Object.hasOwn(catalogs, c.catalog) && Object.hasOwn(languages, c.catalog));
  assert(!seenUrls.has(c.office) && !seenUrls.has(c.pdf), 'Known source: ' + c.name);
  seenUrls.add(c.office);
  seenUrls.add(c.pdf);
  assert(!c.listedOffice && !c.listedPdf);
  for (const address of [catalogs[c.catalog], c.office, c.pdf]) {
    const u = new URL(address);
    assert(allowed.has(u.host) && u.protocol === 'https:' && !u.search && !u.hash &&
      !u.username && !u.password && address === u.href, 'Unexpected intake URL');
  }
  assert(/^[a-z0-9-]+\.(?:docx?|pptx?)$/.test(c.name) && c.pages === null);
}
const active = /\.(?:wav|mp3|mp4|wma|m[4p]a|midi?|avi|aac|flac|wmv|mov|ogg|webm|exe|vbs|swf)\b|vbaProject\.bin|\/activeX\/|EncryptedPackage/i;
class Skip extends Error {}

async function download(url, limit) {
  if (!fetchData) throw Error('Missing classroom source. Run with --fetch once.');
  const address = new URL(url);
  assert(address.protocol === 'https:' && allowed.has(address.host) &&
    !address.search && !address.hash && !address.username && !address.password);
  for (let attempt = 0; attempt < 2; attempt++) {
    try {
      const r = await fetch(address, { redirect: 'error', signal: AbortSignal.timeout(16000) });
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
      if (attempt === 1) throw new Skip('unavailable');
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
  if (!cached) {
    assert((usage += bytes.length) <= sizeLimit, 'Classroom cache budget exceeded');
    writeFileSync(file, bytes, { flag: 'wx' });
  }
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
const repeated = new Map();
if (fetchData) {
  const evidence = [];
  // When extending an unfrozen survey, unchanged publisher records may be reused explicitly.
  const append = process.argv.includes('--append');
  if (append) assert(survey && !existsSync(new URL('files.json', import.meta.url)));
  const prior = append && existsSync(local('listings.json')) ? json(local('listings.json')).evidence : [];
  const intake = prior.length && existsSync(local('intake.json')) ? json(local('intake.json')) : null;
  const canReuse = intake && intake.source === json(local('listings.json')).source;
  for (const [id, url] of Object.entries(catalogs)) {
    const files = candidates.filter(c => c.catalog === id && (survey || admitted.some(a => a.name === c.name)));
    if (!files.length) continue;
    const addresses = digest(JSON.stringify(files.map(f => [f.name, f.office, f.pdf])));
    const previous = prior.find(e => e.id === id && e.url === url && e.addresses === addresses);
    if (previous) {
      evidence.push(previous);
      // Avoid repeatedly downloading the same rejected oversize, missing or malformed file during discovery.
      if (canReuse) for (const row of intake.intake) {
        if (previous.files.includes(row.name) && /^(?:office|pdf)-(size-limit|header|active-or-media|http-40[134]|unavailable)$/.test(row.status)) {
          repeated.set(row.name, row);
        }
      }
      continue;
    }
    const { hash, links } = await listing(url);
    for (const file of files) {
      assert(links.has(file.listedOffice ?? file.office) && links.has(file.listedPdf ?? file.pdf), 'Missing publisher link for ' + file.name);
    }
    console.log('Publisher links verified', id, files.length);
    evidence.push({ id, url, hash, addresses, files: files.map(f => f.name) });
  }
  writeFileSync(local('listings.json'), JSON.stringify({ source: plan, evidence }, null, 2) + '\n');
}
const listings = json(local('listings.json'));
assert.equal(listings.source, plan, 'Publisher selection changed. Verify all publisher links again with --fetch.');
const verifiedLinks = new Set();
for (const entry of listings.evidence) {
  assert.equal(catalogs[entry.id], entry.url);
  const files = candidates.filter(c => c.catalog === entry.id && entry.files.includes(c.name));
  assert.deepEqual(entry.files, files.map(f => f.name));
  assert.equal(entry.addresses, digest(JSON.stringify(files.map(f => [f.name, f.office, f.pdf]))));
  assert.match(entry.hash, /^[a-f0-9]{64}$/);
  for (const file of entry.files) verifiedLinks.add(file);
}
async function collect(c) {
  const pin = admitted.find(f => f.name === c.name);
  assert(survey || pin);
  assert(verifiedLinks.has(c.name), 'No publisher evidence for ' + c.name);
  if (Object.hasOwn(restricted, c.catalog)) {
    assert(!pin && survey);
    return { name: c.name, pages: c.pages, status: restricted[c.catalog] };
  }
  if (accessDenied.includes(c.name)) {
    assert(!pin && survey);
    return { name: c.name, pages: c.pages, status: 'office-http-401' };
  }
  if (repeated.has(c.name)) {
    const row = repeated.get(c.name);
    if (row.office) await read(c.name, c.office, row.office);
    return row;
  }
  const row = { name: c.name, pages: c.pages, status: 'screen' };
  try {
    row.office = await read(c.name, c.office, pin?.office);
    row.pdf = await read(c.name + '.pdf', c.pdf, pin?.pdf);
  } catch (error) {
    if (!(error instanceof Skip) || !survey) throw error;
    row.status = (row.office ? 'pdf-' : 'office-') + error.message;
  }
  console.log(row.name, row.status, row.office?.size ?? '-', row.pdf?.size ?? '-');
  return row;
}

// At most one file request at a time to each publisher and at most four publishers at once.
// Store results by their original positions so completion order cannot select a duplicate.
const todo = candidates.filter(c => survey || admitted.some(f => f.name === c.name));
const intake = new Array(todo.length);
const queues = new Map();
for (const [index, c] of todo.entries()) {
  const site = new URL(c.office).origin;
  assert.equal(site, new URL(c.pdf).origin);
  if (!queues.has(site)) queues.set(site, []);
  queues.get(site).push(index);
}
const work = queues.values();
async function publisher() {
  for (const queue of work) for (const index of queue) intake[index] = await collect(todo[index]);
}
await Promise.all(Array.from({ length: Math.min(4, queues.size) }, publisher));
for (const row of intake) {
  for (const kind of ['office', 'pdf']) {
    if (!row[kind]) break;
    const id = row[kind].sha256;
    if (seen.has(id)) {
      assert(survey);
      row.status = kind + '-duplicate';
      break;
    }
    seen.add(id);
  }
}
assert(intake.length === (survey ? candidates : admitted).length);
const verified = intake.filter(i => i.status === 'screen').map(i => [i.name, i.office.sha256, i.status].join('\t'));
assert(verified.length);
writeFileSync(local('verified.tsv'), verified.join('\n') + '\n');
writeFileSync(local('intake.json'), JSON.stringify({ source: plan, intake }, null, 2) + '\n');
