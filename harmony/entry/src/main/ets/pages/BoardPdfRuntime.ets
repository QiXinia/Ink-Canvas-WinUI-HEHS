import { taskpool, util } from '@kit.ArkTS';
import { fileIo } from '@kit.CoreFileKit';
import { pdfService } from '@kit.PDFKit';
import { image } from '@kit.ImageKit';
import { systemDateTime } from '@kit.BasicServicesKit';
import type { BusinessError } from '@kit.BasicServicesKit';
import { hilog } from '@kit.PerformanceAnalysisKit';
import { DEBUG } from 'BuildProfile';
import { writeDocumentBytes } from '@inkcanvas/platform';
import type { VerifiedBoardPdf } from '@inkcanvas/core';
import { BoardPdfTileRetries, boardPdfRetryKey, boardPdfTileCovers, validBoardPdfTile } from './BoardPdfViewport';
import type { BoardPdfTile } from './BoardPdfViewport';

enum PdfTileStage {
  Requested = 'tile-requested',
  Copying = 'source-copy',
  Queued = 'task-created',
  Returned = 'task-returned',
  CopyFailed = 'source-copy-failed',
  TaskCreateFailed = 'task-create-failed',
  TaskRunFailed = 'task-execute-failed',
  TileFailed = 'tile-failed',
  Timeout = 'tile-timeout',
  Stale = 'tile-stale',
  WebRequested = 'tile-web-requested',
  WebReturned = 'tile-web-returned',
  WebFailed = 'tile-web-failed'
}

function pdfTileTrace(enabled: boolean, stage: PdfTileStage, width: number = 0, height: number = 0, code: number = 0): void {
  if (DEBUG && enabled) hilog.info(0, 'InkCanvasBoardPdf',
    'stage=%{public}s width=%{public}d height=%{public}d code=%{public}d', stage, width, height, code);
}

@Concurrent
async function paintPdfTile(path: string, bytes: ArrayBuffer, left: number, top: number, right: number, bottom: number,
  width: number, height: number, diagnostics: boolean): Promise<image.PixelMap | null> {
  const trace = (stage: string, width: number, height: number, code: number = 0): void => {
    if (DEBUG && diagnostics) hilog.info(0, 'InkCanvasBoardPdf',
      'stage=%{public}s width=%{public}d height=%{public}d code=%{public}d', stage, width, height, code);
  };
  trace('worker-entered', width, height);
  let pdf: pdfService.PdfDocument | null = null;
  let failure = 'scratch-failed';
  try {
    if (taskpool.Task.isCanceled()) return null;
    trace('scratch-write', width, height);
    const file = fileIo.openSync(path, fileIo.OpenMode.CREATE | fileIo.OpenMode.WRITE_ONLY | fileIo.OpenMode.TRUNC);
    try {
      if (fileIo.writeSync(file.fd, bytes) !== bytes.byteLength) {
        trace('scratch-incomplete', width, height);
        return null;
      }
    } finally { fileIo.closeSync(file); }
    trace('scratch-ready', width, height);
    if (taskpool.Task.isCanceled()) return null;
    failure = 'native-failed';
    trace('native-opening', width, height);
    pdf = new pdfService.PdfDocument();
    const status = pdf.loadDocument(path);
    if (status !== pdfService.ParseResult.PARSE_SUCCESS || pdf.getPageCount() !== 1 || pdf.isEncrypted(path)) {
      trace('native-rejected', width, height, status);
      return null;
    }
    const page = pdf.getPage(0);
    try {
      const matrix = new pdfService.PdfMatrix();
      const pageWidth = page.getWidth();
      const pageHeight = page.getHeight();
      if (!Number.isFinite(pageWidth) || !Number.isFinite(pageHeight) || pageWidth <= 0 || pageHeight <= 0) return null;
      matrix.x = left * pageWidth;
      matrix.y = top * pageHeight;
      matrix.width = (right - left) * pageWidth;
      matrix.height = (bottom - top) * pageHeight;
      matrix.rotate = 0;
      const pixels = page.getAreaPixelMap(matrix, width, height, false, false);
      try {
        const size = pixels.getImageInfoSync().size;
        trace('native-size', size.width, size.height);
        // Native versions may round the bitmap dimensions. The PDF region is
        // still the same, provided the aspect ratio and pixel budget agree.
        const aspect = size.width * height / (size.height * width);
        if (!taskpool.Task.isCanceled() && size.width > 0 && size.height > 0 &&
          Math.abs(aspect - 1) <= 0.02 && size.width >= width * 0.87 && size.height >= height * 0.87 &&
          size.width * size.height <= 4 * 1024 * 1024) {
          pixels.setTransferDetached(true);
          return pixels;
        }
      } catch {}
      await pixels.release();
      return null;
    } finally { page.release(); }
  } catch (error) {
    const code = (error as BusinessError).code;
    trace(failure, width, height, Number.isInteger(code) ? code : 0);
    return null;
  } finally { pdf?.releaseDocument(); }
}

