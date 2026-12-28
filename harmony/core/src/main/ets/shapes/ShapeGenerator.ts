// @parity src/InkCanvas.Core/Shapes/ShapeGenerator.cs
import { InkColor } from '../ink/InkColor';
import { InkPoint } from '../ink/InkPoint';
import { InkStroke } from '../ink/InkStroke';
import { PenNib, StrokeAttributes, TaperKind } from '../ink/StrokeAttributes';
import type { StrokeAttributesInput } from '../ink/StrokeAttributes';
import { ShapeKind, ellipseArc } from './ShapeKind';
import type { PointLike } from './ShapeKind';
import { GridShapeOptions, planePaths } from './PlaneShapes';
import { roundSolid, solidBase, solidEdges } from './SolidShapes';

export { ShapeKind } from './ShapeKind';
export type { PointLike } from './ShapeKind';
export { GridShapeOptions, isGridShape, polygonSides } from './PlaneShapes';
export { isTwoStepSolid, solidBaseEnd } from './SolidShapes';

export interface StrokePointSummary {
  X: number;
  Y: number;
  Pressure: number;
  Width: number;
  TimeMs: number;
}

export interface StrokeSummary {
  Points: StrokePointSummary[];
  ColorPacked: number;
  BaseWidth: number;
  IsHighlighter: boolean;
  HighlighterAlpha: number;
  TaperKind: number;
  IsRecognizedShape: boolean;
}

export interface SnapResult {
  end: PointLike;
  sin: number;
  cos: number;
}

/** 整椭圆采样密度（与 C# FullEllipseSegments 一致）。 */
const FULL_ELLIPSE_SEGMENTS: number = 72;

/** 虚线：dash 5px，周期 5*2.76 = 13.8px。 */
export const DashLength: number = 5;
export const DashPeriod: number = 5 * 2.76;

/** 点线：每 3*2.76 = 8.28px 一个压力 0.8 的单点。 */
export const DotPeriod: number = 3 * 2.76;
export const DotPressure: number = 0.8;

/** 椭圆角向虚线：宽度 0.05π，周期 0.05π*1.66 = 0.083π。 */
export const EllipseDashStep: number = 0.05;
export const EllipseDashPeriod: number = 0.05 * 1.66;

/** 柱/锥底面椭圆短轴 = 宽度 / 2.646。 */
export const SolidEllipseRatio: number = 2.646;

// ---- kind predicates (mirror C# IsHyperbola / HasHyperbolaFoci / HasHyperbolaAsymptotes) ----

export function isHyperbola(kind: number): boolean {
  return kind === ShapeKind.Hyperbola || kind === ShapeKind.HyperbolaWithFoci
    || kind === ShapeKind.HyperbolaWithAsymptotes || kind === ShapeKind.HyperbolaWithFociAndAsymptotes;
}

export function hasHyperbolaFoci(kind: number): boolean {
  return kind === ShapeKind.HyperbolaWithFoci || kind === ShapeKind.HyperbolaWithFociAndAsymptotes;
}

export function hasHyperbolaAsymptotes(kind: number): boolean {
  return kind === ShapeKind.HyperbolaWithAsymptotes || kind === ShapeKind.HyperbolaWithFociAndAsymptotes;
}

function toAttributes(input: StrokeAttributesInput): StrokeAttributes {
  const attributes = new StrokeAttributes();
  attributes.Color = InkColor.fromPackedArgb(input.ColorPacked);
  attributes.BaseWidth = input.BaseWidth;
  attributes.IsHighlighter = input.IsHighlighter === true;
  attributes.HighlighterAlpha = input.HighlighterAlpha;
  attributes.TaperKind = input.TaperKind as TaperKind;
  return attributes;
}

function distance(a: PointLike, b: PointLike): number {
  const dx = b.X - a.X;
  const dy = b.Y - a.Y;
  return Math.sqrt(dx * dx + dy * dy);
}

function summarizeStroke(stroke: InkStroke): StrokeSummary {
  const points: StrokePointSummary[] = [];
  const source = stroke.Points;
  for (let i = 0; i < source.length; i++) {
    const p = source[i];
    points.push({ X: p.X, Y: p.Y, Pressure: p.Pressure, Width: p.Width, TimeMs: p.TimeMs });
  }
  return {
    Points: points,
    ColorPacked: stroke.Attributes.Color.packedArgb(),
    BaseWidth: stroke.Attributes.BaseWidth,
    IsHighlighter: stroke.Attributes.IsHighlighter,
    HighlighterAlpha: stroke.Attributes.HighlighterAlpha,
    TaperKind: stroke.Attributes.TaperKind,
    IsRecognizedShape: stroke.IsRecognizedShape
  };
}

function summarize(strokes: InkStroke[]): StrokeSummary[] {
  const result: StrokeSummary[] = [];
  for (let i = 0; i < strokes.length; i++) {
    result.push(summarizeStroke(strokes[i]));
  }
  return result;
}

function appendAll(target: InkStroke[], source: InkStroke[]): void {
  for (let i = 0; i < source.length; i++) {
    target.push(source[i]);
  }
}

// ---- primitives ---------------------------------------------------------

function strokeInk(attrs: StrokeAttributes, pts: PointLike[]): InkStroke {
  const stroke = new InkStroke(attrs.clone());
  stroke.Attributes.Nib = PenNib.Round;
  let t = 0;
  for (let i = 0; i < pts.length; i++) {
    stroke.addPoint(pts[i].X, pts[i].Y, 0.5, t);
    t += 8;
  }
  return stroke;
}

