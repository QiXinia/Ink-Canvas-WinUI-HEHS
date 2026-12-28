import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { appendFileSync, copyFileSync, createReadStream, existsSync, mkdtempSync, readFileSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { once } from 'node:events';

const root = fileURLToPath(new URL('../harmony/entry/src/main/resources/rawfile/pdf-fallback/', import.meta.url));
const protectedCheck = process.argv.includes('--protected');
const capacityCheck = process.argv.includes('--capacity');
const fixtures = fileURLToPath(new URL('../artifacts/current-pdf-capacity/', import.meta.url));
if (protectedCheck) assert(existsSync(join(fixtures, 'encrypted-annotate.pdf')),
  'Generate the controlled PDF fixtures with tools/pdf-capacity-fixtures.py first');
const browser = process.argv.slice(2).find(arg => !arg.startsWith('--')) ?? [
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
  'C:/Program Files/Google/Chrome/Application/chrome.exe', '/usr/bin/chromium',
].find(existsSync);
assert(browser, 'Pass the path to Chromium or Edge');

const rangeCases = new Map(!capacityCheck ? [] : [
  ['dccf03b6-57eb-4591-adfc-74426559884d', { file: 'size-200-mib.pdf', pages: 2 }],
  ['085efec1-5343-4ade-adbb-afff53f27581', { file: 'pages-2000.pdf', pages: 2000 }],
  ['46dedf44-de9d-437e-8dcc-fa3bee61b456', { file: 'encrypted-annotate.pdf', pages: 2, password: 'InkCanvas-PDF-fixture-user' }],
]);
for (const entry of rangeCases.values()) {
  entry.path = join(fixtures, entry.file);
  entry.length = statSync(entry.path).size;
  entry.read = 0;
  entry.output = entry.path.replace(/\.pdf$/, '-saved.pdf');
}

const stream = text => `<< /Length ${text.length} >>\nstream\n${text}\nendstream`;
const objects = [
  '<< /Type /Catalog /Pages 2 0 R /Outlines 8 0 R >>',
  '<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>',
  '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 400] /Resources << /Font << /F1 5 0 R >> >> /Contents 6 0 R >>',
  '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 300] /Rotate 90 /Resources << /Font << /F1 5 0 R >> >> /Contents 7 0 R >>',
  '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>',
  stream('BT /F1 20 Tf 34 330 Td (Offline PDF page one) Tj ET\n1 0 0 rg 60 90 120 140 re f'),
  stream('BT /F1 20 Tf 34 230 Td (Offline PDF page two) Tj ET\n0 0 1 rg 100 60 120 150 re f'),
  '<< /Type /Outlines /First 9 0 R /Last 9 0 R /Count 1 >>',
  '<< /Title (Second page) /Parent 8 0 R /Dest [4 0 R /Fit] >>',
];
let pdf = '%PDF-1.4\n';
const offsets = objects.map((body, i) => {
  const start = pdf.length;
  pdf += `${i + 1} 0 obj\n${body}\nendobj\n`;
  return start;
});
pdf += `xref\n0 ${offsets.length + 1}\n0000000000 65535 f \n` +
  offsets.map(n => String(n).padStart(10, '0') + ' 00000 n \n').join('') +
  `trailer\n<< /Root 1 0 R /Size ${offsets.length + 1} >>\nstartxref\n${pdf.length}\n%%EOF\n`;

const check = 'const protectedCheck = ' + JSON.stringify(protectedCheck) + ';\nconst rangeCases = ' +
  JSON.stringify([...rangeCases].map(([id, doc]) => ({ id, length: doc.length, pages: doc.pages, password: doc.password ?? '' }))) + ';\n' + String.raw`
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
const require = (value, message) => { if (!value) throw new Error(message); };
try {
  const input = await (await fetch('/fixture.pdf')).arrayBuffer();
  const bytes = new Uint8Array(input);
  const reader = window.pdfReader;
  require(reader?.begin(bytes.length), 'Reader did not accept a local PDF');
  require(reader.append(btoa(String.fromCharCode(...bytes.subarray(0, 137)))), 'First chunk rejected');
  require(reader.append(btoa(String.fromCharCode(...bytes.subarray(137)))), 'Second chunk rejected');
  async function request(operation, value, expectError = false, revision = false) {
    const id = reader.start(operation, 'check', value);
    while (reader.status(id) === 'pending') await sleep(20);
    if (expectError) {
      require(reader.status(id) === 'error', operation + ' should have been denied');
      reader.clear(id);
      return null;
    }
    require(reader.status(id) === 'ok', operation + ' failed');
    let text = '';
    for (let offset = 0; ; offset += 196608) {
      const part = reader.take(id, offset, 196608);
      text += part;
      if (part.length < 196608) break;
    }
    const response = JSON.parse(text);
    if (operation === 'saveInk') {
      const data = new Uint8Array(response.size);
      for (let offset = 0; offset < data.length; offset += 196608) {
        const bytes = Uint8Array.from(atob(reader.takeBytes(id, offset, Math.min(196608, data.length - offset))),
          ch => ch.charCodeAt(0));
        data.set(bytes, offset);
      }
      reader.clear(id);
      return revision ? { data, sourceSize: response.sourceSize } : data;
    }
    reader.clear(id);
    return response;
  }
  const opened = await request('open', '');
  require(opened.status === 'opened' && opened.editable, 'Unencrypted PDF open failed');
  require(JSON.stringify(opened.sizes) === '[[300,400],[300,400]]', 'Rotated page geometry changed');
  for (const index of [0, 1]) {
    const jpeg = await request('page', index);
    const pixelsJpeg = Uint8Array.from(atob(jpeg), character => character.charCodeAt(0));
    const image = await createImageBitmap(new Blob([pixelsJpeg], { type: 'image/jpeg' }));
    require(image.width === 1350 && image.height === 1800, 'Rendered page dimensions changed');
    const canvas = new OffscreenCanvas(image.width, image.height);
    const context = canvas.getContext('2d');
    context.drawImage(image, 0, 0);
    const pixels = context.getImageData(0, 0, image.width, image.height).data;
    const channel = index === 0 ? 0 : 2;
    let colored = 0;
    for (let offset = 0; offset < pixels.length; offset += 4) {
      if (pixels[offset + channel] > 160 && pixels[offset + (2 - channel)] < 55) colored++;
    }
    require(colored > 100000, 'Rendered page lost its colored region');
    image.close();
  }
  const outline = await request('outline');
  require(outline[0]?.page === 1 && outline[0]?.title === 'Second page', 'Outline target changed');
  const matches = await request('search', { term: 'page two', serial: 1 });
  require(matches.length === 1 && matches[0].page === 1 && matches[0].boxes.length === 1, 'Search or page highlight failed');
  await request('close');
  require(reader.begin(4) && reader.append('bm90IQ=='), 'Invalid sample transfer failed');
  require((await request('open', '')).status === 'invalid', 'Invalid PDF was not rejected');
  let result = 'PASS PDF transfer, page rendering, rotation, outline, search and invalid input';
  function upload(data) {
    require(reader.begin(data.length), 'PDF upload start failed');
    for (let offset = 0; offset < data.length; offset += 8192) {
      require(reader.append(btoa(String.fromCharCode(...data.subarray(offset, offset + 8192)))), 'Chunk failed');
    }
  }
  if (protectedCheck) {
    const password = 'InkCanvas-PDF-fixture-user';
    const allowed = new Uint8Array(await (await fetch('/allowed.pdf')).arrayBuffer());
    upload(allowed);
    require((await request('open', '')).status === 'password', 'Expected the original password to be required');
    upload(allowed);
    const authorized = await request('open', password);
    require(authorized.encrypted && authorized.canAnnotate && !authorized.canCopy, 'Fixture permissions changed');
    require((await request('readInk')).length === 0, 'Fixture already contains ink');
    upload(new TextEncoder().encode(JSON.stringify([
      { page: 0, color: 4294901760, width: 6, points: [200, 270, 260, 310, 340, 340] },
    ])));
    const annotated = await request('saveInk');
    await request('close');
    upload(annotated);
    require((await request('open', 'invalid QA password')).status === 'password', 'Saved PDF accepted the wrong password');
    upload(annotated);
    require((await request('open', password)).canAnnotate, 'Saved PDF did not reopen with original permissions');
    const stillPainted = await request('page', 0);
    const recovered = await request('readInk');
    require(recovered.length === 1 && recovered[0].page === 0 && recovered[0].color === 4294901760,
      'Editable Ink was not restored');
    require(Math.abs(recovered[0].points[0] - 200) < 0.01, 'Ink coordinates changed');
    require((await request('page', 0)) !== stillPainted, 'Recovered Ink is still painted into the background');
    upload(new TextEncoder().encode('[]'));
    const erased = await request('saveInk');
    await request('close');
    upload(erased);
    require((await request('open', password)).encrypted && (await request('readInk')).length === 0,
      'Erasing Ink weakened protection or failed');
    await request('close');
    const denied = new Uint8Array(await (await fetch('/readonly.pdf')).arrayBuffer());
    upload(denied);
    const readOnly = await request('open', password);
    require(readOnly.encrypted && !readOnly.canAnnotate && !readOnly.canCopy, 'Read-only fixture was made editable');
    upload(new TextEncoder().encode('[]'));
    await request('saveInk', null, true);
    await request('close');
    await fetch('/annotated', { method: 'POST', body: annotated });
    result += '\nPASS encrypted Ink, original permission checks, reopening, background masking and erasing';
  }
  for (const { id, length, pages, password } of rangeCases) {
    const reply = await request('openRange', { id, length, password });
    require(reply.sizes?.length === pages && reply.canAnnotate, 'Range edit could not open');
    upload(new TextEncoder().encode('[]'));
    const unchanged = await request('saveInk', null, false, true);
    require(unchanged.sourceSize === length && unchanged.data.length === 0, 'No-change save serialized a revision');
    const page = password ? 0 : pages - 1;
    upload(new TextEncoder().encode(JSON.stringify([{ page, color: 4294901760, width: 6, points: [200, 270, 260, 310] }])));
    const save = await request('saveInk', null, false, true);
    require(save.sourceSize === length && save.data.length > 0 && save.data.length < 32768, 'Save transferred more than the ink revision');
    await request('close');
    const staged = await fetch('/revision/' + id, { method: 'POST', body: save.data });
    require(staged.ok, 'Host did not append the revision');
    const reopened = await request('openRange', { id, length: length + save.data.length, password });
    require(reopened.sizes?.length === pages && reopened.encrypted === !!password, 'Saved document did not reopen');
    const ink = await request('readInk');
    require(ink.length === 1 && ink[0].page === page, 'Last-page Ink was not editable after save');
    if (password) {
      upload(new TextEncoder().encode('[]'));
      const erased = await request('saveInk', null, false, true);
      require(erased.data.length > 0 && erased.sourceSize === length + save.data.length, 'Deletion did not append a revision');
      const accepted = await fetch('/erase/' + id, { method: 'POST', body: erased.data });
      require(accepted.ok, 'Host did not append the deletion');
      await request('close');
      const deleted = await request('openRange', { id, length: erased.sourceSize + erased.data.length, password });
      require(deleted.encrypted && (await request('readInk')).length === 0, 'Deleted Ink was restored or encryption was lost');
    }
    await request('close');
  }
  if (rangeCases.length) result += '\nPASS 200 MiB and 2,000-page ink saves, encrypted revision and editable reopen';
  await fetch('/result', { method: 'POST', body: result });
} catch (error) {
  await fetch('/result', { method: 'POST', body: 'FAIL ' + error.stack });
}
`;

const result = Promise.withResolvers();
const server = createServer(async (req, res) => {
  const path = req.url;
  const source = /^\/source\/([0-9a-f-]+)\/(\d+)\/(\d+)$/.exec(path);
  if (source && req.method === 'GET') {
    const doc = rangeCases.get(source[1]);
    const start = Number(source[2]);
    const length = Number(source[3]);
    if (!doc || length < 1 || length > 512 * 1024 || start + length > doc.length) return res.writeHead(416).end();
    doc.read += length;
    res.writeHead(200, { 'Content-Type': 'application/octet-stream', 'Content-Length': length });
    createReadStream(doc.path, { start, end: start + length - 1 }).pipe(res);
    return;
  }
  if ((path.startsWith('/revision/') || path.startsWith('/erase/')) && req.method === 'POST') {
    const erase = path.startsWith('/erase/');
    const doc = rangeCases.get(path.split('/').at(-1));
    if (!doc) return res.writeHead(404).end();
    const buffers = [];
    let size = 0;
    for await (const buffer of req) {
      if ((size += buffer.length) > 32768) return res.writeHead(413).end();
      buffers.push(buffer);
    }
    const output = erase ? doc.output.replace(/-saved\.pdf$/, '-erased.pdf') : doc.output;
    copyFileSync(doc.path, output);
    appendFileSync(output, Buffer.concat(buffers));
    if (!erase) {
      doc.readBeforeReopen = doc.read;
      doc.revision = size;
    }
    doc.path = output;
    doc.length += size;
    return res.writeHead(204).end();
  }
  if (path === '/result' && req.method === 'POST') {
    req.setEncoding('utf8');
    let text = '';
    for await (const chunk of req) text += chunk;
    res.writeHead(204).end();
    result.resolve(text);
    return;
  }
  if (path === '/fixture.pdf') return res.writeHead(200, { 'Content-Type': 'application/pdf' }).end(pdf);
  if (protectedCheck && path === '/annotated' && req.method === 'POST') {
    const data = [];
    let length = 0;
    for await (const chunk of req) {
      if ((length += chunk.length) > 1024 * 1024) return res.writeHead(413).end();
      data.push(chunk);
    }
    writeFileSync(join(fixtures, 'harmony-reader-annotated.pdf'), Buffer.concat(data));
    return res.writeHead(204).end();
  }
  if (protectedCheck && (path === '/allowed.pdf' || path === '/readonly.pdf')) {
    const filename = path === '/allowed.pdf' ? 'encrypted-annotate.pdf' : 'encrypted-read-only.pdf';
    return res.writeHead(200, { 'Content-Type': 'application/pdf' }).end(readFileSync(join(fixtures, filename)));
  }
  if (path === '/check.js') return res.writeHead(200, { 'Content-Type': 'text/javascript' }).end(check);
  if (path === '/reader.html') {
    return res.writeHead(200, { 'Content-Type': 'text/html' }).end(
      readFileSync(join(root, 'reader.html'), 'utf8').replace('</head>', '<script type="module" src="check.js"></script></head>'));
  }
  if (!/^\/(?:(?:reader|limits|secure-ink|range-source)\.js|pdfjs\/[a-zA-Z0-9_/-]+(?:\.[a-zA-Z0-9_-]+)+)$/.test(path)) {
    return res.writeHead(404).end();
  }
  const filename = join(root, path.slice(1));
  if (!existsSync(filename)) return res.writeHead(404).end();
  const type = /\.(?:m?js)$/.test(filename) ? 'text/javascript' :
    filename.endsWith('.wasm') ? 'application/wasm' : 'application/octet-stream';
  res.writeHead(200, { 'Content-Type': type }).end(readFileSync(filename));
});

const temporaryRoot = resolve(tmpdir());
const profile = mkdtempSync(join(temporaryRoot, 'inkcanvas-pdf-check-'));
let child;
const timeout = setTimeout(() => result.reject(new Error('Local PDF renderer timed out')), 45000);
try {
  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  child = spawn(browser, ['--headless=new', '--disable-background-networking', '--no-proxy-server',
    '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1', '--no-first-run', '--disable-sync',
    '--user-data-dir=' + profile, `http://127.0.0.1:${server.address().port}/reader.html`],
  { windowsHide: true, stdio: 'ignore' });
  child.on('error', result.reject);
  child.once('exit', code => result.reject(new Error('Browser exited before the report: ' + code)));
  const report = await result.promise;
  assert(report.startsWith('PASS'), report);
  for (const doc of rangeCases.values()) {
    assert(doc.revision && doc.readBeforeReopen < 8 * 1024 * 1024, doc.file + ' was read eagerly while saving');
    console.log(`${doc.file}: read ${doc.readBeforeReopen} bytes before reopening, wrote a ${doc.revision}-byte revision`);
  }
  console.log(report);
} finally {
  clearTimeout(timeout);
  if (child && child.exitCode === null && child.pid) {
    const closed = once(child, 'exit');
    child.kill();
    await closed;
  }
  server.closeAllConnections();
  server.close();
  assert.equal(dirname(profile), temporaryRoot);
  rmSync(profile, { recursive: true, force: true, maxRetries: 6, retryDelay: 150 });
}
