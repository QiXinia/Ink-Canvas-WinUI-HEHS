import { webview } from '@kit.ArkWeb';
import { fileIo } from '@kit.CoreFileKit';
import { image } from '@kit.ImageKit';
import { util } from '@kit.ArkTS';
import { t } from '@inkcanvas/core';
import type { PdfOutlineItem, PdfSearchHit } from '@inkcanvas/core';
import { PdfOpenResult, PdfPageSource } from '@inkcanvas/platform';
import { CHUNK, MAX_DOCUMENT, MAX_FRAME, MAX_PDF_DOCUMENT, MAX_PDF_REVISION } from './OfficeContract';
import { PDF_READER_ORIGIN, PdfLocalRanges } from './PdfLocalRanges';

export const PDF_READER_URL = PDF_READER_ORIGIN + 'reader.html';

export function pdfResourceType(name: string): string {
  if (['reader.js', 'secure-ink.js'].includes(name)) return 'text/javascript';
  return pdfEngineResourceType(name);
}

export function pdfEngineResourceType(name: string): string {
  if (['limits.js', 'range-source.js'].includes(name) ||
    /^pdfjs\/(?:pdf(?:\.worker)?\.min\.mjs|wasm\/(?:jbig2|openjpeg)_nowasm_fallback\.js)$/.test(name)) {
    return 'text/javascript';
  }
  if (/^pdfjs\/wasm\/(?:jbig2|openjpeg|qcms_bg)\.wasm$/.test(name)) return 'application/wasm';
  if (/^pdfjs\/(?:cmaps\/[A-Za-z0-9-]+\.bcmap|standard_fonts\/[A-Za-z0-9-]+\.(?:pfb|ttf)|iccs\/[A-Za-z0-9-]+\.icc)$/.test(name)) {
    return 'application/octet-stream';
  }
  return '';
}

export function pdfReaderResource(url: string): WebResourceResponse {
  const response = new WebResourceResponse();
  const name = url.startsWith(PDF_READER_ORIGIN) ? url.slice(PDF_READER_ORIGIN.length) : '';
  const type = name === 'reader.html' ? 'text/html' : pdfResourceType(name);
  if (type) {
    response.setResponseData($rawfile('pdf-fallback/' + name));
    response.setResponseMimeType(type);
    if (type.startsWith('text/')) response.setResponseEncoding('utf-8');
    response.setResponseCode(200);
    response.setReasonMessage('OK');
  } else {
    response.setResponseData('');
    response.setResponseMimeType('text/plain');
    response.setResponseCode(404);
    response.setReasonMessage('Not Found');
  }
  response.setResponseIsReady(true);
  return response;
}

function pause(ms: number): Promise<void> {
  return new Promise<void>(resolve => { setTimeout(resolve, ms); });
}

interface PdfOpenReply {
  status: string;
  sizes?: number[][];
  editable?: boolean;
  encrypted?: boolean;
  canAnnotate?: boolean;
  canCopy?: boolean;
}

export interface ProtectedPdfStroke {
  page: number;
  color: number;
  width: number;
  points: number[];
}

interface PdfSaveReply {
  size: number;
  sourceSize: number;
  annotations: number;
}

export class PdfWebBridge {
  readonly controller = new webview.WebviewController();
  readonly ranges = new PdfLocalRanges();
  sandboxDirectory: string = '';
  private base64 = new util.Base64Helper();
  private queue: Promise<void> = Promise.resolve();

  private async ready(): Promise<void> {
    for (let attempt = 0; attempt < 100; attempt++) {
      try {
        if (await this.controller.runJavaScript('!!window.pdfReader') === 'true') return;
      } catch {}
      await pause(65);
    }
    throw new Error(t('app.office.rendererNotReady'));
  }

  private async sendInk(text: string): Promise<void> {
    const bytes = util.TextEncoder.create('utf-8').encodeInto(text);
    if (bytes.length === 0 || bytes.length > MAX_FRAME) throw new Error(t('app.office.boardDataTooLarge'));
    if (await this.controller.runJavaScript('pdfReader.begin(' + bytes.length + ')') !== 'true') {
      throw new Error(t('dialogs.toast.pdfExportFailed'));
    }
    for (let offset = 0; offset < bytes.length; offset += CHUNK) {
      const value = this.base64.encodeToStringSync(bytes.subarray(offset, offset + CHUNK));
      if (await this.controller.runJavaScript('pdfReader.append(' + JSON.stringify(value) + ')') !== 'true') {
        throw new Error(t('app.office.transferIncomplete'));
      }
    }
  }

