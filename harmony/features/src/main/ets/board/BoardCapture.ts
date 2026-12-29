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

export interface EditableBoardPdfLayers {
  Raster: BoardPageDrawItem[];
  Strokes: InkStroke[];
  Flattened: boolean;
}

const PDF_GRID_SIZE = 32;
const PDF_CELL_BOXES = 8;
const PDF_GRID_VISITS = 90000;
const PDF_EDITOR_POINTS = 50000;
const PDF_EDITOR_STROKES = 4096;

function itemBounds(item: BoardPageDrawItem): number[] | undefined {
  if (item.Stroke !== undefined) {
    const rect = item.Stroke.bounds();
    return rect.isEmpty() ? undefined : [rect.Left, rect.Top, rect.Right, rect.Bottom];
  }
  const object = item.Asset ?? item.Text;
  if (object === undefined || object.Width <= 0 || object.Height <= 0) return undefined;
  return transformedBounds(object.Left, object.Top, object.Width, object.Height, object.Transform);
}

function overlapsPdfBox(box: number[], other: Float64Array, at: number): boolean {
  return box[0] <= other[at + 2] && box[1] <= other[at + 3] && box[2] >= other[at] && box[3] >= other[at + 1];
}

class PdfOcclusionGrid {
  private readonly extent: number[];
  private readonly data: Float64Array = new Float64Array(PDF_GRID_SIZE * PDF_GRID_SIZE * PDF_CELL_BOXES * 4);
  private readonly counts: Uint8Array = new Uint8Array(PDF_GRID_SIZE * PDF_GRID_SIZE);
  private readonly occupiedRows: Int32Array = new Int32Array(PDF_GRID_SIZE);
  private remaining: number;

  constructor(extent: number[], budget: number) {
    this.extent = extent;
    this.remaining = budget;
  }

  private cell(value: number, axis: number): number {
    const fraction = (value - this.extent[axis]) / (this.extent[axis + 2] - this.extent[axis]);
    return Math.max(0, Math.min(PDF_GRID_SIZE - 1, Math.floor(fraction * PDF_GRID_SIZE)));
  }

  private addToCell(cell: number, box: number[]): void {
    const count = this.counts[cell];
    const at = (cell * PDF_CELL_BOXES + (count < PDF_CELL_BOXES ? count : 0)) * 4;
    if (count < PDF_CELL_BOXES) {
      this.data.set(box, at);
      this.counts[cell] = count + 1;
    } else {
      this.data[at] = Math.min(this.data[at], box[0]);
      this.data[at + 1] = Math.min(this.data[at + 1], box[1]);
      this.data[at + 2] = Math.max(this.data[at + 2], box[2]);
      this.data[at + 3] = Math.max(this.data[at + 3], box[3]);
    }
  }

  visit(box: number[], mark: boolean): boolean {
    const x0 = this.cell(box[0], 0);
    const x1 = this.cell(box[2], 0);
    const y0 = this.cell(box[1], 1);
    const y1 = this.cell(box[3], 1);
    if (!Number.isFinite(x0 + x1 + y0 + y1) || this.remaining <= 0) return false;
    const columns = (0xFFFFFFFF >>> (31 - x1)) & (0xFFFFFFFF << x0);
    for (let y = y0; y <= y1; y++) {
      // A long stroke can cross the whole page without a single blocker.
      // Spend the work budget only on cells that actually store or receive one.
      let cells = mark ? columns : columns & this.occupiedRows[y];
      if (mark) this.occupiedRows[y] |= columns;
      while (cells !== 0) {
        if (this.remaining-- <= 0) return false;
        const x = 31 - Math.clz32(cells & -cells);
        cells &= cells - 1;
        const cell = y * PDF_GRID_SIZE + x;
        if (mark) {
          this.addToCell(cell, box);
        } else {
          const at = cell * PDF_CELL_BOXES * 4;
          for (let entry = 0; entry < this.counts[cell]; entry++) {
            if (overlapsPdfBox(box, this.data, at + entry * 4)) return false;
          }
        }
      }
    }
    return true;
  }
}

function pdfShapeGroup(stroke: InkStroke): string {
  const source = stroke.ShapeSource;
  const key = source?.GroupId.toLowerCase() ?? '';
  if (!source || !key || key === '00000000-0000-0000-0000-000000000000' ||
    key === 'g00000000000000000000000000000000') return '';
  return stroke.InkLayerIndex + ':' + source.Provider.length + ':' + source.Provider + ':' + key;
}

