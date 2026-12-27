// Development pairs, synthetic fixtures and completed baseline diagnostics. No official reports.
import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { spawn } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { once } from 'node:events';
import { join, resolve } from 'node:path';
import { mkdirSync, mkdtempSync, readFileSync, realpathSync, rmSync, writeFileSync, lstatSync } from 'node:fs';

const argv = process.argv.slice(2);
const option = (name, fallback) => argv.find(a => a.startsWith('--' + name + '='))?.split('=')[1] ?? fallback;
assert(!argv.some(arg => arg.startsWith('--scope')));
const prefix = option('prefix', 'spring518-').split(',');
const target = option('name', 'current');
assert([target, ...prefix].every(v => /^[a-z0-9-]{1,56}$/.test(v)));
const synthetic = argv.includes('--synthetic');
const historical = argv.includes('--after-validation');
const blind = argv.includes('--after-blind');
const classroom = argv.includes('--after-classroom');
assert([historical, blind, classroom].filter(Boolean).length <= 1);
assert(!(historical || blind || classroom) || (!synthetic && argv.some(arg => arg.startsWith('--prefix='))));
const detail = option('pages', synthetic ? '1' : '').split(',').filter(Boolean).map(Number);
assert(detail.length <= 8 && detail.every(n => Number.isInteger(n) && n >= 1 && n <= 40));
const root = resolve(import.meta.dirname, '../..');
const output = resolve(root, 'artifacts/current-pptx-paired/review-' + target);
mkdirSync(output, { recursive: true });
assert.equal(realpathSync(output), output);

function save(file, data) {
  assert(/^[a-z0-9.-]+$/.test(file) && !file.includes('..'));
  const path = join(output, file);
  const stat = lstatSync(path, { throwIfNoEntry: false });
  if (stat) assert(stat.isFile() && stat.nlink === 1 && realpathSync(path) === path);
  writeFileSync(path, data);
}
const { local, json } = await import('../office-paired/paths.mjs');
let fixtures, catalog;
if (historical || classroom) {
  // Refuse unknown or untested selections even if a local cache happens to exist.
  const source = classroom ? '../office-classroom/' : '../office-validation/';
  const baseline = json(new URL(source + 'baseline.json', import.meta.url));
  const { checkedInputs } = await import(source + 'cache.mjs');
  const { digest } = await import(source + 'paths.mjs');
  const { files, manifest, lockDigest, inputs } = checkedInputs();
  assert.equal(baseline.lock, lockDigest);
  assert.equal(baseline.references, digest(manifest));
  assert.deepEqual(baseline.documents.map(d => d.name), files.map(f => f.name));
  catalog = JSON.parse(manifest);
  fixtures = { serve(req, res, name) {
    assert(inputs.has(name) && /\.(?:pptx?|png)$/.test(name));
    const type = name.endsWith('.png') ? 'image/png' : 'application/octet-stream';
    return res.writeHead(200, { 'Content-Type': type, 'Cache-Control': 'no-store' }).end(inputs.get(name));
  } };
} else if (blind) {
  const { blindCases } = await import('../office-blind/fixtures.mjs');
  const { local, digest, lock, pins } = await import('../office-blind/paths.mjs');
  const baseline = json(new URL('../office-blind/baseline.json', import.meta.url));
  assert.equal(baseline.lock, digest(readFileSync(lock)));
  assert.equal(baseline.references, digest(readFileSync(local('manifest.json'))));
  assert.deepEqual(baseline.documents.map(d => d.name), pins().map(f => f.name));
  fixtures = blindCases();
  catalog = json(local('manifest.json'));
} else if (!synthetic) {
  const { pairedCases } = await import('../office-paired/fixtures.mjs');
  fixtures = pairedCases();
  catalog = json(local('manifest.json'));
}
const samples = synthetic ? [{ name: 'groups.ppt', pages: [{}] }] : catalog.filter(file =>
  /\.pptx?$/.test(file.name) && prefix.some(v => file.name.startsWith(v)));
