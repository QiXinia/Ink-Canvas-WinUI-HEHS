// node tools/office-font-audit/run.mjs [--runs=2] [--prefix=form-zh] | --cases
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { once } from 'node:events';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, realpathSync, rmSync, writeFileSync } from 'node:fs';
import { createServer } from 'node:http';
import { join, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { pairedCases } from '../office-paired/fixtures.mjs';
import { digest, local, lock } from '../office-paired/paths.mjs';
import { rendererDigest } from '../check-mobile-office-results.mjs';
import { fontFiles } from './fonts.mjs';
import { fontProbe } from './font-probe.mjs';
import { summarize } from './summary.mjs';

const here = fileURLToPath(new URL('.', import.meta.url));
const root = resolve(here, '../..');
const assets = join(root, 'harmony/entry/src/main/resources/rawfile/courseware');
const out = join(root, 'artifacts/current-office-font-audit');
const args = process.argv.slice(2);
assert(args.every(v => /^--(?:runs=[1-5]|prefix=[a-z0-9-]+|cases)$/.test(v)), 'Use --runs=1..5, --prefix=... or --cases');
const synthetic = args.includes('--cases');
const runs = +(args.find(v => v.startsWith('--runs='))?.slice(7) ?? 2);
const prefix = args.find(v => v.startsWith('--prefix='))?.slice(9) ?? '';
const browser = process.env.AUDIT_BROWSER || ['C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
  'C:/Program Files/Google/Chrome/Application/chrome.exe', '/usr/bin/chromium'].find(existsSync);
assert(browser, 'Set AUDIT_BROWSER to a Chromium executable');
const corpus = synthetic ? null : pairedCases();
const manifest = synthetic ? '[]' : readFileSync(local('manifest.json'));
const docs = JSON.parse(manifest).filter(d => /\.docx?$/.test(d.name) && d.name.startsWith(prefix));
assert(synthetic || docs.length, 'No locked Word document with this prefix');
const inputs = new Set(docs.flatMap(doc => [doc.name, ...doc.pages.map(p => p.image)]));
const fonts = fontFiles(root);
const info = [...fonts.values()].map(f => f.info);
const scenarios = ['native', 'android-sans', 'android-roles', ...(
  info.some(f => f.family === 'OpenLatin') ? ['fira-han'] : [])];
const renderer = rendererDigest();
const html = readFileSync(join(assets, 'renderer.html'), 'utf8').replace('</body>',
  '<script src="office-drawing-helpers.js"></script><script src="office-browser-cases.js"></script>' +
  (synthetic ? '<script src="font-cases.js"></script>' : '') + '<script src="audit.js"></script></body>');
// Pin the renderer bytes for this process so parallel edits cannot change later passes.
const files = new Map([['audit.js', readFileSync(join(here, 'audit.js'))]]);
if (synthetic) files.set('font-cases.js', readFileSync(join(here, 'font-cases.js')));
for (const name of ['office-drawing-helpers.js', 'office-browser-cases.js']) files.set(name, readFileSync(join(here, '..', name)));
for (const name of [...html.matchAll(/<script src="([a-z0-9.-]+\.js)"/g)].map(m => m[1]).concat('x2t.js', 'x2t.wasm.gz')) {
  if (!files.has(name)) files.set(name, readFileSync(join(assets, name)));
}
assert.equal(rendererDigest(), renderer, 'Renderer changed during startup');
const done = Promise.withResolvers();
const path = '/' + randomUUID() + '/';
let child, probe;
const server = createServer(async (req, res) => {
  const send = (body, type = 'application/json') => res.writeHead(200, {
    'Content-Type': type, 'Cache-Control': 'no-store', 'Cross-Origin-Resource-Policy': 'same-origin'
  }).end(body);
  try {
    if (!req.url.startsWith(path)) return res.writeHead(404).end();
    const part = req.url.slice(path.length);
    if (req.method === 'POST' && part === 'report') {
      let body = '';
      req.setEncoding('utf8');
      for await (const chunk of req) { body += chunk; assert(body.length <= 4_000_000); }
      const result = JSON.parse(body);
      res.writeHead(204).end();
      if (result.error) done.reject(Error(result.error)); else done.resolve(result);
      return;
    }
    if (req.method !== 'GET') return res.writeHead(405).end();
    if (part === 'renderer.html') return send(html, 'text/html; charset=utf-8');
    if (part === 'setup') return send(JSON.stringify({ runs, scenarios, info, docs, synthetic }));
    if (part === 'probe') return send(JSON.stringify(await probe()));
    if (part.startsWith('fonts/') && fonts.has(part.slice(6)))
      return send(fonts.get(part.slice(6)).bytes, 'application/octet-stream');
    if (part.startsWith('office/') && inputs.has(part.slice(7))) return await corpus.serve(req, res, part.slice(7));
    if (files.has(part)) return send(files.get(part), part.endsWith('.gz') ? 'application/gzip' : 'application/javascript; charset=utf-8');
    res.writeHead(404).end();
  } catch (err) { res.writeHead(500).end(); done.reject(err); }
});
mkdirSync(out, { recursive: true });
assert.equal(realpathSync(out), out);
const profile = mkdtempSync(join(out, 'edge-'));
const timer = setTimeout(() => done.reject(Error('Font audit timeout')), 600000 * runs);
try {
  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  const url = 'http://127.0.0.1:' + server.address().port + path + 'renderer.html';
  child = spawn(browser, ['--headless=new', '--user-data-dir=' + profile, '--disable-background-networking',
    '--no-first-run', '--no-default-browser-check', '--disable-sync', '--disable-component-update',
    '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1', '--remote-debugging-pipe', url],
    { windowsHide: true, stdio: ['ignore', 'ignore', 'ignore', 'pipe', 'pipe'] });
  child.once('error', done.reject);
  child.once('exit', code => done.reject(Error('Isolated browser exited ' + code)));
  probe = fontProbe(child, url);
  const report = await done.promise;
  assert.equal(report.rows.length, runs * scenarios.length * docs.length);
  if (synthetic) {
    assert(report.cases?.length, 'No generated font cases');
    for (const test of report.cases) console.log(test.passed ? 'PASS' : 'FAIL', test.name, JSON.stringify(test.details) ?? '');
    console.log('Renderer', renderer, 'Cases', report.cases.filter(t => t.passed).length + '/' + report.cases.length);
    assert(report.cases.every(test => test.passed), 'Generated font regression failed');
  } else {
    const evidence = { desktopFontStressOnly: true, renderer, manifest: digest(manifest), lock: digest(readFileSync(lock)),
      runs, scenarios, fonts: info, ...report };
    const name = join(out, 'audit' + (prefix && '-' + prefix));
    writeFileSync(name + '.json', JSON.stringify(evidence, null, 2) + '\n');
    writeFileSync(name + '.md', summarize(evidence));
    console.log(name + '.md');
  }
} finally {
  clearTimeout(timer);
  server.closeAllConnections();
  server.close();
  if (child?.pid && child.exitCode === null && child.signalCode === null) {
    const exited = once(child, 'exit');
    child.kill();
    await exited;
  }
  if (profile.startsWith(out + sep + 'edge-') && realpathSync(profile) === profile)
    rmSync(profile, { recursive: true, maxRetries: 8, retryDelay: 250 });
}