function dotInk(attrs: StrokeAttributes, center: PointLike, pressure: number): InkStroke {
  const stroke = new InkStroke(attrs.clone());
  stroke.Attributes.Nib = PenNib.Round;
  const width = attrs.BaseWidth * (pressure / 0.5);
  stroke.restorePoints([new InkPoint(center.X, center.Y, pressure, width, 0)]);
  return stroke;
}

function arrowWithHeadInk(attrs: StrokeAttributes, start: PointLike, end: PointLike, w: number, h: number): InkStroke {
  const dirX = end.X - start.X;
  const dirY = end.Y - start.Y;
  if (dirX * dirX + dirY * dirY < 1e-4) {
    return strokeInk(attrs, [start, end]);
  }
  const theta = Math.atan2(start.Y - end.Y, start.X - end.X);
  const sint = Math.sin(theta);
  const cost = Math.cos(theta);
  const barb1: PointLike = {
    X: end.X + (w * cost - h * sint),
    Y: end.Y + (w * sint + h * cost)
  };
  const barb2: PointLike = {
    X: end.X + (w * cost + h * sint),
    Y: end.Y - (h * cost - w * sint)
  };
  return strokeInk(attrs, [start, end, barb1, end, barb2]);
}

function dashedInk(attrs: StrokeAttributes, start: PointLike, end: PointLike, dash: number, gap: number): InkStroke[] {
  const result: InkStroke[] = [];
  const deltaX = end.X - start.X;
  const deltaY = end.Y - start.Y;
  const len = Math.sqrt(deltaX * deltaX + deltaY * deltaY);
  if (len < 0.5) {
    return result;
  }
  const dirX = deltaX / len;
  const dirY = deltaY / len;
  let pos = 0;
  while (pos < len) {
    const stop = Math.min(pos + dash, len);
    result.push(strokeInk(attrs, [
      { X: start.X + dirX * pos, Y: start.Y + dirY * pos },
      { X: start.X + dirX * stop, Y: start.Y + dirY * stop }
    ]));
    pos = stop + gap;
  }
  return result;
}

function dotsInk(attrs: StrokeAttributes, start: PointLike, end: PointLike): InkStroke[] {
  const result: InkStroke[] = [];
  const deltaX = end.X - start.X;
  const deltaY = end.Y - start.Y;
  const len = Math.sqrt(deltaX * deltaX + deltaY * deltaY);
  if (len <= 0) {
    return result;
  }
  const dirX = deltaX / len;
  const dirY = deltaY / len;
  for (let i = 0; i < len; i += DotPeriod) {
    result.push(dotInk(attrs, { X: start.X + dirX * i, Y: start.Y + dirY * i }, DotPressure));
  }
  return result;
}

function parabolaBranchesInk(attrs: StrokeAttributes, vertex: PointLike, a: number, extent: number): InkStroke[] {
  const down: PointLike[] = [];
  const up: PointLike[] = [];
  for (let i = 0; i <= extent; i += 0.5) {
    down.push({ X: vertex.X - a * i * i, Y: vertex.Y + i });
    up.push({ X: vertex.X - a * i * i, Y: vertex.Y - i });
  }
  return [strokeInk(attrs, down), strokeInk(attrs, up)];
}

export function ellipsePoints(center: PointLike, rx: number, ry: number, from: number, to: number, segments: number): PointLike[] {
  return ellipseArc(center, rx, ry, from, to, segments);
}

function ellipseStrokeInk(attrs: StrokeAttributes, center: PointLike, rx: number, ry: number): InkStroke {
  return strokeInk(attrs, ellipsePoints(center, Math.max(rx, 0.5), Math.max(ry, 0.5), 0, 2 * Math.PI, FULL_ELLIPSE_SEGMENTS));
}

function segmentsFor(from: number, to: number): number {
  return Math.max(2, Math.ceil(FULL_ELLIPSE_SEGMENTS * (to - from) / (2 * Math.PI)));
}

function dashedEllipseArcsInk(
  attrs: StrokeAttributes,
  center: PointLike,
  rx: number,
  ry: number,
  frontHalf: boolean,
  backHalf: boolean
): InkStroke[] {
  const result: InkStroke[] = [];
  const safeRx = Math.max(rx, 0.5);
  const safeRy = Math.max(ry, 0.5);
  // C# 以 float 累加角向参数；用 fround 复刻 32 位步进，避免末段累积误差超过 1e-4。
  const step = Math.fround(EllipseDashStep);
  const period = Math.fround(Math.fround(0.05) * Math.fround(1.66));
  const piF = Math.fround(Math.PI);
  const unitF = Math.fround(0.01);

  const addHalf = (from: number, to: number): void => {
    for (let i = from; i < to; i = Math.fround(i + period)) {
      const a0 = Math.fround(piF * i);
      const a1 = Math.fround(piF * Math.fround(i + step));
      const segments = Math.max(2, Math.ceil(Math.fround(Math.fround(a1 - a0) / unitF)));
      result.push(strokeInk(attrs, ellipsePoints(center, safeRx, safeRy, a0, a1, segments)));
    }
  };

  if (frontHalf) {
    addHalf(0, 1);
  }
  if (backHalf) {
    addHalf(1, 2);
  }
  return result;
}

