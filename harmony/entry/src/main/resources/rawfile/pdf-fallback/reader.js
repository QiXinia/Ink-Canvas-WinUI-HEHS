import { getDocument, GlobalWorkerOptions, PasswordResponses, Util } from './pdfjs/pdf.min.mjs';
import { CHUNK, MAX_PDF_DOCUMENT, MAX_PDF_PAGES } from './limits.js';
import { pdfProtection, permitsInk, permitsCopy, readPdfInk, renderWithInkLayer, savePdfInk } from './secure-ink.js';
import { loadPdfRanges } from './range-source.js';

const assets = new URL('pdfjs/', location.href);
GlobalWorkerOptions.workerSrc = new URL('pdf.worker.min.mjs', assets).href;
const BOARD_PAGE_BYTES = 24 * 1024 * 1024;
const documents = new Map();
const canceledSearches = new Map();
let input = null;
let offset = 0;
let request = 0;
let result = '';
let binary = null;
let opening = null;

function options(password) {
  return {
    password: password || undefined,
    cMapUrl: new URL('cmaps/', assets).href, cMapPacked: true,
    standardFontDataUrl: new URL('standard_fonts/', assets).href,
    wasmUrl: new URL('wasm/', assets).href, iccUrl: new URL('iccs/', assets).href,
    useWorkerFetch: false, enableXfa: false, isEvalSupported: false,
    canvasMaxAreaInBytes: 64 * 1024 * 1024,
  };
}

function load(bytes, password) {
  return getDocument({ ...options(password), data: bytes });
}

async function open(serial, id, password, openTask, source = null, boardPages = null) {
  if (!documents.has(id) && documents.size >= 2) throw new Error('Invalid PDF session');
  const task = openTask();
  opening = { serial, task };
  try {
    const pdf = await task.promise;
    if (!Number.isInteger(pdf.numPages) || pdf.numPages < 1 || pdf.numPages > MAX_PDF_PAGES) {
      throw new Error('Unsupported PDF page count');
    }
    const sizes = [];
    if (boardPages && (boardPages.size > pdf.numPages || [...boardPages].some(i => i >= pdf.numPages))) {
      throw new Error('Invalid board page index');
    }
    // Board import already has page dimensions from the native reader. Avoid visiting unrelated pages.
    for (let start = 1; !boardPages && start <= pdf.numPages; start += 16) {
      const count = Math.min(16, pdf.numPages - start + 1);
      const batch = await Promise.all(Array.from({ length: count }, (_, i) => pdf.getPage(start + i)));
      for (const page of batch) {
        const { width, height } = page.getViewport({ scale: 1 });
        if (!Number.isFinite(width) || !Number.isFinite(height) || width <= 0 || height <= 0) {
          throw new Error('Invalid PDF page geometry');
        }
        sizes.push([width, height]);
      }
    }
    const protection = await pdfProtection(pdf).catch(() => null);
    const encrypted = typeof protection?.filter === 'string';
    const signatureState = await pdf.getSignatures().catch(() => undefined);
    const canAnnotate = permitsInk(protection) === true &&
      (signatureState === null || Array.isArray(signatureState) && signatureState.length === 0);
    if (boardPages && (protection?.filter !== null || !permitsCopy(protection) || !canAnnotate)) {
      throw new Error('Unsupported board document');
    }
    if (serial !== request) throw new Error('PDF open canceled');
    const previous = documents.get(id);
    documents.set(id, { pdf, password, protection, canAnnotate, boardPages, owned: new Map(), source,
      lastByte: task.lastByte });
    opening = null;
    if (previous) await previous.pdf.loadingTask.destroy().catch(() => {});
    if (boardPages) return { status: 'opened', count: pdf.numPages };
    return { status: 'opened', sizes, editable: protection?.filter === null, encrypted, canAnnotate,
      canCopy: permitsCopy(protection) === true };
  } catch (error) {
    await task.destroy().catch(() => {});
    if (error?.code === PasswordResponses.NEED_PASSWORD || error?.code === PasswordResponses.INCORRECT_PASSWORD) {
      return { status: 'password' };
    }
    return { status: 'invalid' };
  } finally {
    if (opening?.serial === serial) opening = null;
  }
}

