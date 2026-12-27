import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { existsSync, lstatSync, mkdirSync, readFileSync, realpathSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import sources from './sources.json' with { type: 'json' };

export const { candidates, catalogs } = sources;

export const digest = bytes => createHash('sha256').update(bytes).digest('hex');
export const plan = digest(JSON.stringify(sources));
export const directory = fileURLToPath(new URL('../../artifacts/current-office-blind', import.meta.url));
export const lock = new URL('files.json', import.meta.url);
export const json = path => JSON.parse(readFileSync(path, 'utf8'));
export function local(name) {
  assert(/^[a-z0-9-]+(?:\.[a-z0-9-]+)*$/i.test(name));
  mkdirSync(directory, { recursive: true });
  assert.equal(realpathSync(directory), directory);
  const path = join(directory, name);
  const stat = lstatSync(path, { throwIfNoEntry: false });
  if (stat) assert(!stat.isSymbolicLink() && stat.nlink === 1 && stat.isFile() && realpathSync(path) === path);
  return path;
}

export function pins() {
  assert(existsSync(lock), 'No reviewed blind file list');
  const { source, files } = json(lock);
  assert.equal(source, plan);
  assert.deepEqual(files.map(f => f.name), candidates.map(c => c.name));
  const admitted = files.filter(f => f.status === 'selected');
  assert(admitted.length && new Set(admitted.map(f => f.office.sha256)).size === admitted.length);
  assert.equal(new Set(admitted.map(f => f.pdf.sha256)).size, admitted.length);
  for (const f of admitted) {
    const c = candidates.find(e => e.name === f.name);
    assert.equal(f.catalog, c.catalog);
    assert.equal(f.tier, sources.passive.includes(c.name) ? 'passive' : 'static');
    assert.equal(f.tier === 'passive', !!f.hyperlinks);
    assert(f.pages === null && f.office.size <= 2_000_000 && f.pdf.size <= 5_000_000);
    assert(Number.isInteger(f.count) && f.count >= 1 && f.count <= 40);
    assert(f.overlap >= .80 && (!f.name.includes('.ppt') || f.slideMin >= .70));
    if (f.hyperlinks) {
      assert(f.name.endsWith('x') && f.hyperlinks.links > 0 && f.hyperlinks.links <= 24);
      assert(f.hyperlinks.pdfLinks >= 0 && f.hyperlinks.pdfLinks <= 48);
      assert.match(f.hyperlinks.projection, /^[a-f0-9]{64}$/);
      assert.notEqual(f.hyperlinks.projection, f.office.sha256);
    }
  }
  return admitted;
}