function snapParallel(start: PointLike, end: PointLike): SnapResult {
  let snapped: PointLike = { X: end.X, Y: end.Y };
  const d = distance(start, end);
  if (d <= 0) {
    return { end: snapped, sin: 0, cos: 0 };
  }
  let sin = (start.Y - end.Y) / d;
  let cos = (end.X - start.X) / d;
  const tan = Math.abs(sin / cos);

  if (tan < 1 / 12) {
    sin = 0;
    cos = 1;
    snapped = { X: end.X, Y: start.Y };
  }
  if (tan > 0.52 && tan < 0.63) {
    sin = Math.sign(sin) * 0.5;
    cos = Math.sign(cos) * 0.866;
    snapped = { X: start.X + d * cos, Y: start.Y - d * sin };
  }
  if (tan > 0.92 && tan < 1.08) {
    sin = Math.sign(sin) * 0.707;
    cos = Math.sign(cos) * 0.707;
    snapped = { X: start.X + d * cos, Y: start.Y - d * sin };
  }
  if (tan > 1.63 && tan < 1.95) {
    sin = Math.sign(sin) * 0.866;
    cos = Math.sign(cos) * 0.5;
    snapped = { X: start.X + d * cos, Y: start.Y - d * sin };
  }
  if (Math.abs(cos / sin) < 1 / 12) {
    snapped = { X: start.X, Y: snapped.Y };
    sin = 1;
    cos = 0;
  }
  return { end: snapped, sin: sin, cos: cos };
}

export function snapParallelEnd(startX: number, startY: number, endX: number, endY: number): PointLike {
  return snapParallel({ X: startX, Y: startY }, { X: endX, Y: endY }).end;
}

export function parallelLines(attrs: StrokeAttributesInput, startX: number, startY: number, endX: number, endY: number): StrokeSummary[] {
  const a = toAttributes(attrs);
  const start: PointLike = { X: startX, Y: startY };
  const end: PointLike = { X: endX, Y: endY };
  const result: InkStroke[] = [];
  const snapped = snapParallel(start, end);
  if (distance(start, snapped.end) <= 0) {
    return summarize(result);
  }
  const nX = snapped.sin;
  const nY = snapped.cos;
  const x = 25;
  const factors: number[] = [-3, -1, 1, 3];
  for (let i = 0; i < factors.length; i++) {
    const offset = x * factors[i];
    result.push(strokeInk(a, [
      { X: start.X + nX * offset, Y: start.Y + nY * offset },
      { X: snapped.end.X + nX * offset, Y: snapped.end.Y + nY * offset }
    ]));
  }
  return summarize(result);
}

// ---- public primitives (returning InkStroke, like C#) -------------------

export function stroke(attrs: StrokeAttributesInput, pts: PointLike[]): InkStroke {
  return strokeInk(toAttributes(attrs), pts);
}

export function dot(attrs: StrokeAttributesInput, center: PointLike, pressure: number): InkStroke {
  return dotInk(toAttributes(attrs), center, pressure);
}

export function arrow(attrs: StrokeAttributesInput, start: PointLike, end: PointLike): InkStroke {
  return arrowWithHeadInk(toAttributes(attrs), start, end, 30, 10);
}

export function axisArrow(attrs: StrokeAttributesInput, start: PointLike, end: PointLike): InkStroke {
  return arrowWithHeadInk(toAttributes(attrs), start, end, 20, 7);
}

export function dashedLine(
  attrs: StrokeAttributesInput,
  startX: number,
  startY: number,
  endX: number,
  endY: number,
  dash: number,
  gap: number
): StrokeSummary[] {
  return summarize(dashedInk(
    toAttributes(attrs),
    { X: startX, Y: startY },
    { X: endX, Y: endY },
    dash,
    gap
  ));
}

export function dots(attrs: StrokeAttributesInput, startX: number, startY: number, endX: number, endY: number): StrokeSummary[] {
  return summarize(dotsInk(toAttributes(attrs), { X: startX, Y: startY }, { X: endX, Y: endY }));
}

export function dottedLine(attrs: StrokeAttributesInput, startX: number, startY: number, endX: number, endY: number): StrokeSummary[] {
  return dots(attrs, startX, startY, endX, endY);
}

export function ellipseStroke(attrs: StrokeAttributesInput, centerX: number, centerY: number, rx: number, ry: number): StrokeSummary {
  return summarizeStroke(ellipseStrokeInk(toAttributes(attrs), { X: centerX, Y: centerY }, rx, ry));
}

export function dashedEllipseArcs(
  attrs: StrokeAttributesInput,
  centerX: number,
  centerY: number,
  rx: number,
  ry: number,
  frontHalf: boolean,
  backHalf: boolean
): StrokeSummary[] {
  return summarize(dashedEllipseArcsInk(toAttributes(attrs), { X: centerX, Y: centerY }, rx, ry, frontHalf, backHalf));
}

// ---- total entry --------------------------------------------------------

