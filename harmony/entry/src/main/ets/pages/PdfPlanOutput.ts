import { InkStroke } from '@inkcanvas/core';
import { buildPdfStamp, exportInkTransform } from './OfficePdf';
import type { PdfPageSize } from './OfficePdf';
import { transformPdfInk } from './PdfEditableInk';
import { MAX_DOCUMENT, MAX_PDF_PAGES } from './OfficeContract';

export interface PdfPlanSize {
  page: number;
  width: number;
  height: number;
  canExpand: boolean;
}

export interface PdfPlanRecord {
  page: number;
  data: string;
  layers: string;
  contours: string;
  appearance: string;
  alphas: number[];
  margins?: number[];
}

// Triples are the same as Kotlin's PdfArrangement. Rotation is relative to the displayed
// input page, indexed by source. Returned sizes and stamps use output page indices.
export function pdfPlanArguments(count: number, order: number[], rotations: number[],
  pages: Map<number, InkStroke[]>): number[] {
  if (!Number.isInteger(count) || count < 1 || count > MAX_PDF_PAGES || order.length < 1 ||
    order.length > count || new Set<number>(order).size !== order.length) throw new Error('Invalid PDF page order');
  const result: number[] = [];
  for (const source of order) {
    const turns = (rotations[source] ?? 0) / 90;
    if (!Number.isInteger(source) || source < 0 || source >= count ||
      !Number.isInteger(turns) || turns < 0 || turns > 3) throw new Error('Invalid PDF page');
    result.push(source, turns, (pages.get(source)?.length ?? 0) > 0 ? 1 : 0);
  }
  return result;
}

function stampMargins(strokes: InkStroke[], paper: PdfPageSize): number[] {
  let left = 0;
  let top = 0;
  let right = 0;
  let bottom = 0;
  for (const stroke of strokes) {
    for (const point of stroke.Points) {
      const pad = 0.375 * Math.max(point.Width, stroke.Attributes.BaseWidth) + 3;
      const x = point.X * 0.75;
      const y = point.Y * 0.75;
      left = Math.max(left, pad - x);
      top = Math.max(top, pad - y);
      right = Math.max(right, x + pad - paper.width);
      bottom = Math.max(bottom, y + pad - paper.height);
    }
  }
  return [left, top, right, bottom].map((value: number): number => Math.ceil(value));
}

export interface PdfPlanResult {
  limited: boolean;
  strokes: number;
}

// Produce one bounded JSON record at a time. The native sink can stream it directly to a
// temporary file and re-use the normal chunked transport without retaining every appearance.
export async function writePdfPlanRecords(triples: number[], sizes: PdfPlanSize[],
  pages: Map<number, InkStroke[]>, smooth: boolean, compress: (bytes: Uint8Array) => Promise<Uint8Array>,
  encode: (bytes: Uint8Array) => string, sink: (text: string) => void): Promise<PdfPlanResult> {
  const result: PdfPlanResult = { limited: false, strokes: 0 };
  let index = 0;
  let remaining = MAX_DOCUMENT - 2;
  sink('[');
  for (let pos = 0; pos < triples.length; pos += 3) {
    if (!triples[pos + 2]) continue;
    const source = pages.get(triples[pos]);
    const size = sizes[index];
    if (!source?.length || !size || size.page !== pos / 3 || typeof size.canExpand !== 'boolean' ||
      !Number.isFinite(size.width) || !Number.isFinite(size.height) || size.width < 1 || size.height < 1 ||
      size.width > 1000000 || size.height > 1000000) throw new Error('Invalid PDF output geometry');
    result.strokes += source.length;
    if (result.strokes > 32000) throw new Error('Too many PDF strokes');
    const paper: PdfPageSize = { width: size.width, height: size.height };
    const rotation = exportInkTransform(paper, triples[pos + 1] * 90);
    let strokes = source.map((stroke: InkStroke): InkStroke => transformPdfInk(stroke, rotation));
    const margins = stampMargins(strokes, paper);
    const overflow = margins.some((value: number): boolean => value > 0);
    if (overflow && size.canExpand) {
      paper.width += margins[0] + margins[2];
      paper.height += margins[1] + margins[3];
      if (paper.width > 1000000 || paper.height > 1000000) throw new Error('PDF margin out of range');
      rotation.M31 += margins[0] * 4 / 3;
      rotation.M32 += margins[1] * 4 / 3;
      strokes = source.map((stroke: InkStroke): InkStroke => transformPdfInk(stroke, rotation));
    } else if (overflow) {
      result.limited = true;
    }
    const stamp = buildPdfStamp(strokes, paper, smooth);
    const appearance = await compress(stamp.appearance);
    const total = stamp.data.length + stamp.layers.length + stamp.contours.length + appearance.length;
    if (!appearance.length || total * 4 / 3 > remaining) throw new Error('PDF stamp too large');
    const entry: PdfPlanRecord = {
      page: size.page, data: encode(stamp.data), layers: encode(stamp.layers),
      contours: stamp.contours.length > 0 ? encode(stamp.contours) : '', appearance: encode(appearance),
      alphas: stamp.alphas
    };
    if (overflow && size.canExpand) entry.margins = margins;
    const row = (index > 0 ? ',' : '') + JSON.stringify(entry);
    remaining -= row.length;
    if (remaining < 0) throw new Error('PDF stamps too large');
    sink(row);
    index++;
  }
  if (index !== sizes.length) throw new Error('Incomplete PDF stamp geometry');
  sink(']');
  return result;
}
