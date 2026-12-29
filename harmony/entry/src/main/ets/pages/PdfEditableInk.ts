import {
  InkColor, InkPoint, InkStroke, Matrix3x2, PenNib, StrokeAttributes, TaperKind, decodePdfInkSummary,
  matrixToArray, multiplyMatrix, transformPointByMatrix
} from '@inkcanvas/core';
import type { PdfPageGeometry } from '@inkcanvas/core';
import { transformGeometry } from '@inkcanvas/ink';

export interface PdfInkRecord {
  page: number;
  width: number;
  data: string;
  layers: string;
  contours: string;
}

export interface RestoredPdfPages {
  indices: number[];
  pages: Map<number, InkStroke[]>;
  sourceIdentities: string[];
}

interface ImportedPdfStroke {
  SourceId: string;
  Ink: InkStroke;
}

function samePdfInk(a: InkStroke, b: InkStroke): boolean {
  if (a.Count !== b.Count || a.InkLayerIndex !== b.InkLayerIndex ||
    a.IsRecognizedShape !== b.IsRecognizedShape || a.InkWashSeed !== b.InkWashSeed) return false;
  const left = a.Attributes;
  const right = b.Attributes;
  if (left.Color.packedArgb() !== right.Color.packedArgb() || left.BaseWidth !== right.BaseWidth ||
    left.IsHighlighter !== right.IsHighlighter || left.HighlighterAlpha !== right.HighlighterAlpha ||
    left.TaperKind !== right.TaperKind || left.Nib !== right.Nib || left.NibRotation !== right.NibRotation) return false;
  for (let i = 0; i < a.Count; i++) {
    const p = a.Points[i];
    const q = b.Points[i];
    if (p.X !== q.X || p.Y !== q.Y || p.Pressure !== q.Pressure || p.Width !== q.Width || p.TimeMs !== q.TimeMs ||
      p.TiltX !== q.TiltX || p.TiltY !== q.TiltY || p.HasPressure !== q.HasPressure) return false;
  }
  return JSON.stringify(a.ShapeSource) === JSON.stringify(b.ShapeSource) &&
    JSON.stringify(a.InkWash) === JSON.stringify(b.InkWash) &&
    JSON.stringify(a.exportObjectFrame()) === JSON.stringify(b.exportObjectFrame());
}

function uniquePdfInk(groups: InkStroke[][]): ImportedPdfStroke[] {
  const unique = new Map<string, ImportedPdfStroke>();
  const legacy = new Map<string, string[]>();
  let comparePoints = 1000000;
  for (let i = groups.length - 1; i >= 0; i--) {
    for (const stroke of groups[i]) {
      const source = stroke.FileId ?? stroke.Id;
      let identity = source;
      // Older Harmony exports repeated a four-byte hash of the session-local stroke number.
      // Only that representation can split into distinct identities on a content collision.
      if (/^g([0-9a-f]{8})\1{3}$/.test(source) && unique.has(source)) {
        const candidates = legacy.get(source) ?? [source];
        const match = candidates.find((candidate: string): boolean => {
          const previous = unique.get(candidate)?.Ink;
          if (previous === undefined || previous.Count !== stroke.Count || comparePoints < stroke.Count) return false;
          comparePoints -= stroke.Count;
          return samePdfInk(previous, stroke);
        });
        identity = match ?? stroke.Id;
        if (match === undefined && candidates.length < 16) candidates.push(identity);
        legacy.set(source, candidates);
        if (identity !== source) stroke.FileId = identity;
      }
      unique.set(identity, { SourceId: source, Ink: stroke });
    }
  }
  const result = Array.from(unique.values());
  result.sort((a: ImportedPdfStroke, b: ImportedPdfStroke): number =>
    a.Ink.InkLayerIndex - b.Ink.InkLayerIndex || (a.Ink.LayerOrder ?? 0) - (b.Ink.LayerOrder ?? 0));
  return result;
}

// The bridge visits annotations from the end so stripPdfInk can remove them in place.
// Reverse groups only. The strokes within one stamp are already in their paint order.
export function restorePdfPages(records: PdfInkRecord[], count: number,
  decode: (text: string) => Uint8Array): RestoredPdfPages {
  const groups = new Map<number, InkStroke[][]>();
  const indices: number[] = [];
  const pages = new Map<number, InkStroke[]>();
  const sourceIdentities: string[] = [];
  for (let i = 0; i < records.length; i++) {
    const row = records[i];
    if (!Number.isInteger(row.page) || row.page < 0 || row.page >= count ||
      !Number.isFinite(row.width) || row.width < 1 || row.width > 1000000) continue;
    try {
      const layers = decode(row.layers);
      const strokes = restorePdfInk(decode(row.data), layers, decode(row.contours));
      if (strokes.length === 0 || (layers.length > 0 && layers.length !== strokes.length) ||
        layers.some((value: number): boolean => value >= 64)) continue;
      // The bridge reports the displayed, rotated CropBox width in points, including UserUnit.
      const k = 750 / row.width;
      const transform = new Matrix3x2(k, 0, 0, k, 0, 0);
      const list = groups.get(row.page) ?? [];
      list.push(strokes.map((stroke: InkStroke): InkStroke => transformPdfInk(stroke, transform)));
      groups.set(row.page, list);
      indices.push(i);
    } catch {
      // Strip only fully decoded annotations. Keep an unsupported original visible in the PDF.
    }
  }
  groups.forEach((list: InkStroke[][], page: number): void => {
    const restored = uniquePdfInk(list);
    const strokes: InkStroke[] = [];
    for (const entry of restored) {
      strokes.push(entry.Ink);
      sourceIdentities.push(page + '/' + entry.SourceId);
    }
    pages.set(page, strokes);
  });
  return { indices, pages, sourceIdentities };
}