function roundedOutline(left: number, top: number, right: number, bottom: number, radius: number,
  superellipse: boolean): PointLike[] {
  if (radius < 0.001) {
    return [{ X: left, Y: top }, { X: right, Y: top }, { X: right, Y: bottom },
      { X: left, Y: bottom }, { X: left, Y: top }];
  }
  const centers: PointLike[] = [{ X: right - radius, Y: bottom - radius }, { X: left + radius, Y: bottom - radius },
    { X: left + radius, Y: top + radius }, { X: right - radius, Y: top + radius }];
  const directions: PointLike[] = [{ X: 1, Y: 0 }, { X: 0, Y: 1 }, { X: -1, Y: 0 }, { X: 0, Y: -1 }];
  const outline: PointLike[] = [];
  for (let corner = 0; corner < 4; corner++) {
    const center = centers[corner];
    const from = directions[corner];
    const to = directions[(corner + 1) % 4];
    for (let step = 0; step <= 16; step++) {
      const phase = step * Math.PI / 32;
      let u = step === 16 ? 0 : Math.cos(phase);
      let v = Math.sin(phase);
      if (superellipse) { u = Math.sqrt(u); v = Math.sqrt(v); }
      outline.push({ X: center.X + radius * (u * from.X + v * to.X),
        Y: center.Y + radius * (u * from.Y + v * to.Y) });
    }
  }
  outline.push(outline[0]);
  return outline;
}