function classifyBoardPdfLayers(items: BoardPageDrawItem[], plan: BoardPageRaster,
  budget: number, fixedGroups: Set<string>): EditableBoardPdfLayers {
  let grid: PdfOcclusionGrid | undefined;
  const raster: BoardPageDrawItem[] = [];
  const editable: InkStroke[] = [];
  let flattened = false;
  let canExtract = budget > 0;
  let points = 0;
  // PDF annotations paint above the page. Include previously flattened strokes as blockers
  // so an earlier stroke never moves above a later fixed mark just because their images are disjoint.
  for (let index = items.length - 1; index >= 0; index--) {
    const item = items[index];
    const stroke = item.Stroke;
    if (stroke !== undefined && stroke.Count === 0) continue;
    if ((item.Asset?.Opacity ?? 1) <= 0) continue;
    if (item.Asset?.IsPageBackground === true) {
      raster.push(item);
      continue;
    }
    const group = stroke === undefined ? '' : pdfShapeGroup(stroke);
    const last = index;
    if (group) {
      while (index > 0) {
        const previous = items[index - 1].Stroke;
        if (previous === undefined || pdfShapeGroup(previous) !== group) break;
        index--;
      }
    }
    let groupPoints = 0;
    let groupCount = 0;
    let box: number[] | undefined;
    if (canExtract) {
      for (let i = last; i >= index; i--) {
        const part = items[i].Stroke;
        if (part !== undefined && part.Count === 0) continue;
        const partBox = itemBounds(items[i]);
        if (partBox === undefined || !partBox.every((value: number): boolean => Number.isFinite(value))) {
          canExtract = false;
          break;
        }
        if (part !== undefined) {
          groupPoints += part.Count;
          groupCount++;
        }
        if (box === undefined) box = partBox;
        else {
          box[0] = Math.min(box[0], partBox[0]);
          box[1] = Math.min(box[1], partBox[1]);
          box[2] = Math.max(box[2], partBox[2]);
          box[3] = Math.max(box[3], partBox[3]);
        }
      }
    }
    if (canExtract && box !== undefined && stroke !== undefined && !fixedGroups.has(group) &&
      points + groupPoints <= PDF_EDITOR_POINTS && editable.length + groupCount <= PDF_EDITOR_STROKES &&
      (grid === undefined || grid.visit(box, false))) {
      points += groupPoints;
      for (let i = last; i >= index; i--) {
        const part = items[i].Stroke;
        if (part !== undefined && part.Count > 0) editable.push(part);
      }
      continue;
    }
    if (canExtract && box !== undefined) {
      if (grid === undefined) grid = new PdfOcclusionGrid(plan.Bounds, budget);
      canExtract = grid.visit(box, true);
    }
    for (let i = last; i >= index; i--) {
      const part = items[i].Stroke;
      if (part !== undefined && part.Count === 0) continue;
      if (part !== undefined) flattened = true;
      raster.push(items[i]);
    }
  }
  return { Raster: raster.reverse(), Strokes: editable.reverse(), Flattened: flattened };
}

export function editableBoardPdfLayers(items: BoardPageDrawItem[], plan: BoardPageRaster,
  budget: number = PDF_GRID_VISITS): EditableBoardPdfLayers {
  const fixedGroups = new Set<string>();
  let layers = classifyBoardPdfLayers(items, plan, budget, fixedGroups);
  if (!layers.Flattened || !layers.Strokes.length) return layers;
  // Imported shape members can straddle other objects. Reclassify when members
  // land on both sides so no shape metadata points to a contour left in the raster.
  for (let pass = 0; pass <= 2; pass++) {
    const editableGroups = new Set<string>();
    for (const stroke of layers.Strokes) {
      const group = pdfShapeGroup(stroke);
      if (group) editableGroups.add(group);
    }
    const prior = fixedGroups.size;
    for (const item of layers.Raster) {
      const group = item.Stroke === undefined ? '' : pdfShapeGroup(item.Stroke);
      if (editableGroups.has(group)) fixedGroups.add(group);
    }
    if (fixedGroups.size === prior) return layers;
    if (pass === 2) break;
    layers = classifyBoardPdfLayers(items, plan, budget, fixedGroups);
  }
  // Bound cascading work. The fallback preserves complete groups and paint order.
  for (const item of items) {
    const group = item.Stroke === undefined ? '' : pdfShapeGroup(item.Stroke);
    if (group) fixedGroups.add(group);
  }
  return classifyBoardPdfLayers(items, plan, budget, fixedGroups);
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

export interface BoardSelectionPngPlan {
  raster: BoardPageRaster;
  items: BoardPageDrawItem[];
}

export function planBoardSelectionPng(page: InkStroke[], strokes: InkStroke[], images: BoardAsset[], media: BoardAsset[],
  selected: BoardAsset[], maxEdge: number, canCopy: boolean): BoardSelectionPngPlan | null {
  if (!canCopy || selected.some((item: BoardAsset): boolean => item.IsPageBackground === true)) return null;
  const capture = planBoardCapture(page, strokes, images.concat(media), selected, maxEdge);
  if (capture === null) return null;
  const items: BoardPageDrawItem[] = [];
  const videos = new Set<BoardAsset>(media);
  for (const asset of capture.Images) {
    const video = videos.has(asset);
    items.push({ Asset: asset, Video: video, Layer: 0,
      Order: asset.LayerOrder ?? -Number.MAX_SAFE_INTEGER + (video ? 1 : 0) });
  }
  for (const stroke of capture.Strokes) {
    items.push({ Stroke: stroke, Layer: stroke.InkLayerIndex, Order: stroke.LayerOrder ?? Number.MAX_SAFE_INTEGER });
  }
  items.sort((a: BoardPageDrawItem, b: BoardPageDrawItem): number => a.Layer - b.Layer || a.Order - b.Order);
  return { items, raster: { Bounds: [capture.Left, capture.Top, capture.Right, capture.Bottom],
    Width: capture.Width, Height: capture.Height, Scale: capture.Scale } };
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
