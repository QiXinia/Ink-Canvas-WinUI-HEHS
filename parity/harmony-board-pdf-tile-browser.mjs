import { AnnotationMode, getDocument } from './pdfjs/pdf.min.mjs';
import { observeOperatorErrors } from './pdf-tile.js';

// tools/check-harmony-pdf-ranges.mjs --tiles serves synthetic files and supplies their IDs.
const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
const check = (value, detail) => { if (!value) throw new Error(detail); };
const api = window.pdfBoardTile;

async function request(command, args, expected = 'ok') {
  const serial = api.start(command, args);
  const end = performance.now() + 7000;
  while (api.status(serial) === 'pending' && performance.now() < end) await wait(10);
  if (expected === 'ok') {
    check(api.status(serial) === 'ok', 'Tile command failed ' + command);
    return [serial, JSON.parse(api.take(serial))];
  }
  const status = api.status(serial);
  check(status === expected && !api.bytes(serial, 0, 1), `Expected ${command} ${expected} with no bytes, received ${status}`);
  api.clear(serial);
  return [];
}

function canvas(width, height) {
  const surface = document.createElement('canvas');
  surface.width = width;
  surface.height = height;
  return surface;
}

async function reference(page, scale) {
  const viewport = page.getViewport({ scale });
  const surface = canvas(viewport.width, viewport.height);
  await page.render({ canvas: surface, canvasContext: surface.getContext('2d', { alpha: false }), viewport,
    annotationMode: AnnotationMode.DISABLE, background: '#ffffff' }).promise;
  return surface;
}

function compare(left, right, width, height) {
  const first = left.getContext('2d').getImageData(0, 0, width, height).data;
  const second = right.getContext('2d').getImageData(0, 0, width, height).data;
  let delta = 0;
  let changedPixels = 0;
  let drawn = 0;
  let blended = 0;
  for (let i = 0; i < first.length; i += 4) {
    let pixelDelta = 0;
    for (let channel = 0; channel < 3; channel++) pixelDelta += Math.abs(first[i + channel] - second[i + channel]);
    delta += pixelDelta;
    if (pixelDelta > 0) changedPixels++;
    if (first[i] < 100 && first[i + 1] < 100 && first[i + 2] < 100) drawn++;
    if (first[i] > 120 && first[i] < 200 && first[i + 2] > 230 && first[i + 1] < 220) blended++;
  }
  return { error: delta / (width * height * 3), changedPixels, drawn, blended };
}

async function tile(crop) {
  const [serial, metadata] = await request('render', crop);
  try {
    check(metadata.width === crop.width && metadata.height === crop.height && metadata.size >= 24 &&
      metadata.size <= 18 * 1024 * 1024, 'Invalid PNG tile response');
    const output = new Uint8Array(metadata.size);
    for (let offset = 0; offset < output.length; offset += 4096) {
      const length = Math.min(4096, output.length - offset);
      const chunk = atob(api.bytes(serial, offset, length));
      check(chunk.length === length, 'Invalid PNG chunk');
      for (let i = 0; i < chunk.length; i++) output[offset + i] = chunk.charCodeAt(i);
    }
    check(!api.bytes(serial, output.length, 1) && !api.bytes(serial, -1, 1) &&
      !api.bytes(serial, 0, 196609), 'Tile bytes out of bounds');
    return await createImageBitmap(new Blob([output], { type: 'image/png' }));
  } finally {
    api.clear(serial);
    check(!api.bytes(serial, 0, 1), 'Tile binary kept after clear');
  }
}

