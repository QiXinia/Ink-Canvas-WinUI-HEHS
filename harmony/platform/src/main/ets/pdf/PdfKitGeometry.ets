import { pdfService } from '@kit.PDFKit';
import { PdfPageGeometry } from '@inkcanvas/core';

// Display, search and annotation export must use the same page origin and rotation.
// CropBox is optional. A PDF with a translated MediaBox need not start at (0, 0).
export function pdfKitGeometry(page: pdfService.PdfPage): PdfPageGeometry {
  let rotation = 0;
  try { rotation = page.getRotation(); } catch {}
  for (const kind of [pdfService.BoxType.BOX_CROP, pdfService.BoxType.BOX_MEDIA]) {
    try {
      const box = page.getBox(kind);
      if (box.right > box.left && box.top > box.bottom &&
        Number.isFinite(box.right - box.left) && Number.isFinite(box.top - box.bottom)) {
        return new PdfPageGeometry(box.left, box.bottom, box.right, box.top, rotation);
      }
    } catch { /* Try the next available page box. */ }
  }
  const swapped = rotation === 90 || rotation === 270;
  const width = page.getWidth();
  const height = page.getHeight();
  return new PdfPageGeometry(0, 0, swapped ? height : width, swapped ? width : height, rotation);
}