async function boardPage(session, arg, serial) {
  const { index, turns, limit } = arg;
  if (!session.boardPages.has(index) || !Number.isSafeInteger(turns) || turns < 0 || turns > 3 ||
      !Number.isSafeInteger(limit) || limit < 1 || limit > BOARD_PAGE_BYTES) {
    throw new Error('Invalid board page request');
  }
  const tools = globalThis.pdfEditableInk;
  // The intermediate PDF never leaves the renderer. Only the validated, passive page may cross the bridge.
  const page = await session.pdf.extractPages({ document: null, includePages: [index], inkCanvasBoardPage: true });
  if (serial !== request || !page?.length || page.length > BOARD_PAGE_BYTES) return { size: 0 };
  try {
    const prepared = await tools.prepareBoardPages(page, [0]);
    if (serial !== request || !prepared.ok || prepared.count !== 1) return { size: 0 };
    const checked = await tools.buildBoardPage(0, limit, turns);
    if (serial !== request || !checked.ok) return { size: 0 };
    binary = checked.bytes;
    return { size: binary.length };
  } finally {
    if (serial === request) tools.reset();
  }
}

async function render(session, index) {
  const page = await session.pdf.getPage(index + 1);
  const size = page.getViewport({ scale: 1 });
  const viewport = page.getViewport({ scale: 1800 / Math.max(size.width, size.height) });
  const canvas = document.createElement('canvas');
  canvas.width = Math.max(1, Math.round(viewport.width));
  canvas.height = Math.max(1, Math.round(viewport.height));
  try {
    await renderWithInkLayer(session, page, index, canvas, viewport);
    const jpeg = canvas.toDataURL('image/jpeg', 0.95);
    return jpeg.slice(jpeg.indexOf(',') + 1);
  } finally {
    canvas.width = canvas.height = 0;
    page.cleanup();
  }
}

async function outline(pdf) {
  const rows = [];
  async function visit(items, depth) {
    if (!items || depth > 12) return;
    for (const item of items) {
      if (rows.length >= MAX_PDF_PAGES) return;
      if (item.dest) {
        const dest = typeof item.dest === 'string' ? await pdf.getDestination(item.dest) : item.dest;
        const ref = dest?.[0];
        const page = Number.isInteger(ref) ? ref : ref ? await pdf.getPageIndex(ref).catch(() => -1) : -1;
        if (page >= 0 && page < pdf.numPages) rows.push({ title: String(item.title).slice(0, 256), page, depth });
      }
      await visit(item.items, depth + 1);
    }
  }
  await visit(await pdf.getOutline(), 0);
  return rows;
}

async function search(pdf, id, { term, serial }) {
  const hits = [];
  const query = term.toLocaleLowerCase();
  for (let n = 1; n <= pdf.numPages && hits.length < 500; n++) {
    if ((canceledSearches.get(id) ?? 0) >= serial) return [];
    const page = await pdf.getPage(n);
    const viewport = page.getViewport({ scale: 1 });
    const { items } = await page.getTextContent();
    for (const item of items) {
      if (!item.str?.toLocaleLowerCase().includes(query)) continue;
      const [a, b, c, d, x, y] = Util.transform(viewport.transform, item.transform);
      const length = Math.hypot(a, b) || 1;
      const dx = a / length * item.width;
      const dy = b / length * item.width;
      const left = Math.max(0, Math.min(x, x + dx, x + c, x + dx + c)) / viewport.width;
      const right = Math.min(viewport.width, Math.max(x, x + dx, x + c, x + dx + c)) / viewport.width;
      const top = Math.max(0, Math.min(y, y + dy, y + d, y + dy + d)) / viewport.height;
      const bottom = Math.min(viewport.height, Math.max(y, y + dy, y + d, y + dy + d)) / viewport.height;
      hits.push({ page: n - 1, preview: item.str.slice(0, 240),
        boxes: right > left && bottom > top ? [{ x: left, y: top, width: right - left, height: bottom - top }] : [] });
      if (hits.length >= 500) break;
    }
  }
  return hits;
}

