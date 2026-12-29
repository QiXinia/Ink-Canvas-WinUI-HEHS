import { getDocument, PDFDataRangeTransport } from './pdfjs/pdf.min.mjs';
import { MAX_PDF_DOCUMENT } from './limits.js';

const RANGE_SIZE = 512 * 1024;
const TIMEOUT_MS = 15000;
const UUID = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;

class LocalRanges extends PDFDataRangeTransport {
  constructor(id, sourceLength, revision, maxRequest) {
    // The file has no progressive stream. PDF.js asks for explicit ranges.
    super(sourceLength + (revision?.length ?? 0), null, true);
    this.sourceLength = sourceLength;
    this.maxRequest = maxRequest;
    this.revision = revision;
    this.endpoint = new URL('/source/' + id + '/', location.origin);
    this.controller = new AbortController();
    this.deferredFailure = null;
  }

  requestDataRange(begin, end) {
    if (this.controller.signal.aborted) return;
    if (!Number.isSafeInteger(begin) || !Number.isSafeInteger(end) || begin < 0 || end <= begin || end > this.length ||
        end - begin > this.maxRequest) {
      this.fail();
      return;
    }
    void this.read(begin, end).then(bytes => {
      if (!this.controller.signal.aborted) this.onDataRange(begin, bytes);
    }).catch(() => this.fail());
  }

  async read(begin, end) {
    // Some PDF.js operations merge adjacent ranges. Keep every native read bounded.
    const data = new Uint8Array(end - begin);
    const sourceEnd = Math.min(end, this.sourceLength);
    for (let offset = begin; offset < sourceEnd;) {
      const length = Math.min(RANGE_SIZE, sourceEnd - offset);
      const timer = setTimeout(() => this.fail(), TIMEOUT_MS);
      try {
        const response = await fetch(new URL(offset + '/' + length, this.endpoint), {
          cache: 'no-store', redirect: 'error', credentials: 'omit', signal: this.controller.signal
        });
        if (!response.ok) throw new Error('Local PDF range unavailable');
        const bytes = new Uint8Array(await response.arrayBuffer());
        if (bytes.length !== length) throw new Error('Incomplete PDF range');
        data.set(bytes, offset - begin);
      } finally {
        clearTimeout(timer);
      }
      offset += length;
    }
    if (end > this.sourceLength) {
      const start = Math.max(begin, this.sourceLength);
      data.set(this.revision.subarray(start - this.sourceLength, end - this.sourceLength), start - begin);
    }
    return data;
  }

  fail() {
    if (this.controller.signal.aborted) return;
    this.abort();
    this.deferredFailure?.();
  }

  abort() {
    this.controller.abort();
  }
}

export function loadPdfRanges(options, id, length, revision = null, maxRequest = MAX_PDF_DOCUMENT) {
  if (typeof id !== 'string' || !UUID.test(id) ||
    !Number.isSafeInteger(length) || length <= 0 || length + (revision?.length ?? 0) > MAX_PDF_DOCUMENT) {
    throw new Error('Invalid local PDF range source');
  }
  const range = new LocalRanges(id, length, revision, maxRequest);
  const task = getDocument({
    ...options, range, rangeChunkSize: RANGE_SIZE, disableRange: false,
    disableStream: true, disableAutoFetch: true
  });
  const failed = Promise.withResolvers();
  const promise = Promise.race([task.promise, failed.promise]);
  let closing = null;
  function destroy() {
    range.abort();
    failed.reject(new Error('Local PDF range source closed'));
    closing ??= task.destroy();
    return closing;
  }
  // PDFDataRangeTransport has no failed-range callback. Destroy the task to unblock its callers.
  range.deferredFailure = () => {
    failed.reject(new Error('Local PDF range unavailable'));
    void destroy().catch(() => {});
  };
  return { promise, destroy, lastByte: async () => (await range.read(length - 1, length))[0] };
}