export const BOARD_PDF_ISOLATION_BATCH = 2;

@Concurrent
function isolateBoardPdfBatch(input: string, indices: number[], seed: string, outputs: string[],
  byteLimit: number): boolean[] {
  const result: boolean[] = [];
  const source = new pdfService.PdfDocument();
  try {
    if (taskpool.Task.isCanceled() || source.loadDocument(input) !== pdfService.ParseResult.PARSE_SUCCESS ||
      source.isEncrypted(input)) return result;
    const count = source.getPageCount();
    for (let i = 0; i < indices.length && !taskpool.Task.isCanceled(); i++) {
      const index = indices[i];
      let written = false;
      try {
        if (index >= 0 && index < count) {
          const page = source.getPage(index);
          let usable = true;
          try {
            const media = page.getBox(pdfService.BoxType.BOX_MEDIA);
            usable = page.getAnnotations().length === 0;
            if (usable) {
              for (const kind of [pdfService.BoxType.BOX_CROP, pdfService.BoxType.BOX_BLEED,
                pdfService.BoxType.BOX_TRIM, pdfService.BoxType.BOX_ART]) {
                const box = page.getBox(kind);
                if (box.left !== media.left || box.right !== media.right || box.top !== media.top ||
                  box.bottom !== media.bottom) {
                  usable = false;
                  break;
                }
              }
            }
          } finally { page.release(); }
          if (usable && !taskpool.Task.isCanceled()) {
            const copy = new pdfService.PdfDocument();
            try {
              if (copy.loadDocument(seed) === pdfService.ParseResult.PARSE_SUCCESS && copy.getPageCount() === 1) {
                copy.insertPageFromDocument(source, index, 1, 0).release();
                copy.deletePage(1, 1);
                if (!taskpool.Task.isCanceled() && copy.getPageCount() === 1 && copy.saveDocument(outputs[i]) === true) {
                  const size = fileIo.statSync(outputs[i]).size;
                  written = size >= 8 && size <= byteLimit;
                }
              }
            } finally { copy.releaseDocument(); }
          }
        }
      } catch { /* A page that cannot be copied independently keeps its preview. */ }
      result.push(written);
    }
    return result;
  } finally { source.releaseDocument(); }
}

export class IsolatedBoardPdfPages {
  private readonly paths = new Map<number, string>();

  constructor(indices: number[], outputs: string[], ready: boolean[]) {
    for (let i = 0; i < indices.length; i++) {
      if (ready[i] === true) this.paths.set(indices[i], outputs[i]);
    }
  }

  file(index: number): string | undefined { return this.paths.get(index); }

  async close(): Promise<void> {
    const paths = Array.from(this.paths.values());
    this.paths.clear();
    for (const path of paths) await fileIo.unlink(path).catch(() => {});
  }
}

function pdfSeed(): Uint8Array {
  let pdf = '%PDF-1.4\n';
  const offsets: number[] = [0];
  const objects: string[] = ['<< /Type /Catalog /Pages 2 0 R >>',
    '<< /Type /Pages /Count 1 /Kids [3 0 R] >>',
    '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 72 72] /Resources <<>> >>'];
  for (let i = 0; i < objects.length; i++) {
    offsets.push(pdf.length);
    pdf += (i + 1) + ' 0 obj\n' + objects[i] + '\nendobj\n';
  }
  const xref = pdf.length;
  pdf += 'xref\n0 4\n0000000000 65535 f \n';
  for (let i = 1; i < offsets.length; i++) pdf += offsets[i].toString().padStart(10, '0') + ' 00000 n \n';
  pdf += 'trailer\n<< /Size 4 /Root 1 0 R >>\nstartxref\n' + xref + '\n%%EOF\n';
  return util.TextEncoder.create('utf-8').encodeInto(pdf);
}

