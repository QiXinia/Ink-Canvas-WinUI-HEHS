// Run after generating capacity fixtures with tools/pdf-capacity-fixtures.py, or pass --tiles for synthetic tile fixtures.
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { createReadStream, existsSync, mkdtempSync, readFileSync, rmSync, statSync } from 'node:fs';
import { createServer } from 'node:http';
import { createRequire } from 'node:module';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const assets = fileURLToPath(new URL('../harmony/entry/src/main/resources/rawfile/pdf-fallback/', import.meta.url));
const fixtures = fileURLToPath(new URL('../artifacts/current-pdf-capacity/', import.meta.url));
const tileMode = process.argv[2] === '--tiles';
const shell = tileMode ? '/pdf-tile.html' : '/';
const browser = process.argv[tileMode ? 3 : 2] ?? [
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
  'C:/Program Files/Google/Chrome/Application/chrome.exe', '/usr/bin/chromium',
].find(existsSync);
assert(browser, 'Pass the path to Chromium or Edge');

const documents = new Map([
  ['873de985-ed11-4915-9d95-1af912cdb4ac', { file: 'size-200-mib.pdf', pages: 2, title: 'Ink Canvas 200 MiB' }],
  ['3de41693-6d66-44ce-944b-b3cd4b629988', { file: 'pages-2000.pdf', pages: 2000, title: 'Ink Canvas 2000 pages' }],
]);
for (const doc of tileMode ? [] : documents.values()) {
  doc.path = join(fixtures, doc.file);
  assert(existsSync(doc.path), 'Run python tools/pdf-capacity-fixtures.py generate first');
  doc.bytes = statSync(doc.path).size;
  doc.read = 0;
  doc.requests = 0;
}
const restricted = new Map((tileMode ? [] : [
  ['31a253b4-15c5-4d33-9380-9205808c20b4', 'encrypted-annotate.pdf'],
  ['44a7248c-746d-44b5-8296-b196e170109a', 'encrypted-read-only.pdf'],
]).map(([id, name]) => [id, readFileSync(join(fixtures, name))]));
const tileDocuments = new Map();
if (tileMode) {
  const require = createRequire(import.meta.url);
  const { PDFDocument, PDFName, StandardFonts, rgb, degrees, pushGraphicsState, popGraphicsState,
    concatTransformationMatrix, drawObject } = require(join(assets, '../courseware/pdf-lib.min.js'));
  for (let turns = 0; turns <= 6; turns++) {
    const doc = await PDFDocument.create({ updateMetadata: false });
    const page = doc.addPage([320, 240]);
    page.setRotation(degrees((turns % 4) * 90));
    if (turns !== 6) {
      const font = await doc.embedFont(StandardFonts.Helvetica);
      page.drawText('Crop this PDF text', { x: 63, y: 144, size: 15, font, color: rgb(.08, .1, .2) });
      page.drawText('Thin vector lines', { x: 142, y: 88, size: 10, font, color: rgb(.1, .08, .08) });
      page.drawRectangle({ x: 47, y: 61, width: 88, height: 72, color: rgb(.07, .28, .89), opacity: .42 });
      page.drawRectangle({ x: 187, y: 92, width: 68, height: 65, color: rgb(.92, .16, .12), opacity: .63 });
      page.drawLine({ start: { x: 64, y: 71 }, end: { x: 243, y: 164 }, thickness: .24, color: rgb(.06, .06, .06) });
      page.drawRectangle({ x: 11, y: 207, width: 25, height: 24, color: rgb(.04, .67, .19) });
    }
    if (turns === 4) doc.addPage([200, 100]);
    if (turns === 5) {
      const size = 3000;
      const resource = doc.context.register(doc.context.flateStream(new Uint8Array(size * size).fill(94), {
        Type: 'XObject', Subtype: 'Image', Width: size, Height: size, ColorSpace: 'DeviceGray', BitsPerComponent: 8
      }));
      const key = PDFName.of('OversizedBitmap');
      page.node.setXObject(key, resource);
      page.pushOperators(pushGraphicsState(), concatTransformationMatrix(100, 0, 0, 100, 52, 70), drawObject(key), popGraphicsState());
    }
    const id = 'cc67890f-1ff5-4b01-915a-' + String(turns).padStart(12, '0');
    tileDocuments.set(id, Buffer.from(await doc.save({ updateFieldAppearances: false })));
  }
}
const unreadableId = '115b33bb-9acc-4b98-932c-861cf2c8a222';
const test = `
import { getDocument, GlobalWorkerOptions } from './pdfjs/pdf.min.mjs';
import { loadPdfRanges } from './range-source.js';
const documents = ${JSON.stringify([...documents].map(([id, d]) => [id, d.bytes, d.pages, d.title]))};
const restricted = ${JSON.stringify([...restricted].map(([id, bytes]) => [id, bytes.length]))};
const options = {
  standardFontDataUrl: new URL('pdfjs/standard_fonts/', location.href).href,
  useWorkerFetch: false,
};
GlobalWorkerOptions.workerSrc = new URL('pdfjs/pdf.worker.min.mjs', location.href).href;
async function requestBoard(command, payload, expectFailure = false) {
  const reader = globalThis.pdfReader;
  const serial = reader.start(command, 'test-board', payload);
  try {
    while (reader.status(serial) === 'pending') await new Promise(resolve => setTimeout(resolve, 15));
    const ok = reader.status(serial) === 'ok';
    if (expectFailure) {
      if (ok) throw new Error('Invalid board operation was accepted');
      return;
    }
    if (!ok) throw new Error('Board operation failed: ' + command);
    const result = JSON.parse(reader.take(serial, 0, 1024));
    if (command !== 'boardPage' || !result.size) return result;
    const bytes = new Uint8Array(result.size);
    for (let start = 0; start < bytes.length; start += 4096) {
      const encoded = reader.takeBytes(serial, start, 4096);
      const block = Uint8Array.from(atob(encoded), char => char.charCodeAt(0));
      if (block.length !== Math.min(4096, bytes.length - start)) throw new Error('Short vector page');
      bytes.set(block, start);
    }
    return bytes;
  } finally {
    reader.clear(serial);
    if (reader.takeBytes(serial, 0, 1)) throw new Error('Released board result is still readable');
  }
}

async function testBoardImport(id, length, pages, title) {
  const index = pages - 1;
  const opened = await requestBoard('openBoardRange', { id, length, indices: [index] });
  if (opened.status !== 'opened' || opened.count !== pages || opened.sizes) throw new Error('Invalid board page count');
  const limit = 24 * 1024 * 1024;
  try {
    await requestBoard('page', index, true);
    await requestBoard('readInk', null, true);
    await requestBoard('boardPage', { index: 0, turns: 0, limit }, true);
    await requestBoard('boardPage', { index, turns: 4, limit }, true);
    await requestBoard('boardPage', { index, turns: 0, limit: limit + 1 }, true);
    const tiny = await requestBoard('boardPage', { index, turns: 0, limit: 10 });
    if (tiny.size !== 0) throw new Error('Board byte budget was not observed');
    for (const turns of [0, 1]) {
      const part = await requestBoard('boardPage', { index, turns, limit });
      if (!part.length || part.length > 65536 || !(await globalThis.pdfEditableInk.validateBoardPage(part)).ok) {
        throw new Error('Invalid passive page for ' + title);
      }
      const single = getDocument({ ...options, data: part });
      try {
        const pdf = await single.promise;
        const page = await pdf.getPage(1);
        const content = (await page.getTextContent()).items.map(item => item.str).join(' ');
        if (pdf.numPages !== 1 || page.rotate !== 90 * turns || !content.includes(title + ' - page ' + pages) ||
            (await pdf.getAttachments()) != null) throw new Error('Wrong vector contents for ' + title);
      } finally { await single.destroy(); }
    }
    for (const [lockedId, lockedSize] of restricted) {
      const replacement = await requestBoard('openBoardRange', { id: lockedId, length: lockedSize, indices: [0] });
      if (replacement.status !== 'password') throw new Error('Protected board source was not refused');
      await requestBoard('boardPage', { index, turns: 0, limit }, true);
      await requestBoard('boardPage', { index: 0, turns: 0, limit }, true);
    }
    await requestBoard('openBoardRange', { id, length, indices: [] }, true);
    await requestBoard('openBoardRange', { id, length, indices: [-1] }, true);
  } finally { await requestBoard('close'); }
  await requestBoard('boardPage', { index, turns: 0, limit }, true);
}
try {
  for (const [id, bytes, pages, title] of documents) {
    await testBoardImport(id, bytes, pages, title);
    const task = loadPdfRanges(options, id, bytes);
    try {
      const pdf = await task.promise;
      if (pdf.numPages !== pages) throw new Error('Incorrect page count: ' + title);
      for (const index of [1, pages]) {
        const page = await pdf.getPage(index);
        const { items } = await page.getTextContent();
        if (!items.map(item => item.str).join(' ').includes(title + ' - page ' + index)) {
          throw new Error('Incorrect page text: ' + title + ' page ' + index);
        }
        const viewport = page.getViewport({ scale: 0.4 });
        const canvas = document.createElement('canvas');
        canvas.width = Math.ceil(viewport.width);
        canvas.height = Math.ceil(viewport.height);
        await page.render({ canvas, viewport }).promise;
        const pixels = canvas.getContext('2d').getImageData(0, 0, canvas.width, canvas.height).data;
        if (!pixels.some((value, pos) => pos % 4 === 0 && value < 225)) throw new Error('Blank rendered page');
      }
    } finally {
      await task.destroy();
    }
  }
  let timedOut = false;
  const broken = loadPdfRanges(options, ${JSON.stringify(unreadableId)}, 1024);
  try {
    await Promise.race([
      broken.promise,
      new Promise((_, reject) => setTimeout(() => { timedOut = true; reject(new Error('Range failure not propagated')); }, 5000))
    ]);
    throw new Error('Short range was accepted');
  } catch (error) {
    if (timedOut || error.message === 'Short range was accepted') throw error;
  } finally {
    await broken.destroy();
  }
  await fetch('/result', { method: 'POST', body: 'PASS PDF ranges, rendering, selected vector pages, rotation, protected replacement isolation and truncated reads' });
} catch (error) {
  await fetch('/result', { method: 'POST', body: 'FAIL ' + (error.stack || String(error)) });
}
`;

