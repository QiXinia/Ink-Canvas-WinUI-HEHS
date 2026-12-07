import {
  InkColor, InkPoint, InkStroke, Matrix3x2, PenNib, StrokeAttributes, TaperKind, decodePdfInkSummary,
  matrixToArray, multiplyMatrix, transformPointByMatrix
} from '@inkcanvas/core';
import type { PdfPageGeometry } from '@inkcanvas/core';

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
  const frame = copy.exportObjectFrame();
  if (frame !== null) {
    const old = new Matrix3x2(frame[4], frame[5], frame[6], frame[7], frame[8], frame[9]);
    copy.importObjectFrame(frame.slice(0, 4).concat(matrixToArray(multiplyMatrix(old, matrix))));
  }
  return copy;
}
