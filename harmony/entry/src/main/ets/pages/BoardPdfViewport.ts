import { invertMatrix, multiplyMatrix, transformPointByMatrix } from '@inkcanvas/core';
import type { Matrix3x2 } from '@inkcanvas/core';

export const BOARD_PDF_TILE_MAX_EDGE = 3072;
export const BOARD_PDF_TILE_MAX_PIXELS = 4 * 1024 * 1024;
const TILE_GRID = 64;
const RETRY_CACHE_LIMIT = 64;
const RETRY_WINDOW_MS = 15000;
const RETRY_DELAYS_MS: number[] = [350, 1000];

export interface BoardPdfTile {
  left: number;
  top: number;
  right: number;
  bottom: number;
  width: number;
  height: number;
}

export function validBoardPdfTile(tile: BoardPdfTile): boolean {
  return [tile.left, tile.top, tile.right, tile.bottom].every((value: number): boolean => Number.isFinite(value)) &&
    tile.left >= 0 && tile.top >= 0 && tile.right <= 1 && tile.bottom <= 1 &&
    tile.right - tile.left >= 1 / 4096 && tile.bottom - tile.top >= 1 / 4096 &&
    Number.isSafeInteger(tile.width) && Number.isSafeInteger(tile.height) && tile.width > 0 && tile.height > 0 &&
    tile.width <= BOARD_PDF_TILE_MAX_EDGE && tile.height <= BOARD_PDF_TILE_MAX_EDGE &&
    tile.width * tile.height <= BOARD_PDF_TILE_MAX_PIXELS;
}

/** Plan a crop in the original image's coordinates. The board's affine pose stays unchanged. */
export function boardPdfTile(left: number, top: number, width: number, height: number, transform: Matrix3x2,
  view: Matrix3x2, viewportWidth: number, viewportHeight: number, deviceDensity: number,
  previewWidth: number, previewHeight: number): BoardPdfTile | null {
  if (![width, height, viewportWidth, viewportHeight, deviceDensity].every((n: number) =>
    Number.isFinite(n) && n > 0)) return null;
  const screen = multiplyMatrix(transform, view);
  const determinant = screen.M11 * screen.M22 - screen.M12 * screen.M21;
  if (!Number.isFinite(determinant) || Math.abs(determinant) < 1e-10) return null;
  const inverse = invertMatrix(screen);
  const corners = [
    transformPointByMatrix(inverse, 0, 0), transformPointByMatrix(inverse, viewportWidth, 0),
    transformPointByMatrix(inverse, viewportWidth, viewportHeight), transformPointByMatrix(inverse, 0, viewportHeight)
  ];
  const xs = corners.map(point => (point.X - left) / width);
  const ys = corners.map(point => (point.Y - top) / height);
  const cropLeft = Math.max(0, (Math.floor(Math.min(...xs) * TILE_GRID) - 1) / TILE_GRID);
  const cropRight = Math.min(1, (Math.ceil(Math.max(...xs) * TILE_GRID) + 1) / TILE_GRID);
  const cropTop = Math.max(0, (Math.floor(Math.min(...ys) * TILE_GRID) - 1) / TILE_GRID);
  const cropBottom = Math.min(1, (Math.ceil(Math.max(...ys) * TILE_GRID) + 1) / TILE_GRID);
  if (cropLeft >= cropRight || cropTop >= cropBottom) return null;
  const scale = Math.min(3, Math.max(1, deviceDensity));
  const targetWidth = width * Math.hypot(screen.M11, screen.M12) * scale;
  const targetHeight = height * Math.hypot(screen.M21, screen.M22) * scale;
  if (!Number.isFinite(targetWidth) || !Number.isFinite(targetHeight) ||
    (targetWidth <= 480 && targetHeight <= 480) ||
    (targetWidth <= previewWidth * 1.15 && targetHeight <= previewHeight * 1.15)) return null;
  const requestedWidth = targetWidth * (cropRight - cropLeft);
  const requestedHeight = targetHeight * (cropBottom - cropTop);
  const limit = Math.min(1, BOARD_PDF_TILE_MAX_EDGE / Math.max(requestedWidth, requestedHeight),
    Math.sqrt(BOARD_PDF_TILE_MAX_PIXELS / (requestedWidth * requestedHeight)));
  if (limit <= 0 || !Number.isFinite(limit)) return null;
  return { left: cropLeft, top: cropTop, right: cropRight, bottom: cropBottom,
    width: Math.max(1, Math.floor(requestedWidth * limit)), height: Math.max(1, Math.floor(requestedHeight * limit)) };
}

export function boardPdfTileCovers(previous: BoardPdfTile, requested: BoardPdfTile): boolean {
  return previous.left <= requested.left && previous.top <= requested.top &&
    previous.right >= requested.right && previous.bottom >= requested.bottom &&
    previous.width / (previous.right - previous.left) >= 0.87 * requested.width / (requested.right - requested.left) &&
    previous.height / (previous.bottom - previous.top) >= 0.87 * requested.height / (requested.bottom - requested.top);
}

export function boardPdfRetryKey(id: string, digest: string, tile: BoardPdfTile): string {
  // The crop is already aligned to the page grid. Bucket raster sizes to keep minor zoom jitter from reopening the quota.
  return `${id}:${digest}:${tile.left},${tile.top},${tile.right},${tile.bottom}:` +
    `${Math.ceil(tile.width / 128)}x${Math.ceil(tile.height / 128)}`;
}

interface PdfTileRetry {
  count: number;
  until: number;
  expires: number;
}

export class BoardPdfTileRetries {
  private readonly failures = new Map<string, PdfTileRetry>();

  delay(key: string, now: number): number {
    const state = this.failures.get(key);
    if (state === undefined) return 0;
    if (now >= state.expires) {
      this.failures.delete(key);
      return 0;
    }
    return state.count > RETRY_DELAYS_MS.length ? Number.POSITIVE_INFINITY : Math.max(0, state.until - now);
  }

  failed(key: string, now: number): void {
    const prior = this.failures.get(key);
    const count = prior === undefined || now >= prior.expires ? 1 : prior.count + 1;
    this.failures.delete(key);
    this.failures.set(key, { count, until: now + (RETRY_DELAYS_MS[count - 1] ?? 0), expires: now + RETRY_WINDOW_MS });
    for (const old of this.failures.keys()) {
      if (this.failures.size <= RETRY_CACHE_LIMIT) break;
      this.failures.delete(old);
    }
  }

  succeeded(key: string): void { this.failures.delete(key); }

  clear(): void { this.failures.clear(); }
}
