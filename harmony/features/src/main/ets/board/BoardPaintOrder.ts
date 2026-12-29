import { AI_CARD_CONTENT_TYPE } from '@inkcanvas/core';
import type { InkStroke } from '@inkcanvas/core';
import type { BoardAsset } from './BoardDocument';
import type { DrawingObject } from '@inkcanvas/ink';

export interface BoardRasterPlacement {
  asset: BoardAsset;
  before: number;
}

export interface BoardPaintOrder {
  strokes: InkStroke[];
  raster: BoardRasterPlacement[];
  native: BoardAsset[];
}

export function planBoardPaint(objects: DrawingObject[], images: BoardAsset[], media: BoardAsset[]): BoardPaintOrder {
  const result: BoardPaintOrder = { strokes: [], raster: [], native: [] };
  const byId = new Map<string, BoardAsset>();
  const embedded = new Set<BoardAsset>(media);
  for (const image of images) {
    if (image.IsPageBackground) {
      result.native.push(image);
      continue;
    }
    byId.set(image.Id, image);
    if (image.ContentType === AI_CARD_CONTENT_TYPE) embedded.add(image);
  }
  for (const video of media) byId.set(video.Id, video);
  // Keep a bitmap behind an interactive native control if its assigned order places it there.
  let nativeBoundary = -1;
  for (let i = 0; i < objects.length; i++) {
    const element = objects[i].Element;
    if (element === null) continue;
    const asset = byId.get(element.id());
    if (asset !== undefined && embedded.has(asset)) nativeBoundary = i;
  }
  for (let i = 0; i < objects.length; i++) {
    const object = objects[i];
    if (object.Stroke !== null) {
      result.strokes.push(object.Stroke);
      continue;
    }
    if (object.Element === null) continue;
    const asset = byId.get(object.Element.id());
    if (asset === undefined) continue;
    if (i <= nativeBoundary) result.native.push(asset);
    else result.raster.push({ asset: asset, before: result.strokes.length });
    byId.delete(asset.Id);
  }
  // An unregistered element still gets its former page-order rendering path.
  for (const image of images) if (byId.has(image.Id)) result.native.push(image);
  for (const video of media) if (byId.has(video.Id)) result.native.push(video);
  return result;
}
