import { webview } from '@kit.ArkWeb';
import { util } from '@kit.ArkTS';
import { systemDateTime } from '@kit.BasicServicesKit';
import { image } from '@kit.ImageKit';
import type { VerifiedBoardPdf } from '@inkcanvas/core';
import { validBoardPdfTile } from './BoardPdfViewport';
import type { BoardPdfTile } from './BoardPdfViewport';
import type { BoardPdfTileFallback } from './BoardPdfRuntime';
import { pdfEngineResourceType } from './LocalPdfSource';
import { MAX_PDF_RANGE, parsePdfRangeRequest } from './PdfLocalRanges';
import { CHUNK } from './OfficeContract';
import { MAX_BOARD_PDF_TRANSFER } from './OfficePdf';

const ORIGIN = 'https://board-pdf-tile.inkcanvas.invalid/';
export const BOARD_PDF_TILE_URL = ORIGIN + 'pdf-tile.html';
const MAX_PNG = 18 * 1024 * 1024;
const WEB_IDLE_MS = 10000;
const RENDER_TIMEOUT_MS = 12000;
const READ_TIMEOUT_MS = 12000;

interface WebTileSource {
  pdf: VerifiedBoardPdf;
  id: string;
  opened: boolean;
}

interface WebTileJob {
  source: WebTileSource;
  serial: number;
  abort: (() => void) | null;
}

interface WebTileOpenArgs {
  id: string;
  length: number;
}

interface WebTileOpenReply {
  count: number;
}

interface WebTileImageReply {
  width: number;
  height: number;
  size: number;
}

function tileTime(): number {
  return systemDateTime.getUptime(systemDateTime.TimeType.ACTIVE, true) / 1e6;
}

function validTilePng(bytes: Uint8Array, width: number, height: number): boolean {
  if (bytes.length < 24 || bytes[0] !== 137 || bytes[1] !== 80 || bytes[2] !== 78 || bytes[3] !== 71 ||
    bytes[4] !== 13 || bytes[5] !== 10 || bytes[6] !== 26 || bytes[7] !== 10) return false;
  const header = new DataView(bytes.buffer, bytes.byteOffset, 24);
  return header.getUint32(8) === 13 && header.getUint32(12) === 0x49484452 &&
    header.getUint32(16) === width && header.getUint32(20) === height;
}

/** The shell can read only its currently leased, already validated single-page attachment. */
export class BoardPdfWebTiles implements BoardPdfTileFallback {
  controller = new webview.WebviewController();
  private readonly base64 = new util.Base64Helper();
  private readonly unrenderable = new WeakSet<VerifiedBoardPdf>();
  private onMounted: ((mounted: boolean) => void) | null = null;
  private source: WebTileSource | null = null;
  private job: WebTileJob | null = null;
  private mounted = false;
  private decoding = false;
  private idle = -1;

  initialize(onMounted: (mounted: boolean) => void): void {
    this.onMounted = onMounted;
  }

  resource(url: string, method: string, main: boolean): WebResourceResponse {
    if (method !== 'GET' || !url.startsWith(ORIGIN)) return this.response(404);
    const name = url.slice(ORIGIN.length);
    if (main) return url === BOARD_PDF_TILE_URL ? this.response(200, 'text/html', 'pdf-tile.html') : this.response(404);
    if (name.startsWith('source/')) {
      const source = this.source;
      const range = parsePdfRangeRequest(name.slice(7));
      if (range === null || source === null || range.id !== source.id) return this.response(404);
      const bytes = source.pdf.Bytes;
      if (range.length > MAX_PDF_RANGE || range.offset > bytes.length - range.length) return this.response(416);
      const part = new Uint8Array(range.length);
      part.set(bytes.subarray(range.offset, range.offset + range.length));
      return this.response(200, 'application/octet-stream', '', part.buffer as ArrayBuffer);
    }
    const type = name === 'pdf-tile.js' ? 'text/javascript' : pdfEngineResourceType(name);
    return type ? this.response(200, type, name) : this.response(404);
  }

