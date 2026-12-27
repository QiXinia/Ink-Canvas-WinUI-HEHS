import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { existsSync, lstatSync, mkdirSync, readFileSync, realpathSync, readdirSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

export const digest = bytes => createHash('sha256').update(bytes).digest('hex');
export const json = path => JSON.parse(readFileSync(path, 'utf8'));
export function publishedPaths(suite, suiteUrl, sources) {
  const { candidates, catalogs, languages, accessDenied, restricted = {} } = sources;
  const plan = digest(JSON.stringify(sources));
  const directory = fileURLToPath(new URL('../../artifacts/current-office-' + suite, suiteUrl));
  const lock = new URL('files.json', suiteUrl);
  function local(name) {
    assert(/^[a-z0-9-]+(?:\.[a-z0-9-]+)*$/i.test(name));
    mkdirSync(directory, { recursive: true });
    assert.equal(realpathSync(directory), directory);
    const path = join(directory, name);
    const stat = lstatSync(path, { throwIfNoEntry: false });
    if (stat) assert(!stat.isSymbolicLink() && stat.nlink === 1 && stat.isFile() && realpathSync(path) === path);
    return path;
  }

  // One private directory shares the preparation, reference and later screenshot budgets.
  function occupied(dir = directory) {
    if (!existsSync(dir)) return 0;
    assert.equal(realpathSync(dir), dir);
    return readdirSync(dir, { withFileTypes: true }).reduce((sum, entry) => {
      const path = join(dir, entry.name);
      assert(!entry.isSymbolicLink() && realpathSync(path) === path);
      if (entry.isDirectory()) return sum + occupied(path);
      const stat = lstatSync(path);
      assert(stat.isFile() && stat.nlink === 1);
      return sum + stat.size;
    }, 0);
  }

  function pins() {
    assert(existsSync(lock), 'No reviewed ' + suite + ' file list');
    const { source, files } = json(lock);
    assert.equal(source, plan);
    assert.deepEqual(files.map(f => f.name), candidates.map(c => c.name));
    const admitted = files.filter(f => f.status === 'selected');
    assert(admitted.length && new Set(admitted.map(f => f.office.sha256)).size === admitted.length);
    assert.equal(new Set(admitted.map(f => f.pdf.sha256)).size, admitted.length);
    for (const f of admitted) {
      const c = candidates.find(e => e.name === f.name);
      assert.equal(f.catalog, c.catalog);
      assert(!accessDenied.includes(f.name) && !Object.hasOwn(restricted, c.catalog));
      assert.equal(f.lang, c.lang || languages[f.catalog]);
      assert.match(f.lang, /^[a-z]{2,3}(?:-[A-Za-z]{2,4})?$/);
      assert.equal(f.tier, sources.passive.includes(c.name) ? 'passive' : 'static');
      assert.equal(f.tier === 'passive', !!f.hyperlinks);
      assert(f.pages === null && f.office.size <= 2_000_000 && f.pdf.size <= 5_000_000);
      assert(Number.isInteger(f.count) && f.count >= 1 && f.count <= 40);
      assert(f.overlap >= .80 && (!f.name.includes('.ppt') || f.slideMin >= .70));
      if (f.name.includes('.doc')) assert(f.documentPages === null || f.documentPages === f.count);
      if (f.hyperlinks) {
        assert(f.name.endsWith('x') && f.hyperlinks.links > 0 && f.hyperlinks.links <= 24);
        assert(f.hyperlinks.pdfLinks >= 0 && f.hyperlinks.pdfLinks <= 48);
        assert(f.hyperlinks.hosts.length && f.hyperlinks.hosts.every(host => sources.hosts?.[f.catalog]?.includes(host)));
        assert.match(f.hyperlinks.projection, /^[a-f0-9]{64}$/);
        assert.notEqual(f.hyperlinks.projection, f.office.sha256);
      }
    }
    for (const key of ['text', 'poi', 'reference']) {
      assert(admitted.every(f => /^[a-f0-9]{64}$/.test(f[key])));
      assert.equal(new Set(admitted.map(f => f[key])).size, admitted.length);
    }
    return admitted;
  }
  return { suite, candidates, catalogs, languages, accessDenied, restricted, plan, directory, lock, local, occupied, pins, baseline: new URL('./baseline.json', suiteUrl) };
}