export function generate(
  kind: number,
  startX: number,
  startY: number,
  endX: number,
  endY: number,
  attrs: StrokeAttributesInput,
  sides: number = 5,
  grid?: GridShapeOptions
): StrokeSummary[] {
  if (!Number.isFinite(endX - startX) || !Number.isFinite(endY - startY)) return [];
  const a = toAttributes(attrs);
  const start: PointLike = { X: startX, Y: startY };
  const end: PointLike = { X: endX, Y: endY };
  const result: InkStroke[] = [];
  const w = end.X - start.X;
  const h = end.Y - start.Y;
  const center: PointLike = { X: (start.X + end.X) * 0.5, Y: (start.Y + end.Y) * 0.5 };
  const rx = Math.abs(w) * 0.5;
  const ry = Math.abs(h) * 0.5;

  switch (kind) {
    case ShapeKind.Cube:
    case ShapeKind.TriangularPrism:
    case ShapeKind.PentagonalPrism:
    case ShapeKind.HexagonalPrism:
    case ShapeKind.SquarePyramid:
    case ShapeKind.TriangularFrustum:
    case ShapeKind.SquareFrustum:
    case ShapeKind.PentagonalFrustum:
    case ShapeKind.HexagonalFrustum: {
      const face = solidBase(kind, start, end);
      for (let i = 0; i < face.length; i++) result.push(strokeInk(a, [face[i], face[(i + 1) % face.length]]));
      break;
    }
    case ShapeKind.ConeFrustum:
    case ShapeKind.Sphere:
    case ShapeKind.Hemisphere:
      for (const path of roundSolid(kind, start, end, DashLength, DashPeriod, SolidEllipseRatio)) {
        result.push(strokeInk(a, path));
      }
      break;
    case ShapeKind.CoordinateTwoPoint:
      if (Math.abs(w) < 0.01 || Math.abs(h) < 0.01) break;
      result.push(arrowWithHeadInk(a, start, { X: end.X, Y: start.Y }, 20, 7));
      result.push(arrowWithHeadInk(a, start, { X: start.X, Y: end.Y }, 20, 7));
      break;
    case ShapeKind.Polygon:
    case ShapeKind.Sector:
    case ShapeKind.SquareGrid:
    case ShapeKind.RuledLines:
    case ShapeKind.TableGrid:
    case ShapeKind.PolarGrid:
    case ShapeKind.NumberLine:
    case ShapeKind.IsoscelesTriangle:
    case ShapeKind.EquilateralTriangle:
    case ShapeKind.RightTrapezoid:
    case ShapeKind.CircularArc:
    case ShapeKind.CircularSegment:
      for (const path of planePaths(kind, start, end, sides, grid)) result.push(strokeInk(a, path));
      break;
    case ShapeKind.RoundedRectangle:
    case ShapeKind.SuperRoundedRectangle:
    case ShapeKind.RoundedRectangleRing: {
      const half = Math.min(rx, ry);
      if (half < 0.005) break;
      const superellipse = kind === ShapeKind.SuperRoundedRectangle;
      const radius = half * (superellipse ? 0.75 : 0.48);
      const left = center.X - rx;
      const right = center.X + rx;
      const top = center.Y - ry;
      const bottom = center.Y + ry;
      result.push(strokeInk(a, roundedOutline(left, top, right, bottom, radius, superellipse)));
      if (kind === ShapeKind.RoundedRectangleRing) {
        const inset = half * 0.24;
        result.push(strokeInk(a, roundedOutline(left + inset, top + inset, right - inset, bottom - inset,
          radius - inset, false).reverse()));
      }
      break;
    }
    case ShapeKind.Line:
      result.push(strokeInk(a, [start, end]));
      break;

    case ShapeKind.DashedLine:
      appendAll(result, dashedInk(a, start, end, DashLength, DashPeriod - DashLength));
      break;

    case ShapeKind.DotLine:
      appendAll(result, dotsInk(a, start, end));
      break;

    case ShapeKind.Arrow:
      result.push(arrowWithHeadInk(a, start, end, 30, 10));
      break;

    case ShapeKind.ParallelLine:
      appendAll(result, parallelLinesInk(a, start, end));
      break;

    case ShapeKind.CoordinateBoth:
      result.push(arrowWithHeadInk(a, { X: 2 * start.X - (end.X - 20), Y: start.Y }, { X: end.X, Y: start.Y }, 20, 7));
      result.push(arrowWithHeadInk(a, { X: start.X, Y: 2 * start.Y - (end.Y + 20) }, { X: start.X, Y: end.Y }, 20, 7));
      break;

    case ShapeKind.CoordinateXOneWay:
      if (Math.abs(w) < 0.01) {
        break;
      }
      result.push(arrowWithHeadInk(a, { X: start.X + Math.sign(-w) * 25, Y: start.Y }, { X: end.X, Y: start.Y }, 20, 7));
      result.push(arrowWithHeadInk(a, { X: start.X, Y: 2 * start.Y - (end.Y + 20) }, { X: start.X, Y: end.Y }, 20, 7));
      break;

    case ShapeKind.CoordinateYOneWay:
      if (Math.abs(h) < 0.01) {
        break;
      }
      result.push(arrowWithHeadInk(a, { X: 2 * start.X - (end.X - 20), Y: start.Y }, { X: end.X, Y: start.Y }, 20, 7));
      result.push(arrowWithHeadInk(a, { X: start.X, Y: start.Y + Math.sign(-h) * 25 }, { X: start.X, Y: end.Y }, 20, 7));
      break;

    case ShapeKind.CoordinateFirstQuadrant:
      if (Math.abs(w) < 0.01 || Math.abs(h) < 0.01) {
        break;
      }
      result.push(arrowWithHeadInk(a, { X: start.X + Math.sign(-w) * 25, Y: start.Y }, { X: end.X, Y: start.Y }, 20, 7));
      result.push(arrowWithHeadInk(a, { X: start.X, Y: start.Y + Math.sign(-h) * 25 }, { X: start.X, Y: end.Y }, 20, 7));
      break;

    case ShapeKind.Coordinate3D: {
      result.push(arrowWithHeadInk(a, start, { X: start.X + Math.abs(w), Y: start.Y }, 20, 7));
      result.push(arrowWithHeadInk(a, start, { X: start.X, Y: start.Y - Math.abs(h) }, 20, 7));
      const d = (Math.abs(w) + Math.abs(h)) * 0.5;
      result.push(arrowWithHeadInk(a, start, { X: start.X - d / 1.76, Y: start.Y + d / 1.76 }, 20, 7));
      break;
    }

    case ShapeKind.Rectangle:
      result.push(strokeInk(a, [
        start,
        { X: start.X, Y: end.Y },
        end,
        { X: end.X, Y: start.Y },
        start
      ]));
      break;

    case ShapeKind.Square: {
      const side = Math.max(Math.abs(w), Math.abs(h));
      const opposite: PointLike = { X: start.X + (w < 0 ? -side : side), Y: start.Y + (h < 0 ? -side : side) };
      result.push(strokeInk(a, [start, { X: start.X, Y: opposite.Y }, opposite, { X: opposite.X, Y: start.Y }, start]));
      break;
    }

    case ShapeKind.Triangle:
      result.push(strokeInk(a, [{ X: center.X, Y: start.Y }, end, { X: start.X, Y: end.Y }, { X: center.X, Y: start.Y }]));
      break;

    case ShapeKind.RightTriangle:
      result.push(strokeInk(a, [start, { X: start.X, Y: end.Y }, end, start]));
      break;

    case ShapeKind.Diamond:
      result.push(strokeInk(a, [
        { X: center.X, Y: start.Y },
        { X: end.X, Y: center.Y },
        { X: center.X, Y: end.Y },
        { X: start.X, Y: center.Y },
        { X: center.X, Y: start.Y }
      ]));
      break;

    case ShapeKind.Parallelogram:
      result.push(strokeInk(a, [
        { X: start.X + w / 4, Y: start.Y },
        { X: end.X, Y: start.Y },
        { X: end.X - w / 4, Y: end.Y },
        { X: start.X, Y: end.Y },
        { X: start.X + w / 4, Y: start.Y }
      ]));
      break;

    case ShapeKind.Trapezoid:
      result.push(strokeInk(a, [
        { X: start.X + w / 4, Y: start.Y },
        { X: end.X - w / 4, Y: start.Y },
        end,
        { X: start.X, Y: end.Y },
        { X: start.X + w / 4, Y: start.Y }
      ]));
      break;

    case ShapeKind.Tetrahedron: {
      const tetraApex: PointLike = { X: center.X, Y: start.Y };
      const left: PointLike = { X: start.X, Y: end.Y - h / 5 };
      const right: PointLike = { X: end.X, Y: end.Y - h / 5 };
      const front: PointLike = { X: center.X, Y: end.Y };
      result.push(strokeInk(a, [tetraApex, left, front, right, tetraApex]));
      result.push(strokeInk(a, [tetraApex, front]));
      appendAll(result, dashedInk(a, left, right, DashLength, DashPeriod - DashLength));
      break;
    }

    case ShapeKind.RectangleFromCenter:
      result.push(strokeInk(a, [
        { X: 2 * start.X - end.X, Y: 2 * start.Y - end.Y },
        { X: 2 * start.X - end.X, Y: end.Y },
        end,
        { X: end.X, Y: 2 * start.Y - end.Y },
        { X: 2 * start.X - end.X, Y: 2 * start.Y - end.Y }
      ]));
      break;

    case ShapeKind.Ellipse:
      result.push(ellipseStrokeInk(a, center, rx, ry));
      break;

    case ShapeKind.Circle:
    case ShapeKind.DashedCircle: {
      const r = Math.max(Math.abs(w), Math.abs(h)) / 2;
      const circleCenter: PointLike = { X: start.X + (w < 0 ? -r : r), Y: start.Y + (h < 0 ? -r : r) };
      if (kind === ShapeKind.Circle) {
        result.push(ellipseStrokeInk(a, circleCenter, r, r));
      } else {
        appendAll(result, dashedEllipseArcsInk(a, circleCenter, r, r, true, true));
      }
      break;
    }

    case ShapeKind.CircleFromCenter: {
      const radius = distance(start, end);
      result.push(ellipseStrokeInk(a, start, radius, radius));
      break;
    }

    case ShapeKind.EllipseFromCenter:
      result.push(ellipseStrokeInk(a, start, Math.abs(w), Math.abs(h)));
      break;

    case ShapeKind.EllipseWithFoci:
    case ShapeKind.EllipseWithFociFromCenter: {
      // EllipseWithFoci: center = 两点中点, a=|dx|/2, b=|dy|/2；
      // EllipseWithFociFromCenter: center = 按下点, a=|dx|, b=|dy|。焦点为主轴上压力 1 单点。
      const fromCenter = kind === ShapeKind.EllipseWithFociFromCenter;
      const origin: PointLike = fromCenter ? start : center;
      const aa = fromCenter ? Math.abs(w) : rx;
      const bb = fromCenter ? Math.abs(h) : ry;
      result.push(ellipseStrokeInk(a, origin, aa, bb));
      const c = Math.sqrt(Math.abs(aa * aa - bb * bb));
      if (aa > bb) {
        result.push(dotInk(a, { X: origin.X + c, Y: origin.Y }, 1));
        result.push(dotInk(a, { X: origin.X - c, Y: origin.Y }, 1));
      } else if (aa < bb) {
        result.push(dotInk(a, { X: origin.X, Y: origin.Y - c }, 1));
        result.push(dotInk(a, { X: origin.X, Y: origin.Y + c }, 1));
      }
      break;
    }

    case ShapeKind.DashedCircleFromCenter: {
      const r = distance(start, end);
      appendAll(result, dashedEllipseArcsInk(a, start, r, r, true, true));
      break;
    }

    case ShapeKind.Hyperbola:
    case ShapeKind.HyperbolaWithFoci:
    case ShapeKind.HyperbolaWithAsymptotes:
    case ShapeKind.HyperbolaWithFociAndAsymptotes:
      // 两步图形第一步：过中心的两条虚线渐近线；曲线本身在 generateHyperbolaBranches（第二步）。
      if (Math.abs(w) < 0.01 || Math.abs(h) < 0.01) {
        break;
      }
      appendAll(result, dashedInk(a, { X: 2 * start.X - end.X, Y: 2 * start.Y - end.Y }, end, DashLength, DashPeriod - DashLength));
      appendAll(result, dashedInk(a, { X: 2 * start.X - end.X, Y: end.Y }, { X: end.X, Y: 2 * start.Y - end.Y }, DashLength, DashPeriod - DashLength));
      break;

    case ShapeKind.ParabolaUp:
    case ShapeKind.ParabolaUpWithFoci: {
      // y = a·x²，顶点在按下点，a 使曲线恰好经过拖拽终点：a = (ini.Y-end.Y)/dx²。两条半支。
      if (Math.abs(w) < 0.01 || Math.abs(h) < 0.01) {
        break;
      }
      const pa = (start.Y - end.Y) / (w * w);
      const right: PointLike[] = [];
      const left: PointLike[] = [];
      for (let i = 0; i <= Math.abs(w); i += 0.5) {
        right.push({ X: start.X + i, Y: start.Y - pa * i * i });
        left.push({ X: start.X - i, Y: start.Y - pa * i * i });
      }
      result.push(strokeInk(a, right));
      result.push(strokeInk(a, left));
      if (kind === ShapeKind.ParabolaUpWithFoci) {
        result.push(dotInk(a, { X: start.X, Y: start.Y - 1 / (4 * pa) }, 1));
      }
      break;
    }

    case ShapeKind.ParabolaRight: {
      if (Math.abs(w) < 0.01 || Math.abs(h) < 0.01) {
        break;
      }
      const pa = (start.X - end.X) / (h * h);
      appendAll(result, parabolaBranchesInk(a, start, pa, Math.abs(h)));
      break;
    }

    case ShapeKind.ParabolaWithFoci: {
      if (Math.abs(w) < 0.01 || Math.abs(h) < 0.01) {
        break;
      }
      const p = h * h / (2 * (start.X - end.X));
      const pa = 0.5 / p;
      appendAll(result, parabolaBranchesInk(a, start, pa, Math.abs(h)));
      result.push(dotInk(a, { X: start.X - p / 2, Y: start.Y }, 1));
      break;
    }

    case ShapeKind.Cylinder: {
      const halfW = Math.abs(w) / 2;
      const halfH = halfW / SolidEllipseRatio;
      const midX = center.X;
      const top = Math.min(start.Y, end.Y);
      const bottom = Math.max(start.Y, end.Y);
      result.push(ellipseStrokeInk(a, { X: midX, Y: top }, halfW, halfH));
      result.push(strokeInk(a, ellipsePoints({ X: midX, Y: bottom }, halfW, halfH, 0, Math.PI, segmentsFor(0, Math.PI))));
      appendAll(result, dashedEllipseArcsInk(a, { X: midX, Y: bottom }, halfW, halfH, false, true));
      result.push(strokeInk(a, [{ X: start.X, Y: top }, { X: start.X, Y: bottom }]));
      result.push(strokeInk(a, [{ X: end.X, Y: top }, { X: end.X, Y: bottom }]));
      break;
    }

    case ShapeKind.Cone: {
      const halfW = Math.abs(w) / 2;
      const halfH = halfW / SolidEllipseRatio;
      const apex: PointLike = { X: center.X, Y: start.Y };
      const baseCenter: PointLike = { X: center.X, Y: end.Y };
      if (h < 0) {
        result.push(ellipseStrokeInk(a, baseCenter, halfW, halfH));
      } else {
        result.push(strokeInk(a, ellipsePoints(baseCenter, halfW, halfH, 0, Math.PI, segmentsFor(0, Math.PI))));
        appendAll(result, dashedEllipseArcsInk(a, baseCenter, halfW, halfH, false, true));
      }
      result.push(strokeInk(a, [apex, { X: start.X, Y: end.Y }]));
      result.push(strokeInk(a, [apex, end]));
      break;
    }

    case ShapeKind.Cuboid:
      // 两步图形第一步：前面画成 4 条独立棱，便于后期单独擦除某一条棱；深度棱见 generateCuboidDepth。
      result.push(strokeInk(a, [start, { X: start.X, Y: end.Y }]));
      result.push(strokeInk(a, [{ X: start.X, Y: end.Y }, end]));
      result.push(strokeInk(a, [end, { X: end.X, Y: start.Y }]));
      result.push(strokeInk(a, [start, { X: end.X, Y: start.Y }]));
      break;
  }

  for (let i = 0; i < result.length; i++) {
    result[i].IsRecognizedShape = true;
    result[i].complete();
  }
  return summarize(result);
}