  canRender(pdf: VerifiedBoardPdf): boolean {
    const bytes = pdf.Bytes;
    return !this.unrenderable.has(pdf) && /^[0-9a-f]{64}$/.test(pdf.Sha256) && bytes.length >= 8 &&
      bytes.length <= MAX_BOARD_PDF_TRANSFER && bytes[0] === 37 && bytes[1] === 80 && bytes[2] === 68 &&
      bytes[3] === 70 && bytes[4] === 45;
  }

  async render(pdf: VerifiedBoardPdf, tile: BoardPdfTile): Promise<image.PixelMap | null> {
    if (this.job !== null || this.decoding || this.onMounted === null || !validBoardPdfTile(tile) || !this.canRender(pdf)) return null;
    this.clearIdle();
    if (this.source?.pdf !== pdf) this.source = { pdf: pdf, id: util.generateRandomUUID(), opened: false };
    const source = this.source;
    if (source === null) return null;
    const work: WebTileJob = { source: source, serial: 0, abort: null };
    this.job = work;
    const deadline = setTimeout(() => { if (this.current(work)) this.reset(); }, RENDER_TIMEOUT_MS);
    try {
      if (!this.mounted) {
        this.controller = new webview.WebviewController();
        this.mounted = true;
        this.onMounted(true);
        await this.ready(work);
      }
      if (!source.opened) {
        const args: WebTileOpenArgs = { id: source.id, length: pdf.Bytes.length };
        const reply = JSON.parse(await this.request(work, 'open', JSON.stringify(args), 10000)) as WebTileOpenReply;
        if (reply?.count !== 1) return null;
        source.opened = true;
      }
      const meta = JSON.parse(await this.request(work, 'render', JSON.stringify(tile), 10000)) as WebTileImageReply;
      if (meta === null || meta.width !== tile.width || meta.height !== tile.height ||
        !Number.isSafeInteger(meta.size) || meta.size < 24 || meta.size > MAX_PNG) return null;
      const pixels = await this.receive(work, meta);
      if (pixels === null) return null;
      if (!this.current(work)) {
        void pixels.release().catch(() => {});
        return null;
      }
      try {
        this.job = null;
        this.idle = setTimeout(() => this.reset(), WEB_IDLE_MS);
        return pixels;
      } finally {
        this.discard(`pdfBoardTile.clear(${work.serial})`);
      }
    } catch {
      return null;
    } finally {
      clearTimeout(deadline);
      if (this.current(work)) this.reset();
    }
  }

  reset(): void {
    this.clearIdle();
    const work = this.job;
    this.job = null;
    this.source = null;
    work?.abort?.();
    if (this.mounted) {
      this.discard('window.pdfBoardTile?.close()');
      this.mounted = false;
      this.onMounted?.(false);
    }
  }

  private response(status: number, type: string = 'text/plain', name: string = '', bytes?: ArrayBuffer): WebResourceResponse {
    const response = new WebResourceResponse();
    response.setResponseCode(status);
    response.setReasonMessage(status === 200 ? 'OK' : status === 416 ? 'Range Not Satisfiable' : 'Not Found');
    response.setResponseMimeType(type);
    if (type.startsWith('text/')) response.setResponseEncoding('utf-8');
    if (bytes !== undefined) response.setResponseData(bytes);
    else if (name) response.setResponseData($rawfile('pdf-fallback/' + name));
    else response.setResponseData('');
    response.setResponseHeader([{ headerKey: 'Cache-Control', headerValue: 'no-store' },
      { headerKey: 'X-Content-Type-Options', headerValue: 'nosniff' }]);
    response.setResponseIsReady(true);
    return response;
  }

  private current(work: WebTileJob): boolean { return this.job === work && this.source === work.source; }

  private clearIdle(): void {
    if (this.idle >= 0) clearTimeout(this.idle);
    this.idle = -1;
  }

  private discard(code: string): void {
    try { void this.controller.runJavaScript(code).catch(() => ''); } catch {}
  }

  private async ready(work: WebTileJob): Promise<void> {
    const end = tileTime() + 5000;
    while (this.current(work) && tileTime() < end) {
      if (await this.evaluate(work, '!!window.pdfBoardTile').catch(() => 'false') === 'true') return;
      await this.pause();
    }
    throw new Error('Board PDF tile shell unavailable');
  }