async function verifyPage(fixture) {
  const [opened, metadata] = await request('open', fixture);
  check(metadata.count === 1, 'Wrong tile source page count');
  api.clear(opened);
  const data = new Uint8Array(await (await fetch('/reference/' + fixture.id)).arrayBuffer());
  const task = getDocument({ data, standardFontDataUrl: new URL('pdfjs/standard_fonts/', location.href).href,
    useWorkerFetch: false });
  try {
    const pdf = await task.promise;
    const page = await pdf.getPage(1);
    check(page.rotate === fixture.turns * 90, 'Invalid rotation fixture');
    const words = (await page.getTextContent()).items.map(item => item.str).join(' ');
    check(words.includes('Crop this PDF text'), 'Fixture text missing');
    let leastImprovement = Infinity;
    let mostChanged = 0;
    const thumbnail = await reference(page, .5);
    for (const scale of [1.5, 4]) {
      const full = await reference(page, scale);
      const left = .125, top = .125, right = .875, bottom = .875;
      const width = (right - left) * full.width, height = (bottom - top) * full.height;
      const crop = { left, top, right, bottom, width, height };
      const x = full.width * left, y = full.height * top;
      const png = await tile(crop);
      check(png.width === width && png.height === height, 'Wrong decoded tile shape');
      const actual = canvas(width, height);
      const expected = canvas(width, height);
      const a = actual.getContext('2d');
      const e = expected.getContext('2d');
      a.drawImage(png, 0, 0);
      e.drawImage(full, x, y, width, height, 0, 0, width, height);
      png.close();
      const baseline = compare(actual, expected, width, height);
      check(baseline.error < .10 && baseline.drawn > 150 && baseline.blended > 200, JSON.stringify({ fixture, scale, baseline }));

      const low = canvas(width, height);
      low.getContext('2d').drawImage(thumbnail, left * thumbnail.width, top * thumbnail.height,
        (right - left) * thumbnail.width, (bottom - top) * thumbnail.height, 0, 0, width, height);
      const blurred = compare(low, expected, width, height);
      check(blurred.error > baseline.error + 1, 'High zoom tile did not improve upon a scaled preview');
      leastImprovement = Math.min(leastImprovement, blurred.error - baseline.error);
      mostChanged = Math.max(mostChanged, baseline.changedPixels);

      // The whiteboard places its editable translucent marker after the PDF layer.
      for (const layer of [a, e]) {
        layer.fillStyle = '#ffdb1a';
        layer.globalAlpha = .43;
        layer.fillRect(width / 5, height / 3, width / 2, Math.ceil(height / 15));
      }
      const overlaid = compare(actual, expected, width, height);
      check(overlaid.error < .10, 'Translucent marker differs over tile and independent complete page');
      mostChanged = Math.max(mostChanged, overlaid.changedPixels);
    }
    return `${fixture.turns * 90}° ${mostChanged} differing pixels, sharper by >=${leastImprovement.toFixed(2)}`;
  } finally {
    await task.destroy();
    api.close();
  }
}

try {
  check(api && !window.pdfReader && !window.pdfEditableInk && !window.PDFLib, 'Tile shell is not isolated');
  check((await fetch('/reader.html')).status === 404 && (await fetch('/pdf-lib.min.js')).status === 404,
    'Tile origin serves a reading or import asset');
  const summaries = [];
  for (const entry of documents.slice(0, 4)) summaries.push(await verifyPage(entry));
  for (const target of [{}, { _transport: {} }, { _transport: { messageHandler: { sendWithStream: 1 } } }]) {
    let supported = true;
    try { observeOperatorErrors(target, {}); } catch { supported = false; }
    check(!supported, 'A changed PDF.js handler accepted an unobservable tile stream');
  }
  const normal = () => ({ getReader: 1 });
  const handler = { sendWithStream: normal };
  const unmonitor = observeOperatorErrors({ _transport: { messageHandler: handler } }, {});
  let accepted = true;
  try { handler.sendWithStream('GetOperatorList'); } catch { accepted = false; }
  check(!accepted && handler.sendWithStream('unrelated').getReader === 1, 'Invalid operator stream broke another PDF.js call');
  unmonitor();
  check(handler.sendWithStream === normal, 'A closed PDF retained the operator stream observer');
  await request('open', { ...documents[0], length: 24 * 1024 * 1024 + 1 }, 'error');
  await request('open', documents[4], 'error');
  const [oversizedImage] = await request('open', documents[5]);
  api.clear(oversizedImage);
  // Do not replace the board's complete preview with a tile that silently omits a large image.
  await request('render', { left: 0, top: 0, right: 1, bottom: 1, width: 640, height: 480 }, 'source-error');
  api.close();
  const [blankPage] = await request('open', documents[6]);
  api.clear(blankPage);
  const blank = await tile({ left: 0, top: .25, right: 1, bottom: 1, width: 1280, height: 720 });
  const blankCanvas = canvas(blank.width, blank.height);
  const blankPixels = blankCanvas.getContext('2d');
  blankPixels.drawImage(blank, 0, 0);
  check(blankPixels.getImageData(0, 0, blank.width, blank.height).data.every(channel => channel === 255),
    'A blank source must return a complete white tile');
  blank.close();
  api.close();
  const [opened] = await request('open', documents[0]);
  api.clear(opened);
  await request('render', { left: 0, top: 0, right: 1, bottom: 1, width: 3072, height: 2048 }, 'error');
  const crop = { left: 0, top: 0, right: .75, bottom: .75, width: 1440, height: 1080 };
  const canceled = api.start('render', crop);
  api.clear(canceled);
  await wait(100);
  check(api.status(canceled) === 'error' && !api.bytes(canceled, 0, 1), 'Canceled tile was published');
  (await tile(crop)).close();
  api.close();
  await request('render', crop, 'error');
  await fetch('/result', { method: 'POST', body: 'PASS PDF.js viewport tiles and translucent overlay\n' + summaries.join('\n') });
} catch (error) {
  await fetch('/result', { method: 'POST', body: 'FAIL ' + (error.stack || error) });
}