  private async writeOutput(handle: string, path: string, reply: PdfSaveReply, rangeId: string): Promise<void> {
    const size = reply.size;
    if (!Number.isInteger(size) || size < 0 || size > MAX_PDF_REVISION || !Number.isInteger(reply.sourceSize) ||
      reply.sourceSize <= 0 || reply.sourceSize + size > MAX_PDF_DOCUMENT) throw new Error(t('app.office.fileTooLarge'));
    await this.ranges.copySource(rangeId, path, reply.sourceSize);
    if (size === 0) return;
    const file = await fileIo.open(path, fileIo.OpenMode.WRITE_ONLY | fileIo.OpenMode.APPEND);
    try {
      for (let offset = 0; offset < size;) {
        const length = Math.min(CHUNK, size - offset);
        const result = await this.controller.runJavaScript('pdfReader.takeBytes(' + handle + ',' + offset + ',' + length + ')');
        const bytes = this.base64.decodeSync(JSON.parse(result) as string);
        if (bytes.byteLength !== length || await fileIo.write(file.fd, bytes.buffer as ArrayBuffer) !== length) {
          throw new Error(t('app.pdf.writeIncomplete'));
        }
        offset += length;
      }
    } finally {
      await fileIo.close(file);
    }
  }

  request(command: string, id: string, args: string = 'null',
    ink: string = '', output: string = '', rangeId: string = ''): Promise<string> {
    const work = this.queue.then(async (): Promise<string> => {
      await this.ready();
      if (ink) await this.sendInk(ink);
      const handle = await this.controller.runJavaScript('pdfReader.start(' +
        JSON.stringify(command) + ',' + JSON.stringify(id) + ',' + args + ')');
      if (!/^\d+$/.test(handle)) throw new Error(t('app.office.requestNotSubmitted'));
      try {
        const timeout = ['open', 'openRange', 'search', 'readInk', 'saveInk'].includes(command) ? 180000 : 24000;
        const result = await this.receive(handle, timeout);
        if (output) {
          const reply = JSON.parse(result) as PdfSaveReply;
          await this.writeOutput(handle, output, reply, rangeId);
        }
        return result;
      } finally {
        await this.controller.runJavaScript('pdfReader.clear(' + handle + ')').catch(() => '');
      }
    });
    this.queue = work.then(() => {}, () => {});
    return work;
  }

  cancelSearch(id: string, serial: number): void {
    void this.controller.runJavaScript('pdfReader.cancelSearch(' + JSON.stringify(id) + ',' + serial + ')').catch(() => '');
  }

  private async receive(handle: string, timeout: number): Promise<string> {
    const deadline = Date.now() + timeout;
    while (Date.now() < deadline) {
      const status = await this.controller.runJavaScript('pdfReader.status(' + handle + ')');
      if (status === '"error"') throw new Error(t('app.pdf.renderPageFailed'));
      if (status === '"ok"') {
        let result = '';
        for (let offset = 0; offset <= MAX_FRAME; offset += CHUNK) {
          const limit = Math.min(CHUNK, MAX_FRAME + 1 - offset);
          const reply = await this.controller.runJavaScript('pdfReader.take(' + handle + ',' + offset + ',' + limit + ')');
          const chunk = JSON.parse(reply) as string;
          if (offset + chunk.length > MAX_FRAME) throw new Error(t('app.office.pageImageTooLarge'));
          result += chunk;
          if (chunk.length < limit) return result;
        }
      }
      await pause(60);
    }
    throw new Error(t('app.office.renderTimeout'));
  }

  async bitmap(id: string, index: number): Promise<image.PixelMap> {
    const text = JSON.parse(await this.request('page', id, index.toString())) as string;
    const bytes = this.base64.decodeSync(text);
    const source = image.createImageSource(bytes.buffer as ArrayBuffer);
    try { return await source.createPixelMap(); } finally { await source.release(); }
  }
}