// ---- two-step second passes --------------------------------------------

export function generateSolid(kind: number, startX: number, startY: number, endX: number, endY: number,
  offsetX: number, offsetY: number, attrs: StrokeAttributesInput): StrokeSummary[] {
  if (kind === ShapeKind.Cuboid) return generateCuboid(startX, startY, endX, endY, offsetX, offsetY, attrs);
  const a = toAttributes(attrs);
  const strokes: InkStroke[] = [];
  const edges = solidEdges(kind, { X: startX, Y: startY }, { X: endX, Y: endY }, offsetX, offsetY);
  for (const edge of edges) {
    if (edge.visible) strokes.push(strokeInk(a, [edge.start, edge.end]));
    else appendAll(strokes, dashedInk(a, edge.start, edge.end, DashLength, DashPeriod - DashLength));
  }
  for (const stroke of strokes) {
    stroke.IsRecognizedShape = true;
    stroke.complete();
  }
  return summarize(strokes);
}

export function generateCuboidDepth(
  frontTopX: number,
  frontTopY: number,
  frontBottomX: number,
  frontBottomY: number,
  depth: number,
  attrs: StrokeAttributesInput
): StrokeSummary[] {
  const a = toAttributes(attrs);
  const result: InkStroke[] = [];
  const frontTop: PointLike = { X: frontTopX, Y: frontTopY };
  const frontBottom: PointLike = { X: frontBottomX, Y: frontBottomY };
  const d = Math.abs(depth);
  const ft: PointLike = { X: frontTop.X + d, Y: frontTop.Y - d };
  const fb: PointLike = { X: frontBottom.X + d, Y: frontBottom.Y - d };
  const ftr: PointLike = { X: frontBottom.X, Y: frontTop.Y };

  result.push(strokeInk(a, [ft, { X: fb.X, Y: ft.Y }]));
  appendAll(result, dashedInk(a, { X: ft.X, Y: fb.Y }, fb, DashLength, DashPeriod - DashLength));
  result.push(strokeInk(a, [frontTop, ft]));
  result.push(strokeInk(a, [ftr, { X: ftr.X + d, Y: ftr.Y - d }]));
  appendAll(result, dashedInk(a, { X: frontTop.X, Y: frontBottom.Y }, { X: ft.X, Y: fb.Y }, DashLength, DashPeriod - DashLength));
  result.push(strokeInk(a, [frontBottom, fb]));
  appendAll(result, dashedInk(a, ft, { X: ft.X, Y: fb.Y }, DashLength, DashPeriod - DashLength));
  result.push(strokeInk(a, [{ X: fb.X, Y: ft.Y }, fb]));

  for (let i = 0; i < result.length; i++) {
    result[i].IsRecognizedShape = true;
    result[i].complete();
  }
  return summarize(result);
}