window.pdfReader = {
  begin(size) {
    if (!Number.isInteger(size) || size < 1 || size > MAX_PDF_DOCUMENT) return false;
    input = new Uint8Array(size);
    offset = 0;
    return true;
  },
  append(base64) {
    if (!input || typeof base64 !== 'string' || base64.length > Math.ceil(CHUNK / 3) * 4) return false;
    const value = typeof Uint8Array.fromBase64 === 'function' ? Uint8Array.fromBase64(base64) :
      Uint8Array.from(atob(base64), ch => ch.charCodeAt(0));
    if (!value.length || offset + value.length > input.length) return false;
    input.set(value, offset);
    offset += value.length;
    return true;
  },
  start(command, id, arg) {
    if (opening) void opening.task.destroy().catch(() => {});
    const serial = ++request;
    result = 'pending';
    binary = null;
    const bytes = input?.length === offset ? input : null;
    input = null;
    offset = 0;
    void (async () => {
      if (command === 'open') {
        if (!bytes) throw new Error('Invalid PDF input');
        return await open(serial, id, arg, () => load(bytes, arg));
      }
      if (command === 'openRange') {
        return await open(serial, id, arg.password, () => loadPdfRanges(options(arg.password), arg.id, arg.length), arg);
      }
      if (command === 'openBoardRange') {
        // A rejected replacement must never leave a previous document exportable under the same handle.
        const old = documents.get(id);
        if (old?.boardPages) {
          documents.delete(id);
          await old.pdf.loadingTask.destroy().catch(() => {});
          if (serial !== request) throw new Error('Board open canceled');
        }
        if (!globalThis.pdfEditableInk || !Array.isArray(arg.indices) || !arg.indices.length ||
            arg.indices.length > MAX_PDF_PAGES || arg.indices.some(i => !Number.isSafeInteger(i) || i < 0)) {
          throw new Error('Invalid board selection');
        }
        return await open(serial, id, '', () => loadPdfRanges(options(''), arg.id, arg.length, null, BOARD_PAGE_BYTES),
          null, new Set(arg.indices));
      }
      const session = documents.get(id);
      if (command === 'close') {
        documents.delete(id);
        canceledSearches.delete(id);
        if (session) await session.pdf.loadingTask.destroy();
        return true;
      }
      if (!session) throw new Error('PDF session is closed');
      if (session.boardPages) {
        if (command !== 'boardPage') throw new Error('Unsupported board operation');
        return await boardPage(session, arg, serial);
      }
      if (command === 'page') return await render(session, arg);
      if (command === 'outline') return await outline(session.pdf);
      if (command === 'search') return await search(session.pdf, id, arg);
      if (command === 'readInk') return session.canAnnotate ? await readPdfInk(session) : [];
      if (command === 'saveInk') {
        if (!session.canAnnotate || !bytes || bytes.length > 8 * 1024 * 1024) throw new Error('Invalid PDF ink request');
        const strokes = JSON.parse(new TextDecoder().decode(bytes));
        const saved = await savePdfInk(session, strokes, (bytes, password) => session.source ?
          loadPdfRanges(options(password), session.source.id, session.source.length, bytes) : load(bytes, password));
        if (serial === request) binary = saved;
        return { size: saved.length, sourceSize: session.source?.length ?? 0, annotations: strokes.length };
      }
      throw new Error('Unknown PDF operation');
    })().then(value => {
      if (serial === request) result = 'ok:' + JSON.stringify(value);
    }, () => {
      if (serial === request) result = 'error';
    });
    return serial;
  },
  cancelSearch(id, serial) { canceledSearches.set(id, serial); },
  status(serial) { return request === serial ? result.startsWith('ok:') ? 'ok' : result : 'error'; },
  take(serial, start, size) {
    return request === serial && result.startsWith('ok:') ? result.slice(3 + start, 3 + start + size) : '';
  },
  takeBytes(serial, start, size) {
    if (request !== serial || !binary || !Number.isInteger(start) || start < 0 ||
      !Number.isInteger(size) || size < 1 || size > CHUNK) return '';
    const bytes = binary.subarray(start, start + size);
    if (typeof bytes.toBase64 === 'function') return bytes.toBase64();
    let text = '';
    for (let offset = 0; offset < bytes.length; offset += 8192) {
      text += String.fromCharCode(...bytes.subarray(offset, offset + 8192));
    }
    return btoa(text);
  },
  clear(serial) {
    if (request !== serial) return;
    if (result === 'pending') {
      request++;
      if (opening?.serial === serial) void opening.task.destroy().catch(() => {});
    }
    result = '';
    binary = null;
  },
};