/** Open the source once for the selected pages in this batch. Only the private copies leave the worker. */
export async function isolateBoardPdfPages(input: string, indices: number[], cache: string, byteLimit: number,
  active: () => boolean): Promise<IsolatedBoardPdfPages | null> {
  if (!active() || !cache || indices.length === 0 || indices.length > BOARD_PDF_ISOLATION_BATCH ||
    new Set<number>(indices).size !== indices.length || indices.some((index: number): boolean => !Number.isInteger(index) || index < 0) ||
    !Number.isInteger(byteLimit) || byteLimit < 8) return null;
  const prefix = cache + '/board-pdf-' + util.generateRandomUUID();
  const seed = prefix + '-seed.pdf';
  const outputs = indices.map((_index: number, i: number): string => prefix + '-page-' + i + '.pdf');
  let ready: boolean[] = [];
  let timer = -1;
  try {
    await writeDocumentBytes(seed, pdfSeed());
    if (!active()) return null;
    const task = new taskpool.Task(isolateBoardPdfBatch, input, indices, seed, outputs, byteLimit);
    timer = setInterval(() => {
      if (active()) return;
      clearInterval(timer);
      try { taskpool.cancel(task); } catch {}
    }, 80);
    const copied = await taskpool.execute(task) as boolean[];
    if (!active() || !Array.isArray(copied) || copied.length !== indices.length) return null;
    ready = copied;
    return new IsolatedBoardPdfPages(indices, outputs, ready);
  } catch {
    return null;
  } finally {
    if (timer !== -1) clearInterval(timer);
    await fileIo.unlink(seed).catch(() => {});
    for (let i = 0; i < outputs.length; i++) {
      if (ready[i] !== true) await fileIo.unlink(outputs[i]).catch(() => {});
    }
  }
}

export interface BoardPdfRenderedTile {
  tile: BoardPdfTile;
  pixels: image.PixelMap;
}

export interface BoardPdfTileFallback {
  canRender(source: VerifiedBoardPdf): boolean;
  render(source: VerifiedBoardPdf, tile: BoardPdfTile): Promise<image.PixelMap | null>;
  reset(): void;
}

interface PdfTileRequest {
  id: string;
  source: VerifiedBoardPdf;
  tile: BoardPdfTile;
  retryKey: string;
}

interface PdfTileCacheEntry {
  demand: PdfTileRequest;
  pixels: image.PixelMap;
}

const PDF_CACHE_PIXELS = 8 * 1024 * 1024;
const PDF_TILE_TIMEOUT_MS = 4000;
const NATIVE_TILE_COOLDOWN_MS = 15000;
const PDF_TILE_ABANDONED_LIMIT = 2;
// Allow a regular imported page to refine while a maximum-sized attachment is winding down.
const PDF_TILE_IN_FLIGHT_BYTES = 224 * 1024 * 1024;

function pdfTileNow(): number {
  return systemDateTime.getUptime(systemDateTime.TimeType.ACTIVE, true) / 1e6;
}

/** One background tile at a time. Every request is bound to the board page's lifetime. */
export class BoardPdfTileCache {
  private directory: string = '';
  private rendered: (() => void) | null = null;
  private diagnostics: (() => boolean) | null = null;
  private nativeAvailable: (() => boolean) | null = null;
  private fallback: BoardPdfTileFallback | null = null;
  private nativeCooldown = new WeakMap<VerifiedBoardPdf, number>();
  private readonly tiles = new Map<string, PdfTileCacheEntry>();
  private readonly retries = new BoardPdfTileRetries();
  private pending: PdfTileRequest | null = null;
  private candidates: PdfTileRequest[] = [];
  private running: PdfTileRequest | null = null;
  private runningEpoch: number = -1;
  private runningCancelled = false;
  private keepRunning: boolean = false;
  private cancelAwait: (() => void) | null = null;
  private abandoned: number = 0;
  private abandonedBytes: number = 0;
  private timer: number = -1;
  private retryTimer: number = -1;
  private nextRetry: number = Number.POSITIVE_INFINITY;
  private retryAt: number = Number.POSITIVE_INFINITY;
  private epoch: number = 0;
  private framePixels: number = 0;
  private frameCount: number = 0;

