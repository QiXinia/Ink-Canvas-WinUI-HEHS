// @parity src/InkCanvas.Core/Ink/SmartScriptSession.cs
import { InkColor } from './InkColor';
import { InkPoint } from './InkPoint';
import { InkStroke } from './InkStroke';
import { PressureCurve } from './PressureCurve';
import { StrokeAttributes, TaperKind } from './StrokeAttributes';
import { collectNearbyScriptStrokes, SCRIPT_BATCH_PATH_LIMIT, SCRIPT_BATCH_POINT_LIMIT, SCRIPT_BATCH_STROKE_LIMIT,
  withinScriptBatchBudget } from './SmartScriptBatchBudget';
import { calculateSmartScriptBatch } from './SmartScriptOnline';
import type { SmartScriptOptions } from './SmartScriptLayout';
import { isHandwritingStroke } from './SmartScriptEngine';
import { SmartScriptStyle } from './SmartScriptStyle';

const REQUEST_HEADER = 8;
const STROKE_HEADER = 7;
const POINT_WIDTH = 8;
const CHANGE_HEADER = 2;
const CHANGE_POINT = 3;
const FORMAT_LIMIT = 1e12;
const REQUEST_LIMIT = REQUEST_HEADER + SCRIPT_BATCH_STROKE_LIMIT * STROKE_HEADER + SCRIPT_BATCH_POINT_LIMIT * POINT_WIDTH;
const RESULT_LIMIT = 1 + SCRIPT_BATCH_STROKE_LIMIT * CHANGE_HEADER + SCRIPT_BATCH_POINT_LIMIT * CHANGE_POINT;

function finite(value: number): boolean { return Number.isFinite(value) && Math.abs(value) <= FORMAT_LIMIT; }

function oneOf(value: number, min: number, max: number): boolean {
  return Number.isInteger(value) && value >= min && value <= max;
}

function optionsFlags(options: SmartScriptOptions): number {
  return (options.levelBaseline ? 1 : 0) | (options.harmonizeSlant ? 2 : 0) | (options.harmonizeHeight ? 4 : 0) |
    (options.harmonizeSpacing ? 8 : 0) | (options.straightenStrokes ? 16 : 0) | (options.optimizeCjk ? 32 : 0) |
    ((options.style ?? SmartScriptStyle.Natural) << 6);
}

export function shouldQueueSmartScript(strokes: InkStroke[]): boolean {
  if (strokes.length >= 256) return true;
  let points = 0;
  for (const stroke of strokes) {
    points += stroke.Count;
    if (points >= 6000) return true;
  }
  return false;
}

// This copy belongs to the worker and has no references into the open document.
export function makeSmartScriptRequest(strokes: InkStroke[], fixed: InkStroke[], options: SmartScriptOptions,
  characters?: number, lines?: number, fixedIsLocal: boolean = false): ArrayBuffer | null {
  if (!withinScriptBatchBudget(strokes)) return null;
  const context = fixedIsLocal ? fixed : collectNearbyScriptStrokes(strokes.filter(isHandwritingStroke), fixed);
  if (context === null) return null;
  const all = strokes.concat(context);
  if (!withinScriptBatchBudget(all)) return null;
  const size = all.reduce((total: number, stroke: InkStroke) => total + STROKE_HEADER + stroke.Count * POINT_WIDTH, REQUEST_HEADER);
  const buffer = new ArrayBuffer(size * Float64Array.BYTES_PER_ELEMENT);
  const data = new Float64Array(buffer);
  data.set([strokes.length, all.length, options.strength, optionsFlags(options), options.characterSpacing,
    options.lineSpacing, characters ?? 0, lines ?? 0]);
  let at = REQUEST_HEADER;
  for (const stroke of all) {
    const attributes = stroke.Attributes;
    const excluded = stroke.IsRecognizedShape || stroke.ShapeSource !== null || stroke.FileId !== null;
    data[at++] = stroke.Count;
    data[at++] = stroke.InkLayerIndex;
    data[at++] = attributes.BaseWidth;
    data[at++] = attributes.Color.packedArgb() >>> 0;
    data[at++] = (excluded ? 1 : 0) | (attributes.IsHighlighter ? 2 : 0) | (attributes.PressureCurve === PressureCurve.Const ? 4 : 0);
    data[at++] = attributes.HighlighterAlpha;
    data[at++] = attributes.TaperKind;
    for (const point of stroke.Points) {
      data[at++] = point.X;
      data[at++] = point.Y;
      data[at++] = point.Pressure;
      data[at++] = point.Width;
      data[at++] = point.TimeMs;
      data[at++] = point.TiltX;
      data[at++] = point.TiltY;
      data[at++] = point.HasPressure ? 1 : 0;
    }
  }
  return buffer;
}

