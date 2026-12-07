import { latexToPlain } from '@inkcanvas/core';

export interface BoardNativeText {
  Key: string;
  Content: string;
  Color: string;
  FontSize: number;
  Left: number;
  Top: number;
  Width: number;
  Height: number;
  Transform: number[] | null;
}

function finiteNumber(value: Object | undefined, fallback: number): number {
  return typeof value === 'number' && Number.isFinite(value) ? value as number : fallback;
}

export function boardNativeText(items: Object[] | undefined, formula: boolean): BoardNativeText[] {
  const result: BoardNativeText[] = [];
  for (const item of items ?? []) {
    if (item === null || typeof item !== 'object' || Array.isArray(item)) continue;
    const dto = item as Record<string, Object>;
    const content = dto[formula ? 'Latex' : 'Content'];
    if (typeof content !== 'string' || content.length === 0) continue;
    const title = dto['Title'];
    const color = dto['Color'];
    const transform = dto['Transform'] as number[] | undefined;
    const body = (content as string).substring(0, 20000);
    result.push({
      Key: (formula ? 'formula-' : 'text-') + result.length,
      Content: formula ? latexToPlain(body) : (typeof title === 'string' && title.length > 0 ? title + '\n' : '') + body,
      Color: typeof color === 'string' && /^#(?:[a-f\d]{6}|[a-f\d]{8})$/i.test(color) ? color as string : '',
      FontSize: Math.min(400, Math.max(8, finiteNumber(dto['FontSize'], 24))),
      Left: finiteNumber(dto['Left'], 0), Top: finiteNumber(dto['Top'], 0),
      Width: Math.min(20000, Math.max(1, finiteNumber(dto['Width'], 360))),
      Height: Math.min(20000, Math.max(1, finiteNumber(dto['Height'], formula ? 80 : 200))),
      Transform: Array.isArray(transform) && transform.length === 6 &&
        transform.every((n: number) => Number.isFinite(n)) ? transform : null
    });
  }
  return result;
}