assert(samples.length && (synthetic || prefix.every(p => samples.some(f => f.name.startsWith(p)))));
const allowed = new Set(samples.flatMap(file => [file.name, ...file.pages.map(p => p.image)]));
const posts = new Set(samples.flatMap(file => file.pages.map((_, i) => file.name + '-' + i + '.jpg')));
posts.add('assistant.pptx');
const raw = resolve(root, 'harmony/entry/src/main/resources/rawfile/courseware');
const assets = new Set(Object.values(json(resolve(root, 'shared/courseware/contract.json')).resources).flat());
const route = '/' + randomUUID() + '/';
const result = Promise.withResolvers();
const snapshots = new Set(samples.flatMap((_, i) => ['capture-' + i + '.json', 'model-' + i + '.json']));
const server = createServer(async (req, res) => {
  try {
    if (req.socket.remoteAddress !== '127.0.0.1' || !req.url.startsWith(route)) return res.writeHead(404).end();
    const item = req.url.slice(route.length);
    const send = (type, bytes) => res.writeHead(200, { 'Content-Type': type, 'Cache-Control': 'no-store' }).end(bytes);
    if (req.method === 'GET') {
      if (item === 'renderer.html') {
        const scripts = synthetic ? ['capture.js', 'text.js', 'templates.js', 'groups.js'] :
          ['capture.js', 'office-browser-cases.js', 'courseware-browser-cases.js'];
        const html = readFileSync(join(raw, item), 'utf8').replace('</body>',
          scripts.map(s => '<script src="' + s + '"></script>').join('') + '</body>');
        return send('text/html; charset=utf-8', html);
      }
      if (synthetic && ['groups.js', 'text.js', 'templates.js'].includes(item)) {
        return send('text/javascript', readFileSync(join(import.meta.dirname, item)));
      }
      if (synthetic && item === 'office/groups.ppt') {
        const file = resolve(output, '../review-poi/groups.ppt');
        assert(realpathSync(file) === file && lstatSync(file).size <= 100_000);
        return send('application/octet-stream', readFileSync(file));
      }
      if (item === 'capture.js') {
        const code = readFileSync(join(import.meta.dirname, item), 'utf8');
        return send('text/javascript', 'const reviewPages=' + JSON.stringify(detail) +
          ',reviewCounts=' + JSON.stringify(samples.map(s => s.pages.length)) + ';\n' + code);
      }
      if (item === 'office/manifest.json') return send('application/json', JSON.stringify(samples));
      if (fixtures && item.startsWith('office/') && allowed.has(item.slice(7))) return await fixtures.serve(req, res, item.slice(7));
      if (assets.has(item)) return send(item.endsWith('.js') ? 'text/javascript' : 'application/octet-stream',
        readFileSync(join(raw, item)));
      if (['office-browser-cases.js', 'courseware-browser-cases.js'].includes(item)) {
        return send('text/javascript', readFileSync(resolve(root, 'tools', item)));
      }
    }
    if (req.method === 'POST') {
      if (item === 'blocked-link') throw new Error('External request blocked by CSP');
      const chunks = [];
      let total = 0;
      for await (const chunk of req) {
        assert((total += chunk.length) < 8 * 1024 * 1024);
        chunks.push(chunk);
      }
      const data = Buffer.concat(chunks);
      if (item === 'report') result.resolve(JSON.parse(data));
      else if (snapshots.delete(item)) save(item, data);
      else if (item.startsWith('office/') && posts.delete(item.slice(7))) {
        if (item.endsWith('.jpg')) {
          assert(data[0] === 255 && data[1] === 216);
          const page = Number(item.match(/-(\d+)\.jpg$/)[1]) + 1;
          if (detail.includes(page)) save(item.slice(7), data);
        }
      } else return res.writeHead(404).end();
      return res.writeHead(204).end();
    }
    return res.writeHead(404).end();
  } catch (error) {
    res.writeHead(400).end();
    result.reject(error);
  }
});
server.listen(0, '127.0.0.1');
await once(server, 'listening');
const profile = mkdtempSync(join(output, 'profile-'));
const timer = setTimeout(() => result.reject(new Error('Browser timeout')), 220000);
const edge = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const child = spawn(edge, ['--headless=new', '--user-data-dir=' + profile, '--disable-background-networking',
  '--no-proxy-server', '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1', '--no-first-run',
  '--no-default-browser-check', '--disable-sync', 'http://127.0.0.1:' + server.address().port + route + 'renderer.html'],
{ windowsHide: true, stdio: 'ignore' });
child.on('error', result.reject);
child.once('exit', code => result.reject(new Error('Browser exited before the report: ' + code)));
try {
  const report = await result.promise;
  assert(!report.error, report.error);
  if (synthetic) {
    save('checks.json', JSON.stringify(report.checks, null, 2));
    console.log(report.checks);
    assert(Object.keys(report.checks).length >= 64, 'Missing slide assertions');
    assert.equal(report.checks['worker returns roles'], true, 'Missing Master colour map in the worker');
    for (const width of [1800, 360]) {
      for (const key of ['green ellipse', 'outer fill', 'outside', 'nested bars']) {
        assert.equal(report.checks[key + ' ' + width], true, key + ' at ' + width);
      }
    }
    assert(Object.values(report.checks).every(value => value === true), 'Synthetic slide checks failed');
  } else {
    assert.deepEqual(report.office.map(r => r.name), samples.map(f => f.name));
    save('metrics.json', JSON.stringify(report.office));
    for (const row of report.office) {
      const values = row.pages.map(p => p.layout);
      const mean = values.reduce((a, b) => a + b, 0) / Math.max(1, values.length);
      const weakest = Math.min(...values);
      console.log(row.name, row.passed, row.received, 'mean', mean.toFixed(4),
        'min', weakest.toFixed(4), 'page', values.indexOf(weakest) + 1, row.error ?? '');
    }
    assert(report.office.every(row => row.passed === true), 'At least one development presentation failed');
  }
} finally {
  clearTimeout(timer);
  server.closeAllConnections();
  server.close();
  if (child.pid && child.exitCode === null) {
    const exited = once(child, 'exit');
    child.kill();
    await exited;
  }
  if (realpathSync(profile) === profile && profile.startsWith(join(output, 'profile-'))) {
    rmSync(profile, { recursive: true, maxRetries: 6, retryDelay: 240 });
  }
}
