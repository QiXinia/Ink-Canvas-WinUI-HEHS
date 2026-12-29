import type { InkStroke } from '@inkcanvas/core';
import { boardSlideSize } from '@inkcanvas/core';
import type { BoardAsset, BoardPage } from './BoardDocument';
import { transformedBounds } from './BoardElementMath';
import { boardNativeText } from './BoardNativeText';
import type { BoardNativeText } from './BoardNativeText';

export interface BoardPageRaster {
  Bounds: number[];
  Width: number;
  Height: number;
  Scale: number;
}

export interface BoardPageDrawItem {
  Stroke?: InkStroke;
  Asset?: BoardAsset;
  Text?: BoardNativeText;
  Video?: boolean;
  Order: number;
  Layer: number;
}

export function boardPageDrawItems(page: BoardPage): BoardPageDrawItem[] {
  const items: BoardPageDrawItem[] = [];
  for (const stroke of page.Document.Strokes) {
    items.push({ Stroke: stroke, Order: stroke.LayerOrder ?? Number.MAX_SAFE_INTEGER, Layer: stroke.InkLayerIndex });
  }
  for (const asset of page.Images) {
    items.push({ Asset: asset, Order: asset.LayerOrder ?? -Number.MAX_SAFE_INTEGER, Layer: asset.IsPageBackground ? -1 : 0 });
  }
  for (const asset of page.Media) {
    items.push({ Asset: asset, Video: true, Order: asset.LayerOrder ?? -Number.MAX_SAFE_INTEGER + 1, Layer: 0 });
  }
  const appendText = (source: Object[] | undefined, formula: boolean): void => {
    if (source === undefined) return;
    for (const text of boardNativeText(source, formula)) {
      const raw = source[text.Index] as Record<string, Object>;
      const order = raw['LayerOrder'];
      items.push({ Text: text, Layer: 0,
        Order: typeof order === 'number' && Number.isFinite(order) ? order as number : 0 });
    }
  };
  appendText(page.TextObjects, false);
  appendText(page.FormulaObjects, true);
  return items.sort((a: BoardPageDrawItem, b: BoardPageDrawItem): number => a.Layer - b.Layer || a.Order - b.Order);
}

function includeBox(bounds: number[], box: number[]): void {
  if (!box.every((coordinate: number): boolean => Number.isFinite(coordinate)) || box[2] <= box[0] || box[3] <= box[1]) return;
  bounds[0] = Math.min(bounds[0], box[0]);
  bounds[1] = Math.min(bounds[1], box[1]);
  bounds[2] = Math.max(bounds[2], box[2]);
  bounds[3] = Math.max(bounds[3], box[3]);
}

export function boardPageContentBounds(page: BoardPage): number[] {
  const bounds = [Infinity, Infinity, -Infinity, -Infinity];
  for (const stroke of page.Document.Strokes) {
    const box = stroke.bounds();
    if (!box.isEmpty()) includeBox(bounds, [box.Left, box.Top, box.Right, box.Bottom]);
  }
  for (const asset of page.Images.concat(page.Media)) {
    if (asset.Width > 0 && asset.Height > 0) {
      includeBox(bounds, transformedBounds(asset.Left, asset.Top, asset.Width, asset.Height, asset.Transform));
    }
  }
  for (const item of boardNativeText(page.TextObjects, false).concat(boardNativeText(page.FormulaObjects, true))) {
    includeBox(bounds, transformedBounds(item.Left, item.Top, item.Width, item.Height, item.Transform));
  }
  return bounds;
}

export function boardDocumentBounds(page: BoardPage): number[] {
  const content = boardPageContentBounds(page);
  const invalid = !Number.isFinite(content[2] - content[0]) || !Number.isFinite(content[3] - content[1]);
  const size = boardSlideSize(page.SlideSize);
  if (size !== undefined) {
    const width = size[0];
    const height = size[1];
    if (invalid || (content[0] >= 0 && content[1] >= 0 && content[2] <= width && content[3] <= height)) {
      return [0, 0, width, height];
    }
    return [Math.min(0, content[0] - 16), Math.min(0, content[1] - 16),
      Math.max(width, content[2] + 16), Math.max(height, content[3] + 16)];
  }
  const view = page.Viewport;
  const usable = view !== undefined && view[0] > 0 && view[1] > 0 && Number.isFinite(view[0]) && Number.isFinite(view[1]);
  const width = usable ? view[0] : 1920;
  const height = usable ? view[1] : 1080;
  if (invalid || (content[0] >= 0 && content[1] >= 0 && content[2] <= width && content[3] <= height)) {
    return [0, 0, width, height];
  }
  const w = Math.max(width, content[2] - content[0] + 32);
  const h = Math.max(height, content[3] - content[1] + 32);
  const x = content[0] + (content[2] - content[0]) / 2;
  const y = content[1] + (content[3] - content[1]) / 2;
  return [x - w / 2, y - h / 2, x + w / 2, y + h / 2];
}

export function boardPageRaster(page: BoardPage, edge: number = 2048): BoardPageRaster {
  const bounds = boardDocumentBounds(page);
  const width = bounds[2] - bounds[0];
  const height = bounds[3] - bounds[1];
  const limit = Math.max(1, Math.min(2048, Math.floor(edge)));
  const scale = Math.min(2, limit / Math.max(width, height));
  if (!Number.isFinite(scale) || scale <= 0) throw new Error('Invalid board page size');
  return { Bounds: bounds, Scale: scale, Width: Math.min(limit, Math.max(1, Math.ceil(width * scale))),
    Height: Math.min(limit, Math.max(1, Math.ceil(height * scale))) };
}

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