export interface PdfInkWriteRecord {
  key: string;
  data: string;
  layer: number;
  contours?: number[];
}

export function restorePdfInk(data: Uint8Array, layers: Uint8Array, contours: Uint8Array): InkStroke[] {
  const summaries = decodePdfInkSummary(data);
  const filledContours = decodePdfContours(contours, summaries);
  return summaries.map((summary, index): InkStroke => {
    const attributes = new StrokeAttributes();
    attributes.Color = InkColor.fromPackedArgb(summary.Color);
    attributes.BaseWidth = summary.BaseWidth;
    attributes.IsHighlighter = summary.IsHighlighter;
    attributes.HighlighterAlpha = summary.HighlighterAlpha;
    attributes.TaperKind = summary.TaperKind as TaperKind;
    attributes.Nib = summary.Nib as PenNib;
    attributes.NibRotation = summary.NibRotation;
    const stroke = new InkStroke(attributes);
    stroke.FileId = summary.Id;
    stroke.InkLayerIndex = layers.length === summaries.length && layers[index] < 64 ? layers[index] : 0;
    stroke.LayerOrder = summary.LayerOrder;
    stroke.IsRecognizedShape = summary.IsRecognizedShape;
    stroke.InkWash = summary.InkWash ?? null;
    stroke.InkWashSeed = summary.InkWashSeed ?? 0;
    if (summary.ShapeSourceGroup !== null && summary.ShapeSourceProvider !== null && summary.ShapeSourceDefinition !== null) {
      stroke.ShapeSource = {
        GroupId: summary.ShapeSourceGroup, Provider: summary.ShapeSourceProvider, Definition: summary.ShapeSourceDefinition,
        FilledContourLengths: filledContours[index]
      };
    }
    stroke.restorePoints(summary.Points.map((point: number[], i: number): InkPoint => {
      const pen = summary.PenSamples?.[i];
      return new InkPoint(point[0], point[1], point[2], point[3], point[4], pen?.[1] ?? 0, pen?.[2] ?? 0, pen?.[0] === 1);
    }));
    stroke.importObjectFrame(summary.ObjectFrame);
    stroke.complete();
    return stroke;
  });
}

function decodePdfContours(data: Uint8Array, summaries: ReturnType<typeof decodePdfInkSummary>): Array<number[] | undefined> {
  const strokeCount = summaries.length;
  const result: Array<number[] | undefined> = new Array<number[] | undefined>(strokeCount);
  if (data.length === 0) return result;
  const view = new DataView(data.buffer, data.byteOffset, data.byteLength);
  let offset = 0;
  let prior = -1;
  while (offset + 4 <= data.length) {
    const index = view.getInt32(offset, true);
    offset += 4;
    if (index === -1) {
      if (offset !== data.length) throw new Error('PDF 轮廓数据尾部无效');
      return result;
    }
    if (offset + 4 > data.length || index <= prior || index >= strokeCount) throw new Error('PDF 轮廓索引无效');
    prior = index;
    const count = view.getInt32(offset, true);
    offset += 4;
    if (count <= 0 || count > 10000 || offset + count * 4 > data.length) throw new Error('PDF 轮廓数量无效');
    const lengths: number[] = [];
    let total = 0;
    for (let ring = 0; ring < count; ring++) {
      const length = view.getInt32(offset, true);
      offset += 4;
      if (length < 3 || (total += length) > summaries[index].Points.length) throw new Error('PDF 轮廓点数无效');
      lengths.push(length);
    }
    if (total !== summaries[index].Points.length || summaries[index].ShapeSourceGroup === null) {
      throw new Error('PDF 轮廓与墨迹不匹配');
    }
    result[index] = lengths;
  }
  throw new Error('PDF 轮廓数据不完整');
}

export function pdfInkTransform(before: PdfPageGeometry, after: PdfPageGeometry, worldScale: number): Matrix3x2 {
  const origin = after.FromPdf(before.ToPdf({ X: 0, Y: 0 }));
  const x = after.FromPdf(before.ToPdf({ X: 1, Y: 0 }));
  const y = after.FromPdf(before.ToPdf({ X: 0, Y: 1 }));
  return new Matrix3x2((x.X - origin.X) * worldScale, (x.Y - origin.Y) * worldScale,
    (y.X - origin.X) * worldScale, (y.Y - origin.Y) * worldScale, origin.X, origin.Y);
}

export function transformPdfInk(stroke: InkStroke, matrix: Matrix3x2): InkStroke {
  const copy = stroke.clone();
  const scale = Math.hypot(matrix.M11, matrix.M12);
  copy.Attributes.BaseWidth *= scale;
  copy.Attributes.NibRotation += Math.atan2(matrix.M12, matrix.M11);
  copy.restorePoints(stroke.Points.map((point: InkPoint): InkPoint => {
    const position = transformPointByMatrix(matrix, point.X, point.Y);
    return new InkPoint(position.X, position.Y, point.Pressure, point.Width * scale, point.TimeMs,
      point.TiltX, point.TiltY, point.HasPressure);
  }));
  transformGeometry(copy, matrix);
  const frame = copy.exportObjectFrame();
  if (frame !== null) {
    const old = new Matrix3x2(frame[4], frame[5], frame[6], frame[7], frame[8], frame[9]);
    copy.importObjectFrame(frame.slice(0, 4).concat(matrixToArray(multiplyMatrix(old, matrix))));
  }
  return copy;
}
