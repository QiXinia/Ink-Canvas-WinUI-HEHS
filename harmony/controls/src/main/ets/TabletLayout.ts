import type { DocumentViewport } from './MobileLayout';
import { MobileSizing } from './MobileSizing';

export function supportsWritingBar(width: number, height: number): boolean {
  return width >= MobileSizing.TABLET_WIDTH && height >= MobileSizing.TABLET_HEIGHT;
}

export function writingHeader(board: boolean, focus: boolean, expanded: boolean): number {
  if (focus) return 0;
  return board ? 60 : expanded ? 100 : 50;
}

export function writingRailWidth(width: number): number {
  return width >= 1100 ? 158 : 126;
}

// Keep the page strip on the right. Paper, ink and input share a single origin.
export function writingViewport(width: number, height: number, board: boolean, focus: boolean,
  expanded: boolean, pages: boolean): DocumentViewport {
  const top = writingHeader(board, focus, expanded) + 62;
  const w = Math.max(1, width - (pages && !focus ? writingRailWidth(width) : 0));
  const h = Math.max(1, height - top - 8);
  return { width: w, height: h, top, centerX: w / 2, centerY: top + h / 2 };
}

export function writingSizes(marker: boolean, wash: boolean): number[] {
  return marker ? [18, 36, 64] : wash ? [10, 30, 60] : [2, 5, 10];
}

export function writingColors(width: number): number {
  return width >= 1160 ? 7 : width >= 960 ? 5 : width >= 760 ? 4 : 3;
}
