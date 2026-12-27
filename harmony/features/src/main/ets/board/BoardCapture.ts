import type { InkStroke } from '@inkcanvas/core';
import type { BoardAsset } from './BoardDocument';
import { transformedBounds } from './BoardElementMath';

export interface BoardCapturePlan {
  Strokes: InkStroke[];
  Images: BoardAsset[];
  Left: number;
  Top: number;
  Right: number;
  Bottom: number;
  Scale: number;
  Width: number;
  Height: number;
}

// Filter by identity and keep the drawing order. A bounding box is only used
// for framing: items sharing a location or an imported ID are never added.
export function planBoardCapture(page: InkStroke[], selected: InkStroke[], assets: BoardAsset[],
  picked: BoardAsset[], maxEdge: number): BoardCapturePlan | null {
  if ((!selected.length && !picked.length) || !Number.isInteger(maxEdge) || maxEdge < 32 || maxEdge > 4096) return null;
  const ink = new Set<InkStroke>(selected);
  const media = new Set<BoardAsset>(picked);
  const strokes = page.filter((stroke: InkStroke): boolean => ink.has(stroke));
  const images = assets.filter((item: BoardAsset): boolean => media.has(item));
  if (strokes.length !== ink.size || images.length !== media.size) return null;

  let left = Infinity;
  let top = Infinity;
  let right = -Infinity;
  let bottom = -Infinity;
  for (const stroke of strokes) {
    const rect = stroke.bounds();
    if (!stroke.Count || rect.isEmpty()) return null;
    left = Math.min(left, rect.Left);
    top = Math.min(top, rect.Top);
    right = Math.max(right, rect.Right);
    bottom = Math.max(bottom, rect.Bottom);
  }
  for (const item of images) {
    if (!(item.Width > 0 && item.Height > 0) || (item.Opacity !== undefined &&
      (!Number.isFinite(item.Opacity) || item.Opacity <= 0 || item.Opacity > 1))) return null;
    const rect = transformedBounds(item.Left, item.Top, item.Width, item.Height, item.Transform);
    left = Math.min(left, rect[0]);
    top = Math.min(top, rect[1]);
    right = Math.max(right, rect[2]);
    bottom = Math.max(bottom, rect[3]);
  }
  const extent = Math.max(right - left, bottom - top);
  if (!Number.isFinite(extent) || extent <= 0) return null;
  const pad = Math.max(6, extent * 0.05);
  const scale = maxEdge / (extent + pad * 2);
  const width = Math.ceil((right - left + pad * 2) * scale);
  const height = Math.ceil((bottom - top + pad * 2) * scale);
  if (!Number.isFinite(width + height) || width < 1 || height < 1) return null;
  return {
    Strokes: strokes, Images: images, Left: left - pad, Top: top - pad, Right: right + pad, Bottom: bottom + pad,
    Scale: scale, Width: Math.min(width, maxEdge), Height: Math.min(height, maxEdge)
  };
}
