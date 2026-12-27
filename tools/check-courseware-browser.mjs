// Run the same renderer used by ArkWeb on a loopback origin with an isolated headless browser.
// node tools/check-courseware-browser.mjs [path-to-chromium] [--windows-ink|--inspect-text[=prefix] [--inspect-images]] [--office|--office-layout|--office-flow|--office-vector|--office-math|--office-drawing|--office-style|--office-diagram|--office-legacy|--office-public|--office-field|--office-external|--office-teaching|--office-paired|--office-blind|--office-validation|--office-classroom|--office-native-word|--office-holdout [--kind=word|--kind=slides]]
import { recordOfficeRun, rendererDigest } from './check-mobile-office-results.mjs';
import { officeCases } from './office-corpus-server.mjs';
import { windowsInkCheck } from './office-windows-ink.mjs';
import { createServer } from 'node:http';
import { spawn } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, realpathSync, rmSync, writeFileSync } from 'node:fs';
import { join, resolve, dirname, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { once } from 'node:events';

const here = dirname(fileURLToPath(import.meta.url));
const root = resolve(here, '../harmony/entry/src/main/resources/rawfile/courseware');
const suiteNames = ['--office-layout', '--office-vector', '--office-math', '--office-drawing', '--office-style', '--office-diagram', '--office-legacy', '--office-flow'];
const selected = suiteNames.find(option => process.argv.includes(option));
const suite = selected ? selected.slice(2) + '-cases.js' : null;
const extra = ['--office-style', '--office-drawing', '--office-diagram', '--office-flow'].includes(selected) ? 'office-drawing-helpers.js' : null;
const scripts = [extra, suite].filter(Boolean).map(file => '<script src="' + file + '"></script>').join('');
const holdout = process.argv.includes('--office-holdout');
const nativeWord = process.argv.includes('--office-native-word');
const samples = process.argv.includes('--office-public');
const teaching = process.argv.includes('--office-teaching');
const external = process.argv.includes('--office-external');
const field = process.argv.includes('--office-field');
const paired = process.argv.includes('--office-paired');
const protectedSet = ['office-validation', 'office-classroom'].find(name => process.argv.includes('--' + name));
const blind = process.argv.includes('--office-blind') || Boolean(protectedSet);
const options = ['--office', ...suiteNames, '--office-public', '--office-field', '--office-external', '--office-teaching', '--office-paired', '--office-blind', '--office-validation', '--office-classroom', '--office-holdout', '--office-native-word'];
if (options.filter(name => process.argv.includes(name)).length > 1) throw new Error('Choose only one corpus.');
const kindArg = process.argv.slice(2).find(arg => arg.startsWith('--kind='));
const kind = kindArg?.slice(7);
if (kindArg && (!(holdout || process.argv.includes('--office')) || !['word', 'slides'].includes(kind))) {
  throw new Error('Expected --office or --office-holdout with --kind=word or --kind=slides.');
}
const checkWindows = process.argv.includes('--windows-ink');
const inspectArg = process.argv.slice(2).find(value => value === '--inspect-text' || value.startsWith('--inspect-text='));
const inspectPrefix = inspectArg?.split('=').slice(1).join('=') ?? '';
if (inspectArg && (selected || checkWindows || !/^[a-zA-Z0-9_.-]{0,128}$/.test(inspectPrefix))) {
  throw new Error('Use --inspect-text[=prefix] with a document corpus, independently of --windows-ink.');
}
if (protectedSet && !checkWindows) {
  if (!inspectArg || !inspectPrefix) throw new Error('Use --' + protectedSet + ' with --windows-ink, or inspect one prefix after freezing the first run.');
  const { digest, lock, local, json } = await import('./' + protectedSet + '/paths.mjs');
  const baseline = json(new URL('./' + protectedSet + '/baseline.json', import.meta.url));
  if (baseline.lock !== digest(readFileSync(lock)) || baseline.references !== digest(readFileSync(local('manifest.json'))) ||
      (existsSync(local('browser-first.json')) && baseline.report !== digest(readFileSync(local('browser-first.json'))))) {
    throw new Error('The frozen ' + protectedSet + ' inputs or first result changed.');
  }
}
const inspectImages = process.argv.includes('--inspect-images');
if (inspectImages && (!inspectArg || !inspectPrefix || !(paired || blind || nativeWord))) {
  throw new Error('--inspect-images needs a paired corpus and --inspect-text=<prefix>.');
}
const publicDiagrams = process.argv.includes('--public-diagrams');
if (publicDiagrams && selected !== '--office-diagram') throw new Error('--public-diagrams needs --office-diagram');
const browser = process.argv.slice(2).find(arg => arg !== kindArg && arg !== inspectArg && arg !== '--inspect-images' && arg !== '--windows-ink' &&
  arg !== '--public-diagrams' && !options.includes(arg)) ?? [
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
  'C:/Program Files/Google/Chrome/Application/chrome.exe', '/usr/bin/chromium', '/usr/bin/google-chrome'
].find(existsSync);
if (!browser) throw new Error('Specify a Chromium browser executable.');
const artifactDir = resolve(here, '../artifacts', protectedSet ? 'current-' + protectedSet :
  blind ? 'current-office-blind' : paired ? 'current-office-paired' : nativeWord ? 'current-office-native-word' : '.');
mkdirSync(artifactDir, { recursive: true });
const inspectStem = inspectArg && options.find(arg => process.argv.includes(arg))?.slice(2);
const inspectBase = inspectArg && 'current-' + inspectStem + '-inspect' + (inspectPrefix ? '-' + inspectPrefix : '');
const inspectOut = inspectBase && join(artifactDir, inspectBase);
if (inspectImages) mkdirSync(inspectOut, { recursive: true });
// Both fixtures call checkedInputs() before exposing any file to the browser.
const corpus = protectedSet === 'office-classroom' ? (await import('./office-classroom/fixtures.mjs')).classroomCases(checkWindows) :
  protectedSet === 'office-validation' ? (await import('./office-validation/fixtures.mjs')).validationCases(checkWindows) :
  blind ? (await import('./office-blind/fixtures.mjs')).blindCases(checkWindows) :
  paired ? (await import('./office-paired/fixtures.mjs')).pairedCases(checkWindows) :
  teaching ? (await import('./office-external/fixtures.mjs')).teachingCases() :
  external ? (await import('./office-external/fixtures.mjs')).externalCases() :
  field ? (await import('./office-field/fixtures.mjs')).fieldCases() :
  samples ? (await import('./office-public/fixtures.mjs')).publicCases() :
  nativeWord ? officeCases(resolve(here, '../artifacts'), false, undefined, true) :
  holdout || suite || process.argv.includes('--office') ? officeCases(artifactDir, holdout || selected === '--office-style', kind) : null;
if (checkWindows && (!corpus || suite)) throw new Error('--windows-ink needs an Office document corpus');
if (inspectArg && !corpus) throw new Error('--inspect-text needs a corpus');
const fullSet = corpus && !inspectArg && !suite && !kind && !blind && !paired && !nativeWord ? options.find(arg => process.argv.includes(arg))?.slice(2) : null;
const renderer = fullSet ? rendererDigest() : null;
// Optional read-only probes of the existing hash-pinned SmartArt samples. The ordinary
// corpus reports and acceptance thresholds are never replaced by these focused checks.
const diagrams = new Map();
if (publicDiagrams) {
  diagrams.set('smartart-simple.pptx', (await import('./office-public/fixtures.mjs')).publicCases());
  const externalSet = (await import('./office-external/fixtures.mjs')).externalCases();
  diagrams.set('lo-Bar_List-ca6ca.pptx', externalSet);
  diagrams.set('lo-Bullet_Timeline_one_Event-6861d.pptx', externalSet);
}
const verifyInk = checkWindows ? windowsInkCheck(realpathSync(artifactDir)) : null;
// Corpus size checks walk their own evidence directory. A second browser
// removes transient files while that walk is in progress, so isolate its profile.
const profileParent = realpathSync(resolve(here, '../artifacts'));
const profile = mkdtempSync(join(profileParent, 'courseware-profile-'));
const prefix = '/' + randomUUID() + '/';
const result = Promise.withResolvers();
const server = createServer(async (req, res) => {
  try {
    if (!req.url.startsWith(prefix)) return res.writeHead(404).end();
    const part = req.url.slice(prefix.length);
    if (blind && req.method === 'GET' && part === 'offline-audit.js') {
      // No source URLs or document content are included in diagnostics.
      return res.writeHead(200, { 'Content-Type': 'application/javascript; charset=utf-8' }).end(
        "addEventListener('securitypolicyviolation', e => {" +
        "if (/^(?:https?:|file:|ftp:|wss?:|mailto:)/i.test(e.blockedURI)) fetch('blocked-link',{method:'POST'});" +
        "});");
    }
    if (blind && req.method === 'POST' && part === 'blocked-link') {
      result.reject(new Error('Document attempted an external request. Browser policy blocked it.'));
      return res.writeHead(204).end();
    }
    if (req.method === 'GET' && diagrams.has(part)) return await diagrams.get(part).serve(req, res, part);
    if (inspectImages && req.method === 'POST' && /^inspect\/[0-9a-z-]+\.(?:doc|ppt)x?-[0-9]{1,3}\.jpg$/.test(part) &&
        part.slice(8).startsWith(inspectPrefix)) {
      const chunks = [];
      let length = 0;
      for await (const chunk of req) {
        if ((length += chunk.length) > 8 * 1024 * 1024) throw new Error('Page exceeds diagnostic limit');
        chunks.push(chunk);
      }
      const bytes = Buffer.concat(chunks);
      if (bytes.length < 64 || bytes.readUInt16BE(0) !== 0xffd8) throw new Error('Expected page JPEG');
      writeFileSync(join(inspectOut, part.slice(8)), bytes);
      return res.writeHead(204).end();
    }
    const verify = verifyInk && req.method === 'POST' && /^office-ink\/([1-9]|[1-3][0-9]|40)$/.exec(part);
    if (verify) return await verifyInk(req, res, Number(verify[1]));
    if (corpus && part.startsWith('office/')) return await corpus.serve(req, res, part.slice(7));
    if (req.method === 'POST' && part === 'report') {
      let data = '';
      req.setEncoding('utf8');
      for await (const chunk of req) {
        data += chunk;
        if (data.length > (inspectArg ? 4 * 1024 * 1024 : corpus ? 512 * 1024 : 16384)) throw new Error('Report too long');
      }
      result.resolve(JSON.parse(data));
      return res.writeHead(204).end();
    }
    if (req.method !== 'GET') return res.writeHead(405).end();
    if (part === 'renderer.html') {
      const html = readFileSync(join(root, part), 'utf8')
        .replace('</head>', blind ? '<script src="offline-audit.js"></script></head>' : '</head>')
        .replace('</head>', checkWindows ? '<meta name="check-windows-ink"></head>' : '</head>')
        .replace('</head>', publicDiagrams ? '<meta name="check-public-diagrams"></head>' : '</head>')
        .replace('</body>', inspectArg ? '<script src="office-drawing-helpers.js"></script><script src="office-browser-cases.js"></script>' +
          '<script src="office-text-inspect.js" data-images="' + Number(inspectImages) +
          '" data-prefix="' + inspectPrefix + '"></script></body>' :
          suite ? scripts + '</body>' :
          (corpus ? '<script src="office-browser-cases.js"></script>' : '<script src="ggb-cases.js"></script>') +
          '<script src="courseware-browser-cases.js"></script></body>');
      return res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' }).end(html);
    }
    if (!corpus && part === 'ggb-cases.js') {
      return res.writeHead(200, { 'Content-Type': 'application/javascript; charset=utf-8' })
        .end(readFileSync(join(here, '..', 'shared', 'geometry', 'ggb-cases.js')));
    }
    if (part === 'x2t.wasm.gz') return res.writeHead(200, { 'Content-Type': 'application/gzip' }).end(readFileSync(join(root, part)));
    if (!/^[a-z0-9_.-]+\.js$/i.test(part)) return res.writeHead(404).end();
    const diagnostic = inspectArg && ['office-drawing-helpers.js', 'office-text-inspect.js'].includes(part);
    const contents = readFileSync(join(diagnostic || part === suite || part === extra || ['courseware-browser-cases.js', 'office-browser-cases.js'].includes(part) ? here : root, part));
    res.writeHead(200, { 'Content-Type': 'application/javascript; charset=utf-8' }).end(contents);
  } catch (error) {
    res.writeHead(400).end();
    result.reject(error);
  }
});
let child;
const timer = setTimeout(() => result.reject(new Error('Browser check timed out')), corpus ? 600000 : 90000);
try {
  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  const url = 'http://127.0.0.1:' + server.address().port + prefix + 'renderer.html';
  child = spawn(browser, ['--headless=new', '--user-data-dir=' + profile, '--disable-background-networking',
    '--no-proxy-server', '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1',
    '--no-default-browser-check', '--no-first-run', '--disable-sync', url], { windowsHide: true, stdio: 'ignore' });
  child.on('error', result.reject);
  child.once('exit', code => result.reject(new Error('Browser exited before the report: ' + code)));
  const report = await result.promise;
  console.log(report.browser);
  for (const name of report.passed) console.log('PASS', name);
  if (inspectArg) {
    if (!report.inspect?.length || report.error) throw new Error(report.error ?? 'No matching documents');
    const path = inspectOut + '.json';
    writeFileSync(path, JSON.stringify(report.inspect, null, 2) + '\n');
    console.log('Diagnostic counts only. No acceptance reports updated.', path);
    console.table(report.inspect.map(({ name, count, expected, length, reference, extra, sources, overlap, recall }) =>
      ({ name, count, expected, length, reference, extra, explained: Object.values(sources).reduce((a, b) => a + b, 0), overlap,
        recall: recall.toFixed(3) })));
  } else if (corpus && !suite && report.office) corpus.summarize(report.office, report.browser);
  if (report.error) throw new Error(report.error);
  if (checkWindows) {
    const verified = report.office?.filter(row => row.windowsInk === true) ?? [];
    console.log('Independent Windows ink verification', verified.length, 'documents,',
      verified.reduce((sum, row) => sum + row.received, 0), 'pages');
    if (!verified.length || verified.length !== report.office.length) throw new Error('Incomplete Windows ink verification');
  }
  if (corpus && !suite && !inspectArg && !report.office) throw new Error('Office corpus did not run');
  if (fullSet) recordOfficeRun(fullSet, renderer, report.browser);
  console.log(report.passed.length + ' browser checks passed');
} finally {
  clearTimeout(timer);
  server.closeAllConnections();
  server.close();
  if (child?.pid && child.exitCode === null && child.signalCode === null) {
    const exited = once(child, 'exit');
    child.kill();
    await exited;
  }
  // Only the fresh, uniquely named test profile can be removed. Never touch a user's browser profile.
  if (realpathSync(profile) === profile && profile.startsWith(profileParent + sep + 'courseware-profile-')) {
    rmSync(profile, { recursive: true, maxRetries: 8, retryDelay: 250 });
  }
}
