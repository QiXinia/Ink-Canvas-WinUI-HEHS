import type { InkStroke } from '@inkcanvas/core';

export interface PreviewItem {
  box: number[];
  label: string;
  source: string;
}

export interface MiniStroke {
  points: number[];
  color: string;
  width: number;
}

export interface BoardPreview {
  name: string;
  paper: string;
  pattern?: string;
  paperBox?: number[];
  paths: MiniStroke[];
  items: PreviewItem[];
}

// Only visible page cards request a model. Cap the samples per stroke and per page
// independently so opening a 99-page board never allocates 99 full-size canvases.
export function boardPreview(name: string, paper: string, strokes: InkStroke[], objects: PreviewItem[],
  width: number, height: number, viewport: number[], pattern: string = '', documentBounds?: number[]): BoardPreview {
  const paths: MiniStroke[] = [];
  const sourceWidth = Math.max(1, viewport[0] || width);
  const sourceHeight = Math.max(1, viewport[1] || height);
  let left = 0;
  let top = 0;
  let right = sourceWidth;
  let bottom = sourceHeight;
  const items = objects.slice(0, 40).filter((item: PreviewItem) => item.box.length === 4 &&
    item.box.every((n: number) => Number.isFinite(n)) && item.box[2] > item.box[0] && item.box[3] > item.box[1]);
  for (const item of items) {
    left = Math.min(left, item.box[0]);
    top = Math.min(top, item.box[1]);
    right = Math.max(right, item.box[2]);
    bottom = Math.max(bottom, item.box[3]);
  }
  const total = Math.min(strokes.length, 160);
  for (let n = 0; n < total; n++) {
    const stroke = strokes[Math.round(n * (strokes.length - 1) / Math.max(1, total - 1))];
    const count = Math.min(40, stroke.Count);
    const points: number[] = [];
    for (let i = 0; i < count; i++) {
      const point = stroke.Points[Math.round(i * (stroke.Count - 1) / Math.max(1, count - 1))];
      if (!Number.isFinite(point.X) || !Number.isFinite(point.Y)) continue;
      left = Math.min(left, point.X);
      top = Math.min(top, point.Y);
      right = Math.max(right, point.X);
      bottom = Math.max(bottom, point.Y);
      points.push(point.X, point.Y);
    }
    if (points.length === 0) continue;
    const attr = stroke.Attributes;
    const ink = attr.IsHighlighter ? attr.Color.withAlpha(attr.HighlighterAlpha) : attr.Color;
    paths.push({ points: points, color: '#' + (ink.packedArgb() >>> 0).toString(16).padStart(8, '0'),
      width: attr.BaseWidth });
  }
  if (documentBounds !== undefined) {
    left = documentBounds[0];
    top = documentBounds[1];
    right = documentBounds[2];
    bottom = documentBounds[3];
  }
  const scale = Math.min(Math.max(1, width - 8) / (right - left), Math.max(1, height - 8) / (bottom - top));
  const dx = width / 2 - (left + right) * scale / 2;
  const dy = height / 2 - (top + bottom) * scale / 2;
  for (const path of paths) {
    for (let i = 0; i < path.points.length; i += 2) {
      path.points[i] = path.points[i] * scale + dx;
      path.points[i + 1] = path.points[i + 1] * scale + dy;
    }
    path.width = Math.min(6, Math.max(1, path.width * scale));
  }
  const projected = items.map((item: PreviewItem): PreviewItem => ({
    box: [item.box[0] * scale + dx, item.box[1] * scale + dy,
      item.box[2] * scale + dx, item.box[3] * scale + dy],
    source: item.source, label: item.label
  }));
  const paperBox = documentBounds === undefined ? undefined : [
    left * scale + dx, top * scale + dy, right * scale + dx, bottom * scale + dy
  ];
  return { name: name, paper: paper, pattern: pattern, paperBox: paperBox, paths: paths, items: projected };
}
