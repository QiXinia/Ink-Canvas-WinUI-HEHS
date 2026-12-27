import { FORMULA_MAX_EDITABLE } from '@inkcanvas/core';
import type { BoardPage } from './BoardDocument';
import { appendTransform, hitBoardFrame } from './BoardElementMath';

export interface BoardNativeText {
  Key: string;
  Index: number;
  Latex: string;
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
  if (items === undefined) return result;
  for (let index = 0; index < items.length; index++) {
    const item = items[index];
    if (item === null || typeof item !== 'object' || Array.isArray(item)) continue;
    const dto = item as Record<string, Object>;
    const content = dto[formula ? 'Latex' : 'Content'];
    if (typeof content !== 'string' || content.length === 0) continue;
    const title = dto['Title'];
    const color = dto['Color'];
    const transform = dto['Transform'] as number[] | undefined;
    const body = formula ? content as string : (content as string).substring(0, 20000);
    result.push({
      Key: (formula ? 'formula-' : 'text-') + index,
      Index: index,
      Latex: formula ? content as string : '',
      Content: (typeof title === 'string' && title.length > 0 && !formula ? title + '\n' : '') + body,
      Color: typeof color === 'string' && /^#(?:[a-f\d]{6}|[a-f\d]{8})$/i.test(color) ? color as string : '',
      FontSize: Math.min(400, Math.max(8, finiteNumber(dto['FontSize'], formula ? 30 : 24))),
      Left: finiteNumber(dto['Left'], 0), Top: finiteNumber(dto['Top'], 0),
      Width: Math.min(20000, Math.max(1, finiteNumber(dto['Width'], formula ? 200 : 360))),
      Height: Math.min(20000, Math.max(1, finiteNumber(dto['Height'], formula ? 80 : 200))),
      Transform: Array.isArray(transform) && transform.length === 6 &&
        transform.every((n: number) => Number.isFinite(n)) ? transform : null
    });
  }
  return result;
}

// The page stores the original Windows DTOs. An edit replaces just one object and
// keeps its ID, ink colour, grouping, affine transform and unrecognised extension data.
export interface BoardFormula {
  Id: string;
  Latex: string;
  FontSize: number;
  Left: number;
  Top: number;
  Width: number;
  Height: number;
  Source: string;
  CreatedAt: number;
  Color?: string;
}

function commit(page: BoardPage, next: Object[], label: string): void {
  const before = page.FormulaObjects;
  const after = next.length > 0 ? next : undefined;
  page.FormulaObjects = after;
  page.History.push({
    name: label,
    redo: (): void => { page.FormulaObjects = after; },
    undo: (): void => { page.FormulaObjects = before; }
  });
}

export function insertBoardFormula(page: BoardPage, item: BoardFormula, label: string): boolean {
  if (item.Latex.length > FORMULA_MAX_EDITABLE || !item.Latex.trim()) return false;
  commit(page, [...(page.FormulaObjects ?? []), item], label);
  return true;
}

function editable(page: BoardPage, index: number): Record<string, Object> | null {
  const original = page.FormulaObjects?.[index];
  if (!original || typeof original !== 'object' || Array.isArray(original)) return null;
  const dto = original as Record<string, Object>;
  if (typeof dto['Latex'] !== 'string') return null;
  return JSON.parse(JSON.stringify(dto)) as Record<string, Object>;
}

export function editBoardFormula(page: BoardPage, index: number, latex: string, label: string,
  minWidth: number = 0, minHeight: number = 0): boolean {
  const dto = editable(page, index);
  if (dto === null || dto['Latex'] === latex || latex.length > FORMULA_MAX_EDITABLE || !latex.trim()) return false;
  dto['Latex'] = latex;
  if (minWidth > finiteNumber(dto['Width'], 200)) dto['Width'] = Math.min(20000, minWidth);
  if (minHeight > finiteNumber(dto['Height'], 80)) dto['Height'] = Math.min(20000, minHeight);
  const next = (page.FormulaObjects ?? []).slice();
  next[index] = dto;
  commit(page, next, label);
  return true;
}

export function moveBoardFormula(page: BoardPage, item: BoardNativeText, dx: number, dy: number, label: string): boolean {
  const dto = editable(page, item.Index);
  if (dto === null || !Number.isFinite(dx) || !Number.isFinite(dy) || (dx === 0 && dy === 0)) return false;
  dto['Transform'] = appendTransform(item.Transform, [1, 0, 0, 1, dx, dy]);
  const next = (page.FormulaObjects ?? []).slice();
  next[item.Index] = dto;
  commit(page, next, label);
  return true;
}

export function deleteBoardFormula(page: BoardPage, index: number, label: string): boolean {
  if (editable(page, index) === null) return false;
  const next = (page.FormulaObjects ?? []).slice();
  next.splice(index, 1);
  commit(page, next, label);
  return true;
}

export function hitBoardFormula(objects: BoardNativeText[], view: number[], x: number, y: number): BoardNativeText | null {
  for (let i = objects.length - 1; i >= 0; i--) {
    const item = objects[i];
    if (item.Latex && hitBoardFrame(item.Left, item.Top, item.Width, item.Height, item.Transform, view, x, y)) return item;
  }
  return null;
}
