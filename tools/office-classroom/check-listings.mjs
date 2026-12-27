// Only the publisher HTML is fetched. This survey cannot fetch, render or approve a candidate document.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { candidates as paired } from '../office-paired/sources.mjs';
import data from './classroom.json' with { type: 'json' };

const origins = new Set([
  'https://www.nlpi.edu.tw/StaticPage/class-workshops',
  'https://www.csie.ntu.edu.tw/~cyy/courses/assembly/05fall/lectures/',
  'https://speech.ee.ntu.edu.tw/SS2023Spring/',
  'https://fm.ee.ibaraki.ac.jp/Kougi/CompArc19/Memo/index.html',
  'https://www.akita-pu.ac.jp/system/elect/ins/kusakari/japanese/teaching/InfoTheo/2007/index.html',
  'https://stat.sys.i.kyoto-u.ac.jp/titech/class/gakubu200603.html',
  'https://www.jica.go.jp/cooperation/learn/material/world.html'
]);
const sent = new Set();
const known = new Set(paired.flatMap(f => [f.office, f.pdf]));
for (const source of ['blind', 'validation']) {
  const prior = JSON.parse(readFileSync(new URL('../office-' + source + '/sources.json', import.meta.url)));
  for (const file of prior.candidates) {
    known.add(file.office);
    known.add(file.pdf);
  }
}

async function listed(url) {
  const response = await fetch(url, { redirect: 'error', signal: AbortSignal.timeout(15000) });
  assert(response.ok && response.headers.get('content-type')?.includes('text/html'));
  const chunks = [];
  let size = 0;
  for await (const chunk of response.body) {
    assert((size += chunk.length) <= 2_000_000);
    chunks.push(chunk);
  }
  const html = Buffer.concat(chunks).toString('utf8').replace(/<!--[\s\S]*?-->/g, '');
  const result = new Set();
  for (const m of html.matchAll(/<a\s[^>]*?href=["']?([^"'\s>]+)/gi)) {
    try {
      result.add(new URL(m[1].replaceAll('&amp;', '&'), url).href);
    } catch {
      // Invalid, unrelated anchors cannot satisfy a link check.
    }
  }
  return result;
}

const live = process.argv.includes('--fetch-listings');
assert.equal(data.stage, 'publisher-links-only');
assert.deepEqual(new Set(Object.values(data.catalogs)), origins);
const counts = {};
for (const [key, url] of Object.entries(data.catalogs)) {
  const links = live ? await listed(url) : null;
  const files = data.candidates.filter(f => f.catalog === key);
  assert(files.length > 0 && files.length <= 6);
  for (const { name, office, pdf, pages } of files) {
    assert(/^[a-z0-9-]+\.(?:pptx?|docx?)$/.test(name));
    assert.equal(pages, null);
    assert(office.endsWith('.' + name.split('.').at(-1)));
    assert.equal(office.replace(/\.[^.]+$/, '.pdf'), pdf);
    for (const file of [office, pdf]) {
      const parsed = new URL(file);
      assert(parsed.href === file && parsed.origin === new URL(url).origin &&
        !parsed.hash && !parsed.search && !parsed.username && !parsed.password);
      assert(!known.has(file) && !sent.has(file));
      assert(!links || links.has(file), 'Missing publisher link for ' + name);
      sent.add(file);
    }
    const ext = name.split('.').at(-1);
    counts[ext] = (counts[ext] ?? 0) + 1;
  }
  console.log(key, files.length, live ? 'publisher links confirmed' : 'metadata checked');
}
assert.equal(sent.size, 2 * data.candidates.length);
assert.equal(new Set(data.candidates.map(f => f.name)).size, data.candidates.length);
console.log('Candidate links only. Documents not screened.', counts);
