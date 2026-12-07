// @parity src/InkCanvas.Features/Ppt/PptInteropService.cs（PDF 替代路径）
// PDF Kit：逐页渲染为 PixelMap，供课件背景 Image 使用；syscap 已核实。
import { pdfService } from '@kit.PDFKit';
import { image } from '@kit.ImageKit';

export enum PdfOpenResult { Opened, PasswordRequired, Invalid, Unavailable }

export class PdfPageSource {
  private doc: pdfService.PdfDocument | null = null;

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

  get PageCount(): number {
    return this.doc === null ? 0 : this.doc.getPageCount();
  }

  pageSize(index: number): number[] {
    if (this.doc === null || index < 0 || index >= this.doc.getPageCount()) {
      return [0, 0];
    }
    const page = this.doc.getPage(index);
    try {
      const crop = page.getBox(pdfService.BoxType.BOX_CROP);
      if (crop.right > crop.left && crop.top > crop.bottom) {
        const width = crop.right - crop.left;
        const height = crop.top - crop.bottom;
        const rotation = page.getRotation();
        return rotation === 90 || rotation === 270 ? [height, width] : [width, height];
      }
      return [page.getWidth(), page.getHeight()];
    } catch {
      return [page.getWidth(), page.getHeight()];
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

  close(): void {
    if (this.doc !== null) {
      this.doc.releaseDocument();
      this.doc = null;
    }
  }
}
