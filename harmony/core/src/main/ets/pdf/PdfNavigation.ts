// @parity src/InkCanvas.Modules.Pdf/PdfWindow.Search.cs
import { PdfPageGeometry } from './PdfLayout';

export interface PdfOutlineItem {
  title: string;
  page: number;
  depth: number;
}

// Fractions of a displayed page. Single page and continuous reading use different scales.
export interface PdfHighlight {
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface PdfSearchHit {
  page: number;
  preview: string;
  boxes: PdfHighlight[];
}

export function pdfHighlight(geometry: PdfPageGeometry, left: number, top: number,
  right: number, bottom: number): PdfHighlight | null {
  const width = geometry.DipWidth;
  const height = geometry.DipHeight;
  if (!(width > 0 && height > 0)) return null;
  const start = geometry.FromPdf({ X: left, Y: top });
  const end = geometry.FromPdf({ X: right, Y: bottom });
  const x = Math.max(0, Math.min(start.X, end.X) / width);
  const y = Math.max(0, Math.min(start.Y, end.Y) / height);
  const x2 = Math.min(1, Math.max(start.X, end.X) / width);
  const y2 = Math.min(1, Math.max(start.Y, end.Y) / height);
  if (!(x2 > x && y2 > y)) return null;
  return { x, y, width: x2 - x, height: y2 - y };
}

export function pdfSearchIndex(current: number, count: number, direction: number): number {
  if (count <= 0) return -1;
  if (current < 0 || current >= count) return direction < 0 ? count - 1 : 0;
  return (current + count + (direction < 0 ? -1 : 1)) % count;
}