  initialize(directory: string, rendered: () => void, diagnostics: () => boolean,
    nativeAvailable: (() => boolean) | null = null, fallback: BoardPdfTileFallback | null = null): void {
    this.directory = directory;
    this.rendered = rendered;
    this.diagnostics = diagnostics;
    this.nativeAvailable = nativeAvailable;
    this.fallback = fallback;
  }

  begin(): void {
    this.candidates = [];
    this.nextRetry = Number.POSITIVE_INFINITY;
    this.keepRunning = false;
    this.framePixels = 0;
    this.frameCount = 0;
  }

  tile(id: string, source: VerifiedBoardPdf, demand: BoardPdfTile): BoardPdfRenderedTile | null {
    if (!validBoardPdfTile(demand)) return null;
    const state = this.tiles.get(id);
    const reusable = state?.demand.source === source && boardPdfTileCovers(state.demand.tile, demand);
    const tile = reusable && state !== undefined ? state.demand.tile : demand;
    const pixels = tile.width * tile.height;
    if (this.frameCount >= 4 || this.framePixels + pixels > PDF_CACHE_PIXELS) return null;
    if (reusable && state !== undefined) {
      this.framePixels += pixels;
      this.frameCount++;
      this.tiles.delete(id);
      this.tiles.set(id, state);
      return { tile: state.demand.tile, pixels: state.pixels };
    }
    const key = boardPdfRetryKey(id, source.Sha256, demand);
    const requested: PdfTileRequest = { id: id, source: source, tile: demand, retryKey: key };
    if (this.runningEpoch === this.epoch && !this.runningCancelled && this.matches(this.running, requested)) {
      this.keepRunning = true;
      return null;
    }
    const now = pdfTileNow();
    const delay = this.retries.delay(key, now);
    if (delay === 0) {
      if (this.candidates.length < 8) this.candidates.push(requested);
    } else if (Number.isFinite(delay)) this.nextRetry = Math.min(this.nextRetry, now + delay);
    return null;
  }

  end(): void {
    if (this.running !== null && !this.keepRunning && !this.runningCancelled) {
      this.runningCancelled = true;
      this.cancelAwait?.();
    }
    this.scheduleRetry();
    const next = this.frameCount < 4 ? this.candidates.find((request: PdfTileRequest) =>
      this.framePixels + request.tile.width * request.tile.height <= PDF_CACHE_PIXELS &&
      (this.fallback?.canRender(request.source) === true ||
        (this.directory.length > 0 && this.hasNative() && this.nativeCapacity(request)))) : undefined;
    if (next === undefined || (!this.directory && this.fallback === null)) {
      this.clearQueued();
      return;
    }
    if (this.matches(this.pending, next)) {
      this.schedule();
      return;
    }
    this.clearQueued();
    this.pending = next;
    this.schedule();
  }

  reset(): void {
    this.epoch++;
    this.clearQueued();
    this.candidates = [];
    this.nextRetry = Number.POSITIVE_INFINITY;
    this.scheduleRetry();
    this.cancelAwait?.();
    this.fallback?.reset();
    for (const entry of this.tiles.values()) this.release(entry.pixels);
    this.tiles.clear();
    this.retries.clear();
    this.nativeCooldown = new WeakMap<VerifiedBoardPdf, number>();
  }

  private matches(old: PdfTileRequest | null, current: PdfTileRequest): boolean {
    return old !== null && old.id === current.id && old.source === current.source &&
      boardPdfTileCovers(old.tile, current.tile);
  }

  private clearQueued(): void {
    if (this.timer >= 0) clearTimeout(this.timer);
    this.timer = -1;
    this.pending = null;
  }

  private schedule(): void {
    if (this.running !== null || this.pending === null || this.timer >= 0 ||
      (this.fallback === null && !this.nativeCapacity(this.pending))) return;
    this.timer = setTimeout(() => {
      this.timer = -1;
      const task = this.pending;
      this.pending = null;
      if (task !== null) void this.render(task);
    }, 140);
  }

