import { InkDocument, InkStroke, Matrix3x2, matrixToArray } from '@inkcanvas/core';
import type { VerifiedBoardPdf } from '@inkcanvas/core';
import type { BoardAsset, BoardPageInput } from '@inkcanvas/features';
import { transformPdfInk } from './PdfEditableInk';

// Courseware coordinates use a width of 1000. Apply exactly the same fit and quarter-turn to
// the page image and to editable strokes, without re-encoding or flattening the latter.
export function pdfBoardTransform(width: number, height: number, rotation: number,
  availableWidth: number, availableHeight: number, topInset: number = 0): Matrix3x2 {
  if (![width, height, availableWidth, availableHeight].every((n: number) => Number.isFinite(n) && n > 0) ||
    ![0, 90, 180, 270].includes(rotation)) throw new RangeError('Invalid PDF dimensions');
  const swapped = rotation === 90 || rotation === 270;
  const w = swapped ? height : width;
  const h = swapped ? width : height;
  const scale = Math.min(availableWidth * 0.94 / w, availableHeight * 0.94 / h);
  const left = (availableWidth - w * scale) / 2;
  const top = topInset + (availableHeight - h * scale) / 2;
  if (rotation === 90) return new Matrix3x2(0, scale, -scale, 0, left + w * scale, top);
  if (rotation === 180) return new Matrix3x2(-scale, 0, 0, -scale, left + w * scale, top + h * scale);
  if (rotation === 270) return new Matrix3x2(0, -scale, scale, 0, left, top + h * scale);
  return new Matrix3x2(scale, 0, 0, scale, left, top);
}

export function pdfBoardPage(document: InkDocument, size: number[], transform: Matrix3x2, image: string,
  title: string, id: () => string, vector?: VerifiedBoardPdf): BoardPageInput {
  const backdrop: BoardAsset = {
    Id: id(), Name: title + '.jpg', Data: image, ContentType: 'image/jpeg',
    Metadata: vector?.Metadata, PdfSource: vector,
    Left: 0, Top: 0, Width: size[0], Height: size[1], LayerOrder: 0, Opacity: 1, Transform: matrixToArray(transform)
  };
  const groups = new Map<string, string>();
  const strokes = document.Strokes.filter((stroke: InkStroke) => stroke.Count > 0)
    .map((stroke: InkStroke, index: number): InkStroke => {
      const copy = transformPdfInk(stroke, transform);
      copy.Id = id();
      copy.FileId = copy.Id;
      copy.LayerOrder = index + 1;
      if (copy.ShapeSource !== null) {
        const group = copy.ShapeSource.GroupId;
        const replacement = groups.get(group) ?? id();
        groups.set(group, replacement);
        copy.ShapeSource.GroupId = replacement;
      }
      return copy;
    });
  return { Strokes: strokes, Images: [backdrop], Name: title, InkLayers: document.InkLayerCount };
}
