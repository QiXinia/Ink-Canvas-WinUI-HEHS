import { taskpool, util } from '@kit.ArkTS';
import { fileIo } from '@kit.CoreFileKit';
import { pdfService } from '@kit.PDFKit';
import { image } from '@kit.ImageKit';
import type { BusinessError } from '@kit.BasicServicesKit';
import { hilog } from '@kit.PerformanceAnalysisKit';
import { DEBUG } from 'BuildProfile';
import { writeDocumentBytes } from '@inkcanvas/platform';
import type { VerifiedBoardPdf } from '@inkcanvas/core';
import { boardPdfTileCovers } from './BoardPdfViewport';
import type { BoardPdfTile } from './BoardPdfViewport';

enum PdfTileStage {
  Requested = 'tile-requested',
  Failed = 'tile-failed',
  Stale = 'tile-stale'
}

function pdfTileTrace(enabled: boolean, stage: PdfTileStage, width: number = 0, height: number = 0, code: number = 0): void {
  if (DEBUG && enabled) hilog.info(0, 'InkCanvasBoardPdf',
    'stage=%{public}s width=%{public}d height=%{public}d code=%{public}d', stage, width, height, code);
}

@Concurrent
async function paintPdfTile(path: string, left: number, top: number, right: number, bottom: number,
  width: number, height: number, diagnostics: boolean): Promise<image.PixelMap | null> {
  const trace = (stage: string, width: number, height: number, code: number = 0): void => {
    if (DEBUG && diagnostics) hilog.info(0, 'InkCanvasBoardPdf',
      'stage=%{public}s width=%{public}d height=%{public}d code=%{public}d', stage, width, height, code);
  };
  const pdf = new pdfService.PdfDocument();
  try {
    if (taskpool.Task.isCanceled()) return null;
    trace('native-opening', width, height);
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
        const size = (await pixels.getImageInfo()).size;
        trace('native-size', size.width, size.height);
        // Native versions may round the bitmap dimensions. The PDF region is
        // still the same, provided the aspect ratio and pixel budget agree.
        const aspect = size.width * height / (size.height * width);
        if (!taskpool.Task.isCanceled() && size.width > 0 && size.height > 0 &&
          Math.abs(aspect - 1) <= 0.02 && size.width >= width * 0.8 && size.height >= height * 0.8 &&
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
    trace('tile-failed', width, height, Number.isInteger(code) ? code : 0);
    return null;
  } finally { pdf.releaseDocument(); }
}

@Concurrent
async function paintPdfPreview(path: string): Promise<image.PixelMap | null> {
  const pdf = new pdfService.PdfDocument();
  try {
    if (taskpool.Task.isCanceled() || pdf.loadDocument(path) !== pdfService.ParseResult.PARSE_SUCCESS ||
      pdf.getPageCount() !== 1 || pdf.isEncrypted(path)) return null;
    const page = pdf.getPage(0);
    try {
      const matrix = new pdfService.PdfMatrix();
      const width = page.getWidth();
      const height = page.getHeight();
      if (![width, height].every((value: number) => Number.isFinite(value) && value > 0 && value <= 100000)) return null;
      const scale = Math.min(2, 1800 / Math.max(width, height));
      matrix.x = 0;
      matrix.y = 0;
      matrix.width = width;
      matrix.height = height;
      matrix.rotate = 0;
      const pixels = page.getAreaPixelMap(matrix, Math.max(1, Math.round(width * scale)),
        Math.max(1, Math.round(height * scale)), false, false);
      try {
        if (!taskpool.Task.isCanceled()) {
          pixels.setTransferDetached(true);
          return pixels;
        }
      } catch {}
      await pixels.release();
      return null;
    } finally { page.release(); }
  } finally { pdf.releaseDocument(); }
}

@Concurrent
function isolateBoardPdfPage(input: string, index: number, seed: string, output: string): boolean {
  const source = new pdfService.PdfDocument();
  try {
    if (taskpool.Task.isCanceled() || source.loadDocument(input) !== pdfService.ParseResult.PARSE_SUCCESS ||
      source.isEncrypted(input) || index < 0 || index >= source.getPageCount()) return false;
    const page = source.getPage(index);
    try {
      if (page.getAnnotations().length > 0) return false;
      const media = page.getBox(pdfService.BoxType.BOX_MEDIA);
      for (const kind of [pdfService.BoxType.BOX_CROP, pdfService.BoxType.BOX_BLEED,
        pdfService.BoxType.BOX_TRIM, pdfService.BoxType.BOX_ART]) {
        const box = page.getBox(kind);
        if (box.left !== media.left || box.right !== media.right || box.top !== media.top ||
          box.bottom !== media.bottom) return false;
      }
    } finally { page.release(); }
    const copy = new pdfService.PdfDocument();
    try {
      if (copy.loadDocument(seed) !== pdfService.ParseResult.PARSE_SUCCESS || copy.getPageCount() !== 1) return false;
      copy.insertPageFromDocument(source, index, 1, 0).release();
      copy.deletePage(1, 1);
      return !taskpool.Task.isCanceled() && copy.getPageCount() === 1 && copy.saveDocument(output) === true;
    } finally { copy.releaseDocument(); }
  } finally { source.releaseDocument(); }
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

/** Use the bounded native reader to isolate a large input page before strict WebView sanitation. */
export async function withIsolatedBoardPdf(input: string, index: number, cache: string,
  use: (path: string) => Promise<Uint8Array | null>): Promise<Uint8Array | null> {
  const prefix = cache + '/board-pdf-' + util.generateRandomUUID();
  const seed = prefix + '-seed.pdf';
  const page = prefix + '-page.pdf';
  try {
    await writeDocumentBytes(seed, pdfSeed());
    const ok = await taskpool.execute(isolateBoardPdfPage, input, index, seed, page) as boolean;
    return ok ? await use(page) : null;
  } catch {
    return null;
  } finally {
    await fileIo.unlink(seed).catch(() => {});
    await fileIo.unlink(page).catch(() => {});
  }
}

export async function renderBoardPdfPreview(source: VerifiedBoardPdf, cache: string): Promise<Uint8Array | null> {
  const path = cache + '/board-pdf-' + util.generateRandomUUID() + '-preview.pdf';
  try {
    await writeDocumentBytes(path, source.Bytes);
    const pixels = await taskpool.execute(paintPdfPreview, path) as image.PixelMap | null;
    if (pixels === null) return null;
    try {
      const packer = image.createImagePacker();
      try { return new Uint8Array(await packer.packToData(pixels, { format: 'image/jpeg', quality: 96 })); }
      finally { await packer.release(); }
    } finally { await pixels.release(); }
  } catch {
    return null;
  } finally { await fileIo.unlink(path).catch(() => {}); }
}

export interface BoardPdfRenderedTile {
  tile: BoardPdfTile;
  pixels: image.PixelMap;
}

interface PdfTileRequest {
  id: string;
  source: VerifiedBoardPdf;
  tile: BoardPdfTile;
}

interface PdfTileCacheEntry {
  demand: PdfTileRequest;
  pixels: image.PixelMap;
}

const PDF_CACHE_PIXELS = 8 * 1024 * 1024;

/** One background tile at a time. Every request is bound to the board page's lifetime. */
export class BoardPdfTileCache {
  private directory: string = '';
  private rendered: (() => void) | null = null;
  private diagnostics: (() => boolean) | null = null;
  private readonly tiles = new Map<string, PdfTileCacheEntry>();
  private readonly failed = new Set<string>();
  private pending: PdfTileRequest | null = null;
  private next: PdfTileRequest | null = null;
  private running: PdfTileRequest | null = null;
  private runningEpoch: number = -1;
  private timer: number = -1;
  private epoch: number = 0;
  private framePixels: number = 0;
  private frameCount: number = 0;

  initialize(directory: string, rendered: () => void, diagnostics: () => boolean): void {
    this.directory = directory;
    this.rendered = rendered;
    this.diagnostics = diagnostics;
  }

  begin(): void {
    this.next = null;
    this.framePixels = 0;
    this.frameCount = 0;
  }

  tile(id: string, source: VerifiedBoardPdf, demand: BoardPdfTile): BoardPdfRenderedTile | null {
    const state = this.tiles.get(id);
    const reusable = state?.demand.source === source && boardPdfTileCovers(state.demand.tile, demand);
    const tile = reusable && state !== undefined ? state.demand.tile : demand;
    const pixels = tile.width * tile.height;
    if (this.frameCount >= 4 || this.framePixels + pixels > PDF_CACHE_PIXELS) return null;
    this.framePixels += pixels;
    this.frameCount++;
    if (reusable && state !== undefined) {
      this.tiles.delete(id);
      this.tiles.set(id, state);
      return { tile: state.demand.tile, pixels: state.pixels };
    }
    if (this.next === null && !this.failed.has(source.Sha256)) this.next = { id: id, source: source, tile: demand };
    return null;
  }

  end(): void {
    if (!this.directory || this.next === null) {
      this.clearQueued();
      return;
    }
    if (this.epoch === this.runningEpoch && this.matches(this.running, this.next)) {
      this.clearQueued();
      return;
    }
    if (this.matches(this.pending, this.next)) {
      if (this.timer < 0 && this.running === null) this.schedule();
      return;
    }
    this.clearQueued();
    this.pending = this.next;
    if (this.running === null) this.schedule();
  }

  reset(): void {
    this.epoch++;
    this.clearQueued();
    this.next = null;
    for (const entry of this.tiles.values()) this.release(entry.pixels);
    this.tiles.clear();
    this.failed.clear();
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
    this.timer = setTimeout(() => {
      this.timer = -1;
      const task = this.pending;
      this.pending = null;
      if (task !== null) void this.render(task);
    }, 140);
  }

  private async render(demand: PdfTileRequest): Promise<void> {
    const epoch = this.epoch;
    this.running = demand;
    this.runningEpoch = epoch;
    const diagnostics = this.diagnostics?.() === true;
    const crop = demand.tile;
    pdfTileTrace(diagnostics, PdfTileStage.Requested, crop.width, crop.height);
    const path = this.directory + '/board-pdf-' + util.generateRandomUUID() + '-render.pdf';
    try {
      await writeDocumentBytes(path, demand.source.Bytes);
      if (this.epoch !== epoch) return;
      const task = new taskpool.Task(paintPdfTile, path, crop.left, crop.top, crop.right, crop.bottom,
        crop.width, crop.height, diagnostics);
      const pixels = await taskpool.execute(task) as image.PixelMap | null;
      if (this.epoch !== epoch) {
        pdfTileTrace(diagnostics, PdfTileStage.Stale);
        if (pixels !== null) this.release(pixels);
        return;
      }
      if (pixels === null) {
        this.failed.add(demand.source.Sha256);
      } else if (this.matches(demand, this.next ?? demand)) {
        const size = (await pixels.getImageInfo()).size;
        if (this.epoch !== epoch) this.release(pixels);
        else this.store({ id: demand.id, source: demand.source, tile: {
          left: crop.left, top: crop.top, right: crop.right, bottom: crop.bottom, width: size.width, height: size.height
        } }, pixels);
      } else this.release(pixels);
    } catch (error) {
      const code = (error as BusinessError).code;
      pdfTileTrace(diagnostics, PdfTileStage.Failed, crop.width, crop.height, Number.isInteger(code) ? code : 0);
      if (this.epoch === epoch) this.failed.add(demand.source.Sha256);
    } finally {
      await fileIo.unlink(path).catch(() => {});
      this.running = null;
      this.runningEpoch = -1;
      if (this.pending !== null && this.timer < 0) this.schedule();
      if (this.epoch === epoch) this.rendered?.();
    }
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