function numbers(buffer: ArrayBuffer, limit: number): Float64Array | null {
  const stride = Float64Array.BYTES_PER_ELEMENT;
  if (buffer.byteLength < stride || buffer.byteLength > limit * stride || buffer.byteLength % stride !== 0) return null;
  return new Float64Array(buffer);
}

function decodeOptions(input: Float64Array): SmartScriptOptions | null {
  if (!(input[2] >= 0 && input[2] <= 1) || !oneOf(input[3], 0, (SmartScriptStyle.Rounded << 6) | 63) ||
    !(input[4] >= 0.6 && input[4] <= 1.8) || !(input[5] >= 0.8 && input[5] <= 2) ||
    !(input[6] === 0 || (input[6] >= 0.6 && input[6] <= 1.8)) ||
    !(input[7] === 0 || (input[7] >= 0.8 && input[7] <= 2))) return null;
  const flags = input[3];
  return { strength: input[2], levelBaseline: (flags & 1) !== 0, harmonizeSlant: (flags & 2) !== 0,
    harmonizeHeight: (flags & 4) !== 0, harmonizeSpacing: (flags & 8) !== 0, straightenStrokes: (flags & 16) !== 0,
    optimizeCjk: (flags & 32) !== 0, characterSpacing: input[4], lineSpacing: input[5], style: (flags >> 6) as SmartScriptStyle };
}

function decodeStrokes(input: Float64Array, count: number, canceled: () => boolean): InkStroke[] | null {
  const strokes: InkStroke[] = [];
  let total = 0;
  let at = REQUEST_HEADER;
  for (let i = 0; i < count; i++) {
    if ((i % 32 === 0 && canceled()) || at + STROKE_HEADER > input.length) return null;
    const size = input[at++];
    const layer = input[at++];
    const width = input[at++];
    const color = input[at++];
    const flags = input[at++];
    const alpha = input[at++];
    const taper = input[at++];
    if (!oneOf(size, 0, SCRIPT_BATCH_PATH_LIMIT) || !oneOf(layer, 0, 2147483647) || !finite(width) || width < 0 ||
      !oneOf(color, 0, 0xffffffff) || !oneOf(flags, 0, 7) || !finite(alpha) || !oneOf(taper, TaperKind.None, TaperKind.InkWash) ||
      at + size * POINT_WIDTH > input.length) return null;
    total += size;
    if (total > SCRIPT_BATCH_POINT_LIMIT) return null;
    const attributes = new StrokeAttributes();
    attributes.BaseWidth = width;
    attributes.Color = InkColor.fromPackedArgb(color);
    attributes.IsHighlighter = (flags & 2) !== 0;
    attributes.HighlighterAlpha = alpha;
    attributes.TaperKind = taper as TaperKind;
    attributes.PressureCurve = (flags & 4) !== 0 ? PressureCurve.Const : PressureCurve.Linear;
    const points: InkPoint[] = [];
    for (let j = 0; j < size; j++) {
      if (j % 256 === 0 && canceled()) return null;
      const x = input[at++];
      const y = input[at++];
      const pressure = input[at++];
      const weight = input[at++];
      const time = input[at++];
      const tiltX = input[at++];
      const tiltY = input[at++];
      const hardware = input[at++];
      if (!finite(x) || !finite(y) || !finite(pressure) || !finite(weight) || weight < 0 || !finite(time) ||
        !finite(tiltX) || !finite(tiltY) || !oneOf(hardware, 0, 1)) return null;
      points.push(new InkPoint(x, y, pressure, weight, time, tiltX, tiltY, hardware === 1));
    }
    const stroke = new InkStroke(attributes);
    stroke.InkLayerIndex = layer;
    stroke.IsRecognizedShape = (flags & 1) !== 0;
    stroke.restorePoints(points);
    stroke.complete();
    strokes.push(stroke);
  }
  return at === input.length ? strokes : null;
}

