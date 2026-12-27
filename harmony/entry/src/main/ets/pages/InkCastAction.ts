import { InkStroke, Matrix3x2, invertMatrix, multiplyMatrix, parseIcink, washOptions } from '@inkcanvas/core';
import type { InkWashOptions } from '@inkcanvas/core';
import { transformStroke } from '@inkcanvas/ink';

export const INK_ACTION_LIMIT = 1024 * 1024;
const INSERT = 'ink.insert';

interface ActionStroke {
  Color: number;
  Width: number;
  Highlighter?: boolean;
  HighlighterAlpha?: number;
  Taper?: number;
  Nib?: number;
  NibRotation?: number;
  Shape?: boolean;
  InkWash?: InkWashOptions;
  InkWashSeed?: number;
  Points: number[][];
}

export interface InkAction {
  Version: number;
  Action: string;
  Strokes: ActionStroke[];
}

const FIELDS = ['Color', 'Width', 'Highlighter', 'HighlighterAlpha', 'Taper', 'Nib',
  'NibRotation', 'Shape', 'InkWash', 'InkWashSeed', 'Points'];

function check(condition: boolean): void {
  if (!condition) throw new Error('Invalid InkCast template');
}

function inRange(value: number, low: number, high: number): boolean {
  return Number.isFinite(value) && value >= low && value <= high;
}

function integer(value: number | undefined, low: number, high: number): boolean {
  return value === undefined || (Number.isInteger(value) && value >= low && value <= high);
}

function fields(value: Object, names: string[]): void {
  check(value !== null && typeof value === 'object' && !Array.isArray(value));
  for (const key of Object.keys(value)) check(names.includes(key));
}

// Only literal ASCII field names and one command string are supported. JSON.parse accepts duplicate
// fields and keeps the last value. Check the tiny action grammar before decoding untrusted input.
function checkTokens(text: string): void {
  check(text.length > 0 && text.length <= INK_ACTION_LIMIT && !/[^\x00-\x7F]|\\/.test(text));
  const keys: Set<string>[] = [];
  let depth = 0;
  for (let i = 0; i < text.length; i++) {
    const c = text[i];
    if (c === '{' || c === '[') {
      depth++;
      check(depth <= 6);
      if (c === '{') keys.push(new Set<string>());
    } else if (c === '}' || c === ']') {
      depth--;
      if (c === '}') keys.pop();
    } else if (c === '"') {
      const end = text.indexOf('"', i + 1);
      check(end > i && keys.length > 0);
      const name = text.slice(i + 1, end);
      const current = keys[keys.length - 1];
      check(!current.has(name));
      current.add(name);
      i = end;
    }
  }
}

function validate(action: InkAction): void {
  fields(action, ['Version', 'Action', 'Strokes']);
  check(action.Version === 1 && action.Action === INSERT && Array.isArray(action.Strokes) &&
    action.Strokes.length > 0 && action.Strokes.length <= 256);
  let count = 0;
  for (const stroke of action.Strokes) {
    fields(stroke, FIELDS);
    check(stroke.Color !== undefined && integer(stroke.Color, 0, 0xffffffff) && inRange(stroke.Width, 0.5, 120) &&
      integer(stroke.Nib, 0, 1) && integer(stroke.Taper, 0, 7) && integer(stroke.HighlighterAlpha, 0, 255) &&
      integer(stroke.InkWashSeed, -2147483648, 2147483647) &&
      (stroke.NibRotation === undefined || inRange(stroke.NibRotation, -10000, 10000)) &&
      (stroke.Highlighter === undefined || typeof stroke.Highlighter === 'boolean') &&
      (stroke.Shape === undefined || typeof stroke.Shape === 'boolean'));
    const brush = stroke.InkWash;
    if (brush !== undefined) {
      fields(brush, ['Dryness', 'Angle', 'Flatness']);
      check(inRange(brush.Dryness, 0, 1) && inRange(brush.Angle, -180, 180) && inRange(brush.Flatness, 0, 0.9));
    }
    check(Array.isArray(stroke.Points) && stroke.Points.length > 0 && stroke.Points.length <= 4096);
    count += stroke.Points.length;
    check(count <= 16384);
    for (const p of stroke.Points) {
      check(Array.isArray(p) && (p.length === 5 || p.length === 8) &&
        inRange(p[0], -100000, 100000) && inRange(p[1], -100000, 100000) &&
        inRange(p[2], 0, 1) && inRange(p[3], 0, 512) && inRange(p[4], 0, 86400000));
      if (p.length === 8) check(inRange(p[5], -90, 90) && inRange(p[6], -90, 90) && (p[7] === 0 || p[7] === 1));
    }
  }
}

export function parseInkAction(text: string): InkAction {
  checkTokens(text);
  const action = JSON.parse(text) as InkAction;
  validate(action);
  return action;
}

export function encodeInkAction(action: InkAction): string {
  validate(action);
  const text = JSON.stringify(action);
  check(text.length <= INK_ACTION_LIMIT);
  return text;
}

export function captureInkAction(strokes: InkStroke[]): InkAction {
  check(strokes.length > 0 && strokes.length <= 256);
  const items: ActionStroke[] = [];
  let count = 0;
  for (const s of strokes) {
    count += s.Count;
    check(s.Count > 0 && s.Count <= 4096 && count <= 16384);
    const a = s.Attributes;
    const rows: number[][] = [];
    for (const p of s.Points) rows.push(p.toArray());
    items.push({
      Color: a.Color.packedArgb(), Width: a.BaseWidth, Highlighter: a.IsHighlighter,
      HighlighterAlpha: a.HighlighterAlpha, Taper: a.TaperKind, Nib: a.Nib, NibRotation: a.NibRotation,
      Shape: s.IsRecognizedShape, InkWash: washOptions(s.InkWash), InkWashSeed: s.InkWashSeed, Points: rows
    });
  }
  const action: InkAction = { Version: 1, Action: INSERT, Strokes: items };
  validate(action);
  return action;
}

export function pointCount(action: InkAction): number {
  let total = 0;
  for (const stroke of action.Strokes) total += stroke.Points.length;
  return total;
}

export function placeInkAction(action: InkAction, width: number, height: number, view: Matrix3x2): InkStroke[] {
  const strokes = parseIcink(encodeInkAction(action));
  check(width > 0 && height > 0 && Math.abs(view.M11 * view.M22 - view.M12 * view.M21) > 1e-8);
  let minX = Infinity;
  let minY = Infinity;
  let maxX = -Infinity;
  let maxY = -Infinity;
  for (const s of strokes) {
    for (const p of s.Points) {
      const radius = p.Width / 2;
      minX = Math.min(minX, p.X - radius);
      minY = Math.min(minY, p.Y - radius);
      maxX = Math.max(maxX, p.X + radius);
      maxY = Math.max(maxY, p.Y + radius);
    }
  }
  const scale = Math.min(1, width * 0.8 / Math.max(1, maxX - minX), height * 0.8 / Math.max(1, maxY - minY));
  const fit = new Matrix3x2(scale, 0, 0, scale, (width - (minX + maxX) * scale) / 2, (height - (minY + maxY) * scale) / 2);
  const placement = multiplyMatrix(fit, invertMatrix(view));
  for (const stroke of strokes) transformStroke(stroke, placement, true);
  return strokes;
}