const tileTest = tileMode ?
  `const documents = ${JSON.stringify([...tileDocuments].map(([id, pdf], index) => ({ id, length: pdf.length, turns: index })))};\n` +
    readFileSync(new URL('../parity/harmony-board-pdf-tile-browser.mjs', import.meta.url), 'utf8') : '';

const result = Promise.withResolvers();
const server = createServer(async (request, response) => {
  const path = request.url;
  if (path === '/result' && request.method === 'POST') {
    request.setEncoding('utf8');
    let report = '';
    for await (const chunk of request) report += chunk;
    response.writeHead(204).end();
    result.resolve(report);
    return;
  }
  if (path === shell) {
    const entry = join(assets, tileMode ? 'pdf-tile.html' : 'board.html');
    const html = readFileSync(entry, 'utf8').replace('</head>', '<script type="module" src="test.js"></script></head>');
    return response.writeHead(200, { 'Content-Type': 'text/html' }).end(html);
  }
  if (!tileMode && (path === '/pdf-lib.min.js' || path === '/pdf-editable-ink.js')) {
    return response.writeHead(200, { 'Content-Type': 'text/javascript' })
      .end(readFileSync(join(assets, '../courseware', path.slice(1))));
  }
  if (path === '/test.js') return response.writeHead(200, { 'Content-Type': 'text/javascript' }).end(tileMode ? tileTest : test);
  if (tileMode && path.startsWith('/reference/') && tileDocuments.has(path.slice(11))) {
    return response.writeHead(200, { 'Content-Type': 'application/pdf' }).end(tileDocuments.get(path.slice(11)));
  }
  const range = /^\/source\/([0-9a-f-]+)\/(\d+)\/(\d+)$/.exec(path);
  if (range) {
    if (!tileMode && range[1] === unreadableId) return response.writeHead(200).end('too short');
    const doc = tileMode ? undefined : documents.get(range[1]);
    const begin = Number(range[2]);
    const length = Number(range[3]);
    const locked = tileMode ? tileDocuments.get(range[1]) : restricted.get(range[1]);
    if (locked && length > 0 && length <= 512 * 1024 && begin + length <= locked.length) {
      return response.writeHead(200, { 'Content-Type': 'application/octet-stream' }).end(locked.subarray(begin, begin + length));
    }
    if (!doc || length <= 0 || length > 512 * 1024 || begin + length > doc.bytes) return response.writeHead(416).end();
    doc.read += length;
    doc.requests++;
    const stream = createReadStream(doc.path, { start: begin, end: begin + length - 1 });
    response.on('close', () => stream.destroy());
    stream.on('error', () => response.destroy());
    stream.pipe(response.writeHead(200, { 'Content-Type': 'application/octet-stream', 'Cache-Control': 'no-store' }));
    return;
  }
  const scriptPaths = tileMode ? ['/pdf-tile.js'] : ['/reader.js', '/secure-ink.js'];
  if (!scriptPaths.includes(path) && !/^\/(?:range-source\.js|limits\.js|pdfjs\/[A-Za-z0-9_-]+(?:\/[A-Za-z0-9_-]+)*\.[A-Za-z0-9_.-]+)$/.test(path)) {
    return response.writeHead(404).end();
  }
  const file = join(assets, path.slice(1));
  if (!existsSync(file)) return response.writeHead(404).end();
  const mime = /\.m?js$/.test(file) ? 'text/javascript' : file.endsWith('.wasm') ? 'application/wasm' : 'application/octet-stream';
  response.writeHead(200, { 'Content-Type': mime }).end(readFileSync(file));
});