export function computeSmartScriptRequest(request: ArrayBuffer, canceled: () => boolean = () => false): ArrayBuffer | null {
  let stopped = false;
  const stop = (): boolean => {
    if (!stopped && canceled()) stopped = true;
    return stopped;
  };
  const input = numbers(request, REQUEST_LIMIT);
  if (input === null || input.length < REQUEST_HEADER ||
    !oneOf(input[0], 1, input[1]) || !oneOf(input[1], 1, SCRIPT_BATCH_STROKE_LIMIT)) return null;
  const options = decodeOptions(input);
  if (options === null) return null;
  const decoded = decodeStrokes(input, input[1], stop);
  if (decoded === null || stop()) return null;
  const original = decoded.slice(0, input[0]);
  const outcome = calculateSmartScriptBatch(original, options, input[6] || undefined, input[7] || undefined,
    decoded.slice(input[0]), undefined, stop);
  if (outcome.refused || stop()) return null;
  const refined = outcome.strokes;
  if (refined === null) return new ArrayBuffer(0);
  const indexes: number[] = [];
  let size = 1;
  for (let i = 0; i < original.length; i++) {
    if (i % 32 === 0 && stop()) return null;
    if (refined[i] === original[i]) continue;
    if (refined[i].Count !== original[i].Count) return null;
    indexes.push(i);
    size += CHANGE_HEADER + CHANGE_POINT * refined[i].Count;
  }
  if (size > RESULT_LIMIT) return null;
  if (indexes.length === 0) return new ArrayBuffer(0);
  const result = new ArrayBuffer(size * Float64Array.BYTES_PER_ELEMENT);
  const data = new Float64Array(result);
  data[0] = indexes.length;
  let at = 1;
  for (const index of indexes) {
    if (stop()) return null;
    data[at++] = index;
    data[at++] = refined[index].Count;
    for (const point of refined[index].Points) {
      data[at++] = point.X;
      data[at++] = point.Y;
      data[at++] = point.Width;
    }
  }
  return result;
}

// The worker supplies only new geometry. Metadata and raw pen samples remain owned by the document.
export function readSmartScriptResult(result: ArrayBuffer, source: InkStroke[]): InkStroke[] | null {
  const data = numbers(result, RESULT_LIMIT);
  if (data === null || !oneOf(data[0], 1, source.length)) return null;
  const refined = source.slice();
  let at = 1;
  let previous = -1;
  for (let i = 0; i < data[0]; i++) {
    if (at + CHANGE_HEADER > data.length) return null;
    const index = data[at++];
    const count = data[at++];
    if (!oneOf(index, previous + 1, source.length - 1) || count !== source[index].Count ||
      at + CHANGE_POINT * count > data.length) return null;
    previous = index;
    const stroke = source[index];
    const points: InkPoint[] = [];
    for (const point of stroke.Points) {
      const x = data[at++];
      const y = data[at++];
      const width = data[at++];
      if (!finite(x) || !finite(y) || !finite(width) || width < 0) return null;
      points.push(new InkPoint(x, y, point.Pressure, width, point.TimeMs, point.TiltX, point.TiltY, point.HasPressure));
    }
    const replacement = new InkStroke(stroke.Attributes.clone());
    replacement.Id = stroke.Id;
    replacement.InkLayerIndex = stroke.InkLayerIndex;
    replacement.LayerOrder = stroke.LayerOrder;
    replacement.InkWash = stroke.InkWash;
    replacement.InkWashSeed = stroke.InkWashSeed;
    replacement.restorePoints(points);
    replacement.complete();
    refined[index] = replacement;
  }
  return at === data.length ? refined : null;
}