  private nativeCapacity(demand: PdfTileRequest): boolean {
    return this.abandoned < PDF_TILE_ABANDONED_LIMIT && demand.source.Bytes.length + this.abandonedBytes <= PDF_TILE_IN_FLIGHT_BYTES;
  }

  private scheduleRetry(): void {
    if (this.retryAt === this.nextRetry) return;
    if (this.retryTimer >= 0) clearTimeout(this.retryTimer);
    this.retryTimer = -1;
    this.retryAt = this.nextRetry;
    if (!Number.isFinite(this.retryAt)) return;
    this.retryTimer = setTimeout(() => {
      this.retryTimer = -1;
      this.retryAt = Number.POSITIVE_INFINITY;
      this.rendered?.();
    }, Math.max(1, Math.ceil(this.retryAt - pdfTileNow())));
  }

  private awaitTile(task: taskpool.Task, native: Promise<image.PixelMap | null>, path: string,
    crop: BoardPdfTile, bytes: number, diagnostics: boolean): Promise<image.PixelMap | null> {
    return new Promise<image.PixelMap | null>((resolve, reject) => {
      let left = false;
      const stop = (): void => { leave(false); };
      const leave = (timedOut: boolean): void => {
        if (left) return;
        left = true;
        this.cancelAwait = null;
        this.abandoned++;
        this.abandonedBytes += bytes;
        clearTimeout(timer);
        if (timedOut) pdfTileTrace(diagnostics, PdfTileStage.Timeout, crop.width, crop.height);
        try { taskpool.cancel(task); } catch {}
        resolve(null);
      };
      const timer = setTimeout(() => leave(true), PDF_TILE_TIMEOUT_MS);
      this.cancelAwait = stop;
      const settled = (): void => {
        clearTimeout(timer);
        if (this.cancelAwait === stop) this.cancelAwait = null;
        if (left) {
          this.abandoned--;
          this.abandonedBytes -= bytes;
          this.schedule();
          this.rendered?.();
        }
        void fileIo.unlink(path).catch(() => {});
      };
      void native.then((pixels: image.PixelMap | null): void => {
        settled();
        if (!left) resolve(pixels);
        else if (pixels !== null) this.release(pixels);
      }, (error: BusinessError): void => {
        settled();
        if (!left) reject(error);
      });
    });
  }

  private async nativeTile(demand: PdfTileRequest, diagnostics: boolean): Promise<image.PixelMap | null> {
    const crop = demand.tile;
    let path = '';
    let awaitingNative = false;
    let failure = PdfTileStage.CopyFailed;
    try {
      path = this.directory + '/board-pdf-' + util.generateRandomUUID() + '-render.pdf';
      pdfTileTrace(diagnostics, PdfTileStage.Copying);
      // The archive can hold a view into the ZIP. Transfer an exact, independently owned copy.
      const bytes = new Uint8Array(demand.source.Bytes.length);
      bytes.set(demand.source.Bytes);
      const buffer = bytes.buffer as ArrayBuffer;
      failure = PdfTileStage.TaskCreateFailed;
      const task = new taskpool.Task(paintPdfTile, path, buffer, crop.left, crop.top, crop.right, crop.bottom,
        crop.width, crop.height, diagnostics);
      task.setTransferList([buffer]);
      pdfTileTrace(diagnostics, PdfTileStage.Queued);
      failure = PdfTileStage.TaskRunFailed;
      const native = taskpool.execute(task) as Promise<image.PixelMap | null>;
      awaitingNative = true;
      const pixels = await this.awaitTile(task, native, path, crop, demand.source.Bytes.length, diagnostics);
      pdfTileTrace(diagnostics, PdfTileStage.Returned);
      return pixels;
    } catch (error) {
      const code = (error as BusinessError).code;
      pdfTileTrace(diagnostics, failure, crop.width, crop.height, Number.isInteger(code) ? code : 0);
      return null;
    } finally {
      if (path && !awaitingNative) await fileIo.unlink(path).catch(() => {});
    }
  }

