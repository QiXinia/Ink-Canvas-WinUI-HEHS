// @parity src/InkCanvas.Features/Ppt/PptInteropService.cs（PDF 替代路径）
// PDF Kit：逐页渲染为 PixelMap，供课件背景 Image 使用；syscap 已核实。
import { pdfService } from '@kit.PDFKit';
import { pdfKitGeometry } from './PdfKitGeometry';
import { image } from '@kit.ImageKit';
import { PdfPageGeometry, pdfHighlight } from '@inkcanvas/core';
import type { PdfOutlineItem, PdfSearchHit } from '@inkcanvas/core';

export enum PdfOpenResult { Opened, PasswordRequired, Invalid, Unavailable }

export class PdfPageSource {
  private doc: pdfService.PdfDocument | null = null;
  private searchVersion: number = 0;
  private runningSearch: Promise<void> | null = null;
  private geometries: Map<number, PdfPageGeometry> = new Map();

  open(path: string, password: string = ''): PdfOpenResult {
    this.close();
    if (!canIUse('SystemCapability.OfficeService.PDFService.Core')) return PdfOpenResult.Unavailable;
    try {
      const doc = new pdfService.PdfDocument();
      try {
        const result = doc.loadDocument(path, password);
        if (result === pdfService.ParseResult.PARSE_ERROR_PASSWORD) return PdfOpenResult.PasswordRequired;
        if (result !== pdfService.ParseResult.PARSE_SUCCESS || doc.getPageCount() <= 0) return PdfOpenResult.Invalid;
        this.doc = doc;
        return PdfOpenResult.Opened;
      } finally {
        if (this.doc !== doc) doc.releaseDocument();
      }
    } catch {
      return PdfOpenResult.Invalid;
    }
  }

  // Includes owner-protected PDFs that can be viewed without typing a password.
  // An unavailable or failed encryption check must never enable automatic persistence.
  allowsRecovery(path: string): boolean {
    try { return this.doc !== null && this.doc.isEncrypted(path) === false; }
    catch { return false; }
  }

  get PageCount(): number {
    return this.doc === null ? 0 : this.doc.getPageCount();
  }

  pageSize(index: number): number[] {
    if (this.doc === null || index < 0 || index >= this.doc.getPageCount()) {
      return [0, 0];
    }
    const page = this.doc.getPage(index);
    try {
      const geometry = pdfKitGeometry(page);
      this.geometries.set(index, geometry);
      return geometry.NormalizedRotation === 90 || geometry.NormalizedRotation === 270 ?
        [geometry.Height, geometry.Width] : [geometry.Width, geometry.Height];
    } finally {
      page.release();
    }
  }

  renderPage(index: number): image.PixelMap | null {
    if (this.doc === null || index < 0 || index >= this.doc.getPageCount()) {
      return null;
    }
    try {
      const page = this.doc.getPage(index);
      try {
        return page.getPagePixelMap();
      } finally {
        page.release();
      }
    } catch {
      return null;
    }
  }

  outline(): PdfOutlineItem[] {
    const items: PdfOutlineItem[] = [];
    const count = this.PageCount;
    let visited = 0;
    const walk = (bookmarks: pdfService.Bookmark[], depth: number): void => {
      for (const bookmark of bookmarks) {
        if (++visited > 2000) return;
        try {
          const title = bookmark.getBookmarkInfo().title.trim().slice(0, 256);
          const page = bookmark.getDestInfo().pageIndex;
          if (title && Number.isInteger(page) && page >= 0 && page < count) items.push({ title, page, depth });
        } catch { /* A grouping node may have children but no destination. */ }
        try {
          if (depth < 12 && bookmark.hasChild()) walk(bookmark.getChildren(), depth + 1);
        } catch { /* Keep usable siblings when one branch is malformed. */ }
      }
    };
    try {
      if (this.doc !== null) walk(this.doc.getRootBookmarks(), 0);
    } catch { /* Documents without a usable outline still support search. */ }
    return items;
  }

  cancelSearch(): void {
    this.searchVersion++;
  }

  async search(query: string): Promise<PdfSearchHit[]> {
    const version = ++this.searchVersion;
    const doc = this.doc;
    const term = query.trim();
    if (doc === null || !term) return [];
    // PDF Kit stops at page boundaries. Drain the prior search before reusing its native document.
    if (this.runningSearch !== null) await this.runningSearch.catch(() => {});
    if (version !== this.searchVersion) return [];
    const hits: PdfSearchHit[] = [];
    const count = doc.getPageCount();
    const running = doc.searchKey(term, (results: pdfService.SearchResultData[]): boolean => {
      if (version !== this.searchVersion) return true;
      for (const result of results) {
        const page = result.pageIndex;
        if (!Number.isInteger(page) || page < 0 || page >= count) continue;
        const hit: PdfSearchHit = { page, preview: result.contextString, boxes: [] };
        const geometry = this.geometries.get(page);
        if (geometry !== undefined) {
          for (const rect of result.rects) {
            const box = pdfHighlight(geometry, rect.left, rect.top, rect.right, rect.bottom);
            if (box !== null) hit.boxes.push(box);
            if (hit.boxes.length >= 64) break;
          }
        }
        hits.push(hit);
        if (hits.length >= 500) return true;
      }
      return false;
    }, { contextStringLength: 100 });
    this.runningSearch = running;
    try {
      await running;
      return version === this.searchVersion ? hits : [];
    } finally {
      if (this.runningSearch === running) this.runningSearch = null;
    }
  }

  close(): void {
    this.cancelSearch();
    this.geometries.clear();
    const doc = this.doc;
    this.doc = null;
    if (doc === null) return;
    const running = this.runningSearch;
    this.runningSearch = null;
    if (running === null) doc.releaseDocument();
    else void running.catch(() => {}).then(() => doc.releaseDocument());
  }
}