  private async request(work: WebTileJob, command: string, args: string, timeout: number): Promise<string> {
    const handle = await this.evaluate(work, `pdfBoardTile.start(${JSON.stringify(command)},${args})`);
    const serial = Number(handle);
    if (!/^[1-9]\d{0,15}$/.test(handle) || !Number.isSafeInteger(serial)) throw new Error('Invalid PDF tile handle');
    work.serial = serial;
    const end = tileTime() + timeout;
    while (this.current(work) && tileTime() < end) {
      const status = await this.evaluate(work, `pdfBoardTile.status(${serial})`);
      if (status === '"ok"') {
        const raw = await this.evaluate(work, `pdfBoardTile.take(${serial})`);
        if (raw.length <= 256) {
          const meta = JSON.parse(raw) as string;
          if (typeof meta === 'string' && meta.length <= 128) return meta;
        }
        break;
      }
      if (command === 'render' && status === '"source-error"') this.unrenderable.add(work.source.pdf);
      if (status !== '"pending"') break;
      await this.pause();
    }
    throw new Error('Incomplete PDF tile');
  }

  private async receive(work: WebTileJob, meta: WebTileImageReply): Promise<image.PixelMap | null> {
    const output = new Uint8Array(meta.size);
    const end = tileTime() + READ_TIMEOUT_MS;
    for (let start = 0; start < output.length; start += CHUNK) {
      if (!this.current(work) || tileTime() >= end) return null;
      const length = Math.min(CHUNK, output.length - start);
      const raw = await this.evaluate(work, `pdfBoardTile.bytes(${work.serial},${start},${length})`);
      if (raw.length > Math.ceil(length / 3) * 8 + 8) return null;
      const encoded = JSON.parse(raw) as string;
      if (typeof encoded !== 'string' || encoded.length !== Math.ceil(length / 3) * 4 || !/^[A-Za-z0-9+/]+={0,2}$/.test(encoded))
        return null;
      const decoded = this.base64.decodeSync(encoded);
      if (decoded.length !== length) return null;
      output.set(decoded, start);
    }
    if (!this.current(work) || !validTilePng(output, meta.width, meta.height)) return null;
    return this.decode(work, output, meta);
  }

  private async decode(work: WebTileJob, output: Uint8Array, meta: WebTileImageReply): Promise<image.PixelMap | null> {
    if (this.decoding) return null;
    const source = image.createImageSource(output.buffer as ArrayBuffer);
    this.decoding = true;
    return new Promise<image.PixelMap | null>((resolve) => {
      let active = true;
      const finish = (pixels: image.PixelMap | null): void => {
        if (active) {
          active = false;
          clearTimeout(timer);
          if (work.abort === abort) work.abort = null;
          resolve(pixels);
        } else if (pixels !== null) void pixels.release().catch(() => {});
      };
      const abort = (): void => finish(null);
      const timer = setTimeout(abort, 3000);
      work.abort = abort;
      const dispose = (): void => {
        this.decoding = false;
        void source.release().catch(() => {});
      };
      try {
        void source.createPixelMap().then((pixels: image.PixelMap): void => {
          try {
            const size = pixels.getImageInfoSync().size;
            if (size.width === meta.width && size.height === meta.height && this.current(work)) {
              finish(pixels);
              return;
            }
          } catch {}
          void pixels.release().catch(() => {});
          finish(null);
        }, abort).finally(dispose);
      } catch {
        dispose();
        abort();
      }
    });
  }

  private evaluate(work: WebTileJob, code: string): Promise<string> {
    if (!this.current(work)) return Promise.reject(new Error('PDF tile closed'));
    return new Promise<string>((resolve, reject) => {
      const finish = (): void => {
        clearTimeout(timer);
        if (work.abort === abort) work.abort = null;
      };
      const abort = (): void => {
        finish();
        reject(new Error('PDF tile bridge interrupted'));
      };
      const timer = setTimeout(abort, 2000);
      work.abort = abort;
      try {
        void this.controller.runJavaScript(code).then((result: string): void => {
          if (!this.current(work)) abort();
          else {
            finish();
            resolve(result);
          }
        }, abort);
      } catch { abort(); }
    });
  }

  private pause(): Promise<void> {
    return new Promise<void>(resolve => { setTimeout(resolve, 45); });
  }
}