const temp = resolve(tmpdir());
const profile = mkdtempSync(join(temp, 'inkcanvas-pdf-range-check-'));
let child;
const timeout = setTimeout(() => result.reject(new Error('PDF range regression timed out')), 45000);
try {
  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  child = spawn(browser, [
    '--headless=new', '--disable-background-networking', '--no-proxy-server',
    '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1', '--no-first-run', '--disable-sync',
    '--user-data-dir=' + profile, 'http://127.0.0.1:' + server.address().port + shell
  ], { windowsHide: true, stdio: 'ignore' });
  child.on('error', result.reject);
  child.once('exit', code => result.reject(new Error('Browser exited before reporting: ' + code)));
  const report = await result.promise;
  assert(report.startsWith('PASS'), report);
  console.log(report);
  if (!tileMode) {
    const large = documents.values().next().value;
    assert(large.read > 0 && large.read < 8 * 1024 * 1024, '200 MiB fixture was read eagerly');
    for (const doc of documents.values()) console.log(`${doc.file}: rendered first and last pages, read ${doc.read}/${doc.bytes} bytes in ${doc.requests} requests`);
  }
} finally {
  clearTimeout(timeout);
  if (child && child.exitCode === null && child.pid) {
    const closed = once(child, 'exit');
    child.kill();
    await closed;
  }
  server.closeAllConnections();
  server.close();
  assert.equal(dirname(profile), temp);
  rmSync(profile, { recursive: true, force: true, maxRetries: 6, retryDelay: 150 });
}
