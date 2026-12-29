import { AnnotationMode, GlobalWorkerOptions } from './pdfjs/pdf.min.mjs';
import { CHUNK } from './limits.js';
import { loadPdfRanges } from './range-source.js';

const assets = new URL('pdfjs/', location.href);
GlobalWorkerOptions.workerSrc = new URL('pdf.worker.min.mjs', assets).href;

const MAX_SOURCE = 24 * 1024 * 1024;
const MAX_EDGE = 3072;
const MAX_PIXELS = 4 * 1024 * 1024;
const MAX_PNG = 18 * 1024 * 1024;
const UNRENDERABLE_SOURCE = new Error('PDF source exceeds the tile renderer limits');

let document = null;
let opening = null;
let drawing = null;
let loading = false;
let rendering = false;
let generation = 0;
let status = '';
let metadata = '';
let binary = null;

function cancel() {
  generation++;
  status = '';
  metadata = '';
  binary = null;
  opening?.destroy().catch(() => {});
  opening = null;
  drawing?.cancel();
  drawing = null;
  return generation;
}

export function observeOperatorErrors(pdf, source) {
  // The bundled PDF.js can mark a failed operator stream complete before rejecting its render promise.
  // Observe the stream of this private document before that conversion so a partial raster cannot replace the preview.
  const handler = pdf._transport?.messageHandler;
  const upstream = handler?.sendWithStream;
  if (typeof upstream !== 'function') throw new Error('PDF operator stream unavailable');
  const monitored = function (action, ...parameters) {
    const stream = upstream.call(this, action, ...parameters);
    if (action !== 'GetOperatorList') return stream;
    if (typeof stream?.getReader !== 'function') throw UNRENDERABLE_SOURCE;
    const reader = stream.getReader();
    if (typeof reader?.read !== 'function' || typeof reader?.cancel !== 'function') throw UNRENDERABLE_SOURCE;
    const serial = generation;
    let canceled = false;
    return new ReadableStream({
      async pull(controller) {
        try {
          const { done, value } = await reader.read();
          if (done) controller.close();
          else controller.enqueue(value);
        } catch (error) {
          if (!canceled && document === source && generation === serial) source.operatorFailed = true;
          controller.error(error);
        }
      },
      cancel(reason) {
        canceled = true;
        return reader.cancel(reason);
      },
    });
  };
  handler.sendWithStream = monitored;
  return () => { if (handler.sendWithStream === monitored) handler.sendWithStream = upstream; };
}

function release(source) {
  source.stopMonitoring();
  return source.task.destroy().catch(() => {});
}

async function open(arg, serial) {
  if (loading || rendering) throw new Error('Tile renderer busy');
  loading = true;
  const old = document;
  document = null;
  let task = null;
  try {
    if (old) await release(old);
    if (serial !== generation || !arg || !Number.isSafeInteger(arg.length) || arg.length < 8 || arg.length > MAX_SOURCE)
      throw new Error('Invalid tile source');
    task = loadPdfRanges({
      cMapUrl: new URL('cmaps/', assets).href, cMapPacked: true,
      standardFontDataUrl: new URL('standard_fonts/', assets).href,
      wasmUrl: new URL('wasm/', assets).href, iccUrl: new URL('iccs/', assets).href,
      useWorkerFetch: false, enableXfa: false, isEvalSupported: false, stopAtErrors: true,
      maxImageSize: 8 * 1024 * 1024, canvasMaxAreaInBytes: 16 * 1024 * 1024,
    }, arg.id, arg.length, null, MAX_SOURCE);
    opening = task;
    const pdf = await task.promise;
    if (serial !== generation || pdf.numPages !== 1) throw new Error('Expected one passive PDF page');
    const protection = await pdf.getMetadata();
    if (serial !== generation || protection.info?.EncryptFilterName !== null) throw new Error('Protected tile source');
    const page = await pdf.getPage(1);
    if (serial !== generation) throw new Error('Tile source canceled');
    const source = { task, page, operatorFailed: false, stopMonitoring: null };
    source.stopMonitoring = observeOperatorErrors(pdf, source);
    document = source;
    return { count: 1 };
  } finally {
    if (opening === task) opening = null;
    if (task && document?.task !== task) await task.destroy().catch(() => {});
    loading = false;
  }
}