/**
 * 长方体两步（带符号深度向量版）：第二次拖拽给出 offset，隐藏棱跟随较远的面。
 * 与 C# GenerateCuboid 一致（C# InkController 提交两步长方体时调用此版本）。
 */
export function generateCuboid(
  firstX: number,
  firstY: number,
  secondX: number,
  secondY: number,
  offsetX: number,
  offsetY: number,
  attrs: StrokeAttributesInput
): StrokeSummary[] {
  const a = toAttributes(attrs);
  const first: PointLike = { X: firstX, Y: firstY };
  const second: PointLike = { X: secondX, Y: secondY };
  const offset: PointLike = { X: offsetX, Y: offsetY };
  const corners: PointLike[] = [
    first,
    { X: second.X, Y: first.Y },
    second,
    { X: first.X, Y: second.Y }
  ];
  const secondIsNear = offset.Y > 0 || (offset.Y === 0 && offset.X < 0);
  const towardNear: PointLike = secondIsNear ? offset : { X: -offset.X, Y: -offset.Y };
  const hidden = towardNear.Y >= 0 ? (towardNear.X >= 0 ? 2 : 3) : (towardNear.X >= 0 ? 1 : 0);
  const result: InkStroke[] = [];

  const addEdge = (from: PointLike, to: PointLike, hiddenEdge: boolean): void => {
    if (hiddenEdge) {
      appendAll(result, dashedInk(a, from, to, DashLength, DashPeriod - DashLength));
    } else {
      result.push(strokeInk(a, [from, to]));
    }
  };

  for (let face = 0; face < 2; face++) {
    const far = secondIsNear ? face === 0 : face === 1;
    const shift: PointLike = face === 0 ? { X: 0, Y: 0 } : offset;
    for (let edge = 0; edge < 4; edge++) {
      const next = (edge + 1) % 4;
      addEdge(
        { X: corners[edge].X + shift.X, Y: corners[edge].Y + shift.Y },
        { X: corners[next].X + shift.X, Y: corners[next].Y + shift.Y },
        far && (edge === hidden || next === hidden)
      );
    }
  }
  for (let corner = 0; corner < 4; corner++) {
    addEdge(corners[corner], { X: corners[corner].X + offset.X, Y: corners[corner].Y + offset.Y }, corner === hidden);
  }

  for (let i = 0; i < result.length; i++) {
    result[i].IsRecognizedShape = true;
    result[i].complete();
  }
  return summarize(result);
}