  private async render(demand: PdfTileRequest): Promise<void> {
    const epoch = this.epoch;
    this.running = demand;
    this.runningEpoch = epoch;
    this.runningCancelled = false;
    this.keepRunning = true;
    const wanted = (): boolean => this.epoch === epoch && this.keepRunning && !this.runningCancelled;
    const diagnostics = this.diagnostics?.() === true;
    const crop = demand.tile;
    pdfTileTrace(diagnostics, PdfTileStage.Requested, crop.width, crop.height);
    let pixels: image.PixelMap | null = null;
    try {
      const fallback = this.fallback;
      const canUseWeb = fallback?.canRender(demand.source) === true;
      let drawn: BoardPdfTile | null = null;
      if (this.directory && this.hasNative() && this.nativeCapacity(demand) &&
        (!canUseWeb || (this.nativeCooldown.get(demand.source) ?? 0) <= pdfTileNow())) {
        pixels = await this.nativeTile(demand, diagnostics);
        drawn = pixels === null ? null : this.pixelCrop(crop, pixels);
        if (drawn === null && wanted()) {
          pdfTileTrace(diagnostics, PdfTileStage.TileFailed, crop.width, crop.height);
          if (canUseWeb) this.nativeCooldown.set(demand.source, pdfTileNow() + NATIVE_TILE_COOLDOWN_MS);
        }
      }
      if (drawn === null && fallback !== null && canUseWeb && wanted()) {
        if (pixels !== null) this.release(pixels);
        pixels = null;
        const stop = (): void => fallback.reset();
        this.cancelAwait = stop;
        pdfTileTrace(diagnostics, PdfTileStage.WebRequested, crop.width, crop.height);
        try { pixels = await fallback.render(demand.source, crop); }
        catch {}
        finally { if (this.cancelAwait === stop) this.cancelAwait = null; }
        drawn = pixels === null ? null : this.pixelCrop(crop, pixels);
        pdfTileTrace(diagnostics, drawn === null ? PdfTileStage.WebFailed : PdfTileStage.WebReturned, crop.width, crop.height);
      }
      if (!wanted()) {
        pdfTileTrace(diagnostics, PdfTileStage.Stale);
      } else if (pixels === null || drawn === null) {
        if (this.fallback?.canRender(demand.source) === true || this.hasNative()) {
          this.retries.failed(demand.retryKey, pdfTileNow());
        }
      } else {
        this.retries.succeeded(demand.retryKey);
        this.store({ id: demand.id, source: demand.source, retryKey: demand.retryKey, tile: drawn }, pixels);
        pixels = null;
      }
    } finally {
      if (pixels !== null) this.release(pixels);
      this.running = null;
      this.runningEpoch = -1;
      this.schedule();
      if (this.epoch === epoch) this.rendered?.();
    }
  }

  private hasNative(): boolean {
    try { return this.nativeAvailable?.() !== false; }
    catch { return false; }
  }

  private pixelCrop(crop: BoardPdfTile, pixels: image.PixelMap): BoardPdfTile | null {
    try {
      const size = pixels.getImageInfoSync().size;
      const tile: BoardPdfTile = { left: crop.left, top: crop.top, right: crop.right, bottom: crop.bottom,
        width: size.width, height: size.height };
      const aspect = size.width * crop.height / (size.height * crop.width);
      return validBoardPdfTile(tile) && Math.abs(aspect - 1) <= 0.02 && boardPdfTileCovers(tile, crop) ? tile : null;
    } catch { return null; }
  }

  private store(demand: PdfTileRequest, pixels: image.PixelMap): void {
    const existing = this.tiles.get(demand.id);
    if (existing !== undefined) this.release(existing.pixels);
    this.tiles.delete(demand.id);
    this.tiles.set(demand.id, { demand: demand, pixels: pixels });
    let count = 0;
    for (const entry of this.tiles.values()) count += entry.demand.tile.width * entry.demand.tile.height;
    for (const id of this.tiles.keys()) {
      if (count <= PDF_CACHE_PIXELS && this.tiles.size <= 4) break;
      const entry = this.tiles.get(id);
      if (entry === undefined) continue;
      count -= entry.demand.tile.width * entry.demand.tile.height;
      this.tiles.delete(id);
      this.release(entry.pixels);
    }
  }

  private release(pixels: image.PixelMap): void {
    setTimeout(() => { void pixels.release().catch(() => {}); }, 0);
  }
}
