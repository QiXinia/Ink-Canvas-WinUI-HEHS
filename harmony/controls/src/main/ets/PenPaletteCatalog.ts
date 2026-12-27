// @parity src/InkCanvas.Core/Settings/OriginalMenuCatalog.cs
// 9 色笔板（深/浅两套）与 6 色荧光笔板；宽度 1–30（存储 0.5–15）、透明度 20–240/20。
import { toTaperKind } from '@inkcanvas/core';

export interface Swatch {
  Name: string;
  LabelKey: string;
  R: number;
  G: number;
  B: number;
}

export const PEN_COLORS_DARK: Swatch[] = [
  { Name: 'black', LabelKey: 'settings.inkOptions.color.black', R: 0, G: 0, B: 0 },
  { Name: 'white', LabelKey: 'settings.inkOptions.color.white', R: 255, G: 255, B: 255 },
  { Name: 'red', LabelKey: 'settings.inkOptions.color.red', R: 220, G: 38, B: 38 },
  { Name: 'pink', LabelKey: 'settings.inkOptions.color.pink', R: 147, G: 51, B: 234 },
  { Name: 'orange', LabelKey: 'settings.inkOptions.color.orange', R: 234, G: 88, B: 12 },
  { Name: 'yellow', LabelKey: 'settings.inkOptions.color.yellow', R: 234, G: 179, B: 8 },
  { Name: 'green', LabelKey: 'settings.inkOptions.color.green', R: 22, G: 163, B: 74 },
  { Name: 'cyan', LabelKey: 'settings.inkOptions.color.cyan', R: 13, G: 148, B: 136 },
  { Name: 'blue', LabelKey: 'settings.inkOptions.color.blue', R: 37, G: 99, B: 235 }
];

export const PEN_COLORS_LIGHT: Swatch[] = [
  { Name: 'black', LabelKey: 'settings.inkOptions.color.black', R: 0, G: 0, B: 0 },
  { Name: 'white', LabelKey: 'settings.inkOptions.color.white', R: 255, G: 255, B: 255 },
  { Name: 'red', LabelKey: 'settings.inkOptions.color.red', R: 239, G: 68, B: 68 },
  { Name: 'pink', LabelKey: 'settings.inkOptions.color.pink', R: 236, G: 72, B: 153 },
  { Name: 'orange', LabelKey: 'settings.inkOptions.color.orange', R: 249, G: 115, B: 22 },
  { Name: 'yellow', LabelKey: 'settings.inkOptions.color.yellow', R: 250, G: 204, B: 21 },
  { Name: 'green', LabelKey: 'settings.inkOptions.color.green', R: 34, G: 197, B: 94 },
  { Name: 'cyan', LabelKey: 'settings.inkOptions.color.cyan', R: 20, G: 184, B: 166 },
  { Name: 'blue', LabelKey: 'settings.inkOptions.color.blue', R: 59, G: 130, B: 246 }
];

export const HIGHLIGHTER_COLORS: Swatch[] = [
  { Name: 'highlighterRed', LabelKey: 'settings.inkOptions.highlighterColor.red', R: 220, G: 38, B: 38 },
  { Name: 'highlighterOrange', LabelKey: 'settings.inkOptions.highlighterColor.orange', R: 234, G: 88, B: 12 },
  { Name: 'highlighterYellow', LabelKey: 'settings.inkOptions.highlighterColor.yellow', R: 234, G: 179, B: 8 },
  { Name: 'highlighterCyan', LabelKey: 'settings.inkOptions.highlighterColor.cyan', R: 13, G: 148, B: 136 },
  { Name: 'highlighterBlue', LabelKey: 'settings.inkOptions.highlighterColor.blue', R: 37, G: 99, B: 235 },
  { Name: 'highlighterPurple', LabelKey: 'settings.inkOptions.highlighterColor.purple', R: 147, G: 51, B: 234 }
];

export const PEN_WIDTH_MIN: number = 1;
export const PEN_WIDTH_MAX: number = 30;
export const PEN_WIDTH_STEP: number = 1;
export const HIGHLIGHTER_ALPHA_MIN: number = 20;
export const HIGHLIGHTER_ALPHA_MAX: number = 240;
export const HIGHLIGHTER_ALPHA_STEP: number = 20;
export const HIGHLIGHTER_ALPHA_DEFAULT: number = 140;
// 八种笔迹风格的持久化索引与 core OriginalMenuCatalog 一致。
export const TAPER_LABEL_KEYS: string[] = [
  'settings.inkOptions.style.tail', 'settings.inkOptions.style.velocity', 'settings.inkOptions.style.none',
  'settings.inkOptions.style.smooth', 'settings.inkOptions.style.soft', 'settings.inkOptions.style.natural', 'settings.inkOptions.style.calligraphy',
  'settings.inkOptions.style.inkWash'
];
// 荧光笔独立宽度菜单上限（存储 60；null = 跟随笔宽）。
export const HIGHLIGHTER_WIDTH_MAX: number = 120;

export function toStoredPenWidth(menuWidth: number): number {
  return menuWidth / 2;
}

export function toMenuPenWidth(storedWidth: number): number {
  return storedWidth * 2;
}

export function snap(value: number, minimum: number, step: number): number {
  return minimum + Math.round((value - minimum) / step) * step;
}

// 菜单索引（inkStyle）→ TaperKind：委托 core OriginalMenuCatalog.toTaperKind（0..7）。
export function taperKindForIndex(index: number): number {
  return toTaperKind(index);
}

// Compact palette order differs from the persisted style order.
export function quickTaperStyleForIndex(index: number): number {
  return index === 3 ? 5 : (index === 4 ? 7 : index);
}

export function swatchMatches(packed: number, selected: number): boolean {
  return (packed & 0xFFFFFF) === (selected & 0xFFFFFF);
}

export function paletteWidthMaximum(highlighter: boolean, style: number): number {
  return highlighter || style === 7 ? HIGHLIGHTER_WIDTH_MAX : PEN_WIDTH_MAX;
}

export function storedBrushWidth(menuValue: number, highlighter: boolean, style: number): number {
  const width = Math.min(paletteWidthMaximum(highlighter, style), Math.max(PEN_WIDTH_MIN, menuValue));
  return !highlighter && style === 7 ? width : toStoredPenWidth(width);
}

export function packedSwatch(swatch: Swatch): number {
  return (((255 << 24) | (swatch.R << 16) | (swatch.G << 8) | swatch.B) >>> 0);
}

export interface PaletteSummary {
  PenCount: number;
  HighlighterCount: number;
  PenPacked: number[];
  HighlighterPacked: number[];
}

export function paletteSummary(light: boolean): PaletteSummary {
  const pen = light ? PEN_COLORS_LIGHT : PEN_COLORS_DARK;
  const penPacked: number[] = [];
  const highlighterPacked: number[] = [];
  for (let i = 0; i < pen.length; i++) {
    penPacked.push(packedSwatch(pen[i]));
  }
  for (let i = 0; i < HIGHLIGHTER_COLORS.length; i++) {
    highlighterPacked.push(packedSwatch(HIGHLIGHTER_COLORS[i]));
  }
  return {
    PenCount: pen.length,
    HighlighterCount: HIGHLIGHTER_COLORS.length,
    PenPacked: penPacked,
    HighlighterPacked: highlighterPacked
  };
}