function validCrop(crop) {
  if (!crop) return false;
  const { left, top, right, bottom, width, height } = crop;
  return [left, top, right, bottom].every(Number.isFinite) && left >= 0 && top >= 0 && right <= 1 && bottom <= 1 &&
    right - left >= 1 / 4096 && bottom - top >= 1 / 4096 && Number.isSafeInteger(width) && Number.isSafeInteger(height) &&
    width > 0 && height > 0 && width <= MAX_EDGE && height <= MAX_EDGE && width * height <= MAX_PIXELS;
}

async function render(crop, serial) {
  if (loading || rendering || !document || !validCrop(crop)) throw new Error('Invalid tile crop');
  const source = document;
  if (source.operatorFailed) throw UNRENDERABLE_SOURCE;
  const page = source.page;
  const viewport = page.getViewport({ scale: 1 });
  if (![viewport.width, viewport.height].every(value => Number.isFinite(value) && value > 0 && value <= 1000000))
    throw new Error('Invalid PDF page dimensions');
  const { left, top, right, bottom, width, height } = crop;
  const scaleX = width / ((right - left) * viewport.width);
  const scaleY = height / ((bottom - top) * viewport.height);
  const canvas = window.document.createElement('canvas');
  canvas.width = width;
  canvas.height = height;
  rendering = true;
  let task = null;
  try {
    const context = canvas.getContext('2d', { alpha: false });
    if (!context) throw new Error('Tile canvas unavailable');
    // The PDF viewport applies the page's own rotation. The crop is in that rotated viewport's top-left coordinates.
    const transform = [scaleX, 0, 0, scaleY, -left * viewport.width * scaleX, -top * viewport.height * scaleY];
    task = page.render({ canvas, canvasContext: context, viewport, transform, background: '#ffffff',
      annotationMode: AnnotationMode.DISABLE });
    drawing = task;
    try { await task.promise; }
    catch (error) {
      if (serial === generation) throw UNRENDERABLE_SOURCE;
      throw error;
    }
    if (serial !== generation) throw new Error('Tile render canceled');
    if (source.operatorFailed) throw UNRENDERABLE_SOURCE;
    const png = await new Promise(resolve => canvas.toBlob(resolve, 'image/png'));
    if (serial !== generation || !png || png.size < 24 || png.size > MAX_PNG) throw new Error('Invalid PNG tile');
    const data = await png.arrayBuffer();
    if (serial !== generation) throw new Error('Tile encoding canceled');
    binary = new Uint8Array(data);
    return { width, height, size: binary.length };
  } finally {
    if (drawing === task) drawing = null;
    canvas.width = 0;
    canvas.height = 0;
    rendering = false;
  }
}

window.pdfBoardTile = {
  start(command, args) {
    const serial = cancel();
    status = 'pending';
    const result = command === 'open' ? open(args, serial) : command === 'render' ? render(args, serial) :
      Promise.reject(new Error('Unsupported tile request'));
    void result.then(value => {
      if (serial !== generation) return;
      metadata = JSON.stringify(value);
      status = 'ok';
    }, error => {
      if (serial === generation) status = error === UNRENDERABLE_SOURCE ? 'source-error' : 'error';
    });
    return serial;
  },
  status(serial) { return serial === generation ? status : 'error'; },
  take(serial) { return serial === generation && status === 'ok' ? metadata : ''; },
  bytes(serial, offset, length) {
    if (serial !== generation || status !== 'ok' || !binary || !Number.isSafeInteger(offset) || offset < 0 ||
      !Number.isSafeInteger(length) || length < 1 || length > CHUNK || offset > binary.length - length) return '';
    const block = binary.subarray(offset, offset + length);
    if (typeof block.toBase64 === 'function') return block.toBase64();
    let text = '';
    for (let start = 0; start < block.length; start += 8192) text += String.fromCharCode(...block.subarray(start, start + 8192));
    return btoa(text);
  },
  clear(serial) { if (serial === generation) cancel(); },
  close() {
    cancel();
    const old = document;
    document = null;
    if (old) void release(old);
  },
};