export function generateHyperbolaBranches(
  centerX: number,
  centerY: number,
  k: number,
  endX: number,
  endY: number,
  withFoci: boolean,
  attrs: StrokeAttributesInput
): StrokeSummary[] {
  const a = toAttributes(attrs);
  const result: InkStroke[] = [];
  // The Windows editor stores single-precision parameters. Keep each subtraction and
  // product in the same precision, especially at the vertex where both terms cancel.
  const f = Math.fround;
  const center: PointLike = { X: f(centerX), Y: f(centerY) };
  const dx = f(f(endX) - center.X);
  const dy = f(f(endY) - center.Y);
  const slope = f(k);
  if (!Number.isFinite(dx) || !Number.isFinite(dy) || !Number.isFinite(slope) ||
    Math.abs(dx) < f(0.01) || Math.abs(dy) < f(0.01) || slope <= 0) {
    return summarize(result);
  }

  const fociOnX = Math.abs(f(dy / dx)) < slope;
  const kk = f(slope * slope);
  const xx = f(dx * dx);
  const yy = f(dy * dy);
  let aa = 0;
  let bb = 0;
  const arcs: PointLike[][] = [[], [], [], []];

  if (fociOnX) {
    aa = f(Math.sqrt(Math.abs(f(xx - f(yy / kk)))));
    bb = f(aa * slope);
    const steps = Math.max(0, Math.floor(f(Math.abs(dx) - aa) / 0.5));
    for (let j = 0; j <= steps; j++) {
      const i = f(aa + j * 0.5);
      const rY = f(Math.sqrt(Math.abs(f(f(f(kk * i) * i) - f(bb * bb)))));
      arcs[0].push({ X: center.X + i, Y: center.Y - rY });
      arcs[1].push({ X: center.X + i, Y: center.Y + rY });
      arcs[2].push({ X: center.X - i, Y: center.Y - rY });
      arcs[3].push({ X: center.X - i, Y: center.Y + rY });
    }
  } else {
    aa = f(Math.sqrt(Math.abs(f(yy - f(f(xx * slope) * slope)))));
    bb = f(aa / slope);
    const steps = Math.max(0, Math.floor(f(Math.abs(dy) - aa) / 0.5));
    for (let j = 0; j <= steps; j++) {
      const i = f(aa + j * 0.5);
      const rX = f(Math.sqrt(Math.abs(f(f(f(f(i * i) / slope) / slope) - f(bb * bb)))));
      arcs[0].push({ X: center.X - rX, Y: center.Y + i });
      arcs[1].push({ X: center.X + rX, Y: center.Y + i });
      arcs[2].push({ X: center.X - rX, Y: center.Y - i });
      arcs[3].push({ X: center.X + rX, Y: center.Y - i });
    }
  }

  for (let i = 0; i < arcs.length; i++) {
    if (arcs[i].length > 0) {
      result.push(strokeInk(a, arcs[i]));
    }
  }

  if (withFoci) {
    const c = f(Math.sqrt(f(f(aa * aa) + f(bb * bb))));
    if (fociOnX) {
      result.push(dotInk(a, { X: center.X + c, Y: center.Y }, 1));
      result.push(dotInk(a, { X: center.X - c, Y: center.Y }, 1));
    } else {
      result.push(dotInk(a, { X: center.X, Y: center.Y + c }, 1));
      result.push(dotInk(a, { X: center.X, Y: center.Y - c }, 1));
    }
  }

  for (let i = 0; i < result.length; i++) {
    result[i].IsRecognizedShape = true;
    result[i].complete();
  }
  return summarize(result);
}

function parallelLinesInk(attrs: StrokeAttributes, start: PointLike, end: PointLike): InkStroke[] {
  const result: InkStroke[] = [];
  const snapped = snapParallel(start, end);
  if (distance(start, snapped.end) <= 0) {
    return result;
  }
  const nX = snapped.sin;
  const nY = snapped.cos;
  const x = 25;
  const factors: number[] = [-3, -1, 1, 3];
  for (let i = 0; i < factors.length; i++) {
    const offset = x * factors[i];
    result.push(strokeInk(attrs, [
      { X: start.X + nX * offset, Y: start.Y + nY * offset },
      { X: snapped.end.X + nX * offset, Y: snapped.end.Y + nY * offset }
    ]));
  }
  return result;
}