// Keep the native source for devices with PDF Kit. The packaged renderer owns only fallback sessions.
export class CoursewarePdfSource {
  readonly local: boolean;
  private bridge: PdfWebBridge;
  private native = new PdfPageSource();
  private id = util.generateRandomUUID();
  private rangeId: string = '';
  private sizes: number[][] = [];
  private editable: boolean = false;
  private isEncrypted: boolean = false;
  private annotatable: boolean = false;
  private copyable: boolean = false;
  private length: number = 0;
  private searchSerial: number = 0;

  constructor(bridge: PdfWebBridge, local: boolean = false) {
    this.bridge = bridge;
    this.local = local;
  }

  get PageCount(): number { return this.local ? this.sizes.length : this.native.PageCount; }
  get encrypted(): boolean { return this.isEncrypted; }
  get usesIncrementalSave(): boolean { return this.local && (this.encrypted || this.length > MAX_DOCUMENT); }
  get canAnnotate(): boolean { return this.local ? this.annotatable : true; }
  get canCopy(): boolean { return this.local ? this.copyable : true; }

  async open(path: string, password: string = ''): Promise<PdfOpenResult> {
    if (!this.local) return this.native.open(path, password);
    const pending = util.generateRandomUUID();
    const length = this.bridge.ranges.register(pending, path, this.bridge.sandboxDirectory);
    try {
      const args = JSON.stringify({ id: pending, length: length, password: password });
      const reply = JSON.parse(await this.bridge.request('openRange', this.id, args)) as PdfOpenReply;
      if (reply.status === 'password') return PdfOpenResult.PasswordRequired;
      if (reply.status !== 'opened' || !reply.sizes?.length) return PdfOpenResult.Invalid;
      this.bridge.ranges.unregister(this.rangeId);
      this.rangeId = pending;
      this.length = length;
      this.sizes = reply.sizes;
      this.editable = reply.editable === true;
      this.isEncrypted = reply.encrypted === true;
      this.annotatable = reply.canAnnotate === true;
      this.copyable = reply.canCopy === true;
      return PdfOpenResult.Opened;
    } finally {
      if (this.rangeId !== pending) this.bridge.ranges.unregister(pending);
    }
  }

  allowsRecovery(path: string): boolean { return this.local ? this.editable : this.native.allowsRecovery(path); }

  async readIncrementalInk(): Promise<ProtectedPdfStroke[]> {
    if (!this.usesIncrementalSave || !this.canAnnotate) return [];
    return JSON.parse(await this.bridge.request('readInk', this.id)) as ProtectedPdfStroke[];
  }

  async saveIncrementalInk(strokes: ProtectedPdfStroke[], target: string): Promise<number> {
    if (!this.usesIncrementalSave || !this.canAnnotate) throw new Error(t('modules.pdf.status.readOnly'));
    const response = await this.bridge.request('saveInk', this.id, 'null', JSON.stringify(strokes), target, this.rangeId);
    return (JSON.parse(response) as PdfSaveReply).annotations;
  }

  pageSize(index: number): number[] { return this.local ? this.sizes[index] : this.native.pageSize(index); }

  async renderPage(index: number): Promise<image.PixelMap | null> {
    if (!this.local) return this.native.renderPage(index);
    try { return await this.bridge.bitmap(this.id, index); } catch { return null; }
  }

  async outline(): Promise<PdfOutlineItem[]> {
    if (!this.local) return this.native.outline();
    return JSON.parse(await this.bridge.request('outline', this.id)) as PdfOutlineItem[];
  }

  async search(term: string): Promise<PdfSearchHit[]> {
    if (!this.local) return await this.native.search(term);
    const query = term.trim().slice(0, 256);
    if (!query) return [];
    const serial = ++this.searchSerial;
    const result = await this.bridge.request('search', this.id, JSON.stringify({ term: query, serial }));
    return JSON.parse(result) as PdfSearchHit[];
  }

  cancelSearch(): void {
    if (this.local) this.bridge.cancelSearch(this.id, this.searchSerial);
    else this.native.cancelSearch();
  }

  close(): void {
    if (!this.local) {
      this.native.close();
      return;
    }
    this.cancelSearch();
    this.sizes = [];
    const range = this.rangeId;
    this.rangeId = '';
    void this.bridge.request('close', this.id).catch(() => '').finally(() => this.bridge.ranges.unregister(range));
  }
}
