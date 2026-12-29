// @parity src/InkCanvas.Core/Ink/SmartScriptSession.cs
import { Point2 } from '../math/Matrix3x2';
import { InkStroke, Rect } from './InkStroke';
import { clampScript } from './SmartScriptGeometry';
import { scriptMedian } from './SmartScriptClusters';

class SpacedGlyph {
  readonly layer: number;
  readonly anchored: boolean;
  readonly strokes: number[] = [];
  bounds: Rect = Rect.empty();
  offset: Point2 = new Point2();

  constructor(layer: number, anchored: boolean) { this.layer = layer; this.anchored = anchored; }
}

class SpacedLine {
  readonly layer: number;
  readonly glyphs: SpacedGlyph[] = [];
  bounds: Rect = Rect.empty();

  constructor(layer: number) { this.layer = layer; }
}

function addGlyph(line: SpacedLine, glyph: SpacedGlyph): void {
  line.glyphs.push(glyph);
  line.bounds = line.bounds.union(glyph.bounds);
}

function isFlat(rect: Rect): boolean {
  return rect.height() < 0.35 * rect.width() && rect.width() >= 18;
}

function clusterConnectedGlyphs(strokes: InkStroke[], groups: number[], anchors?: Set<number>): SpacedGlyph[] {
  const known = new Map<number, SpacedGlyph>();
  for (let i = 0; i < strokes.length; i++) {
    const stroke = strokes[i];
    let glyph = known.get(groups[i]);
    if (glyph === undefined) {
      glyph = new SpacedGlyph(stroke.InkLayerIndex, anchors?.has(groups[i]) ?? false);
      known.set(groups[i], glyph);
    }
    glyph.strokes.push(i);
    glyph.bounds = glyph.bounds.union(stroke.bounds());
  }
  return Array.from(known.values());
}

function rows(glyphs: SpacedGlyph[]): SpacedLine[] {
  const heights = glyphs.filter((glyph: SpacedGlyph) => !isFlat(glyph.bounds) && glyph.bounds.height() > 2)
    .map((glyph: SpacedGlyph) => glyph.bounds.height()).sort((a: number, b: number) => a - b);
  const band = Math.max(12, scriptMedian(heights, 25) * 0.66);
  glyphs.sort((a: SpacedGlyph, b: SpacedGlyph) => a.layer - b.layer || Number(isFlat(a.bounds)) - Number(isFlat(b.bounds)) ||
    a.bounds.centerY() - b.bounds.centerY() || a.bounds.Left - b.bounds.Left);
  const lines: SpacedLine[] = [];
  for (const glyph of glyphs) {
    let best: SpacedLine | null = null;
    let distance = band;
    for (const line of lines) {
      if (line.layer !== glyph.layer) continue;
      const centerDistance = Math.abs(line.bounds.centerY() - glyph.bounds.centerY());
      const yGap = Math.max(0, glyph.bounds.Top - line.bounds.Bottom, line.bounds.Top - glyph.bounds.Bottom);
      if (centerDistance <= distance && yGap <= band * 0.18) {
        best = line;
        distance = centerDistance;
      }
    }
    if (best === null) {
      best = new SpacedLine(glyph.layer);
      lines.push(best);
    }
    addGlyph(best, glyph);
  }
  return lines;
}

function spaceCharacters(line: SpacedLine, multiplier: number, preserveClearance: boolean): void {
  const glyphs = line.glyphs;
  if (glyphs.length < 2) return;
  const anchors = glyphs.filter((glyph: SpacedGlyph): boolean => glyph.anchored);
  if (anchors.length > 1) return;
  glyphs.sort((a: SpacedGlyph, b: SpacedGlyph) => a.bounds.Left - b.bounds.Left);
  const heights = glyphs.filter((glyph: SpacedGlyph) => !isFlat(glyph.bounds)).map((glyph: SpacedGlyph) => glyph.bounds.height())
    .sort((a: number, b: number) => a - b);
  const cell = Math.max(12, scriptMedian(heights, Math.max(12, line.bounds.height())));
  const minGap = Math.max(2, cell * 0.09);
  let shift = 0;
  let positionedRight = glyphs[0].bounds.Right;
  let originalRight = positionedRight;
  for (let i = 1; i < glyphs.length; i++) {
    const previous = glyphs[i - 1].bounds;
    const glyph = glyphs[i];
    const raw = glyph.bounds.Left - previous.Right;
    const gapY = Math.max(0, glyph.bounds.Top - previous.Bottom, previous.Top - glyph.bounds.Bottom);
    const sameCellOverlap = raw < -Math.max(2, 0.22 * Math.min(previous.width(), glyph.bounds.width())) &&
      gapY <= cell * 0.16 && Math.abs(glyph.bounds.centerY() - previous.centerY()) <= cell * 0.64;
    if (raw > cell * 3.2) {
      // Large separation can be a separate column. Its first glyph stays anchored.
      shift = Math.max(0, positionedRight + minGap - glyph.bounds.Left);
    } else if (sameCellOverlap && !preserveClearance) {
      // An ambiguous horizontal overlap within a glyph cell should not open a character-wide gap.
      shift = Math.max(shift, positionedRight + Math.min(0, glyph.bounds.Left - originalRight) - glyph.bounds.Left);
    } else {
      const step = Math.max(raw, minGap);
      const gap = preserveClearance ? raw + (multiplier - 1) * step : step * multiplier;
      const clearance = preserveClearance ? Math.min(minGap, glyph.bounds.Left - originalRight) : minGap;
      shift += Math.max(preserveClearance ? Math.min(raw, minGap) : minGap, gap) - raw;
      shift = Math.max(shift, positionedRight + clearance - glyph.bounds.Left);
    }
    glyph.offset.X = shift;
    positionedRight = Math.max(positionedRight, glyph.bounds.Right + shift);
    originalRight = Math.max(originalRight, glyph.bounds.Right);
  }
  if (anchors.length === 1) {
    const dx = anchors[0].offset.X;
    for (const glyph of glyphs) glyph.offset.X -= dx;
  }
}

function spaceLines(lines: SpacedLine[], multiplier: number): void {
  lines.sort((a: SpacedLine, b: SpacedLine) => a.layer - b.layer || a.bounds.Top - b.bounds.Top);
  const paragraphs: SpacedLine[][] = [];
  for (const line of lines) {
    let candidate: SpacedLine[] | null = null;
    for (const group of paragraphs) {
      const previous = group[group.length - 1];
      const cell = Math.max(12, previous.bounds.height(), line.bounds.height());
      const vertical = line.bounds.centerY() - previous.bounds.centerY();
      if (previous.layer === line.layer && vertical > 0 && vertical <= cell * 3.5 &&
        line.bounds.Left <= previous.bounds.Right + cell && previous.bounds.Left <= line.bounds.Right + cell) candidate = group;
    }
    if (candidate === null) paragraphs.push([line]);
    else candidate.push(line);
  }
  const reset = Math.abs(multiplier - 1) < 0.005;
  for (const group of paragraphs) {
    if (group.length < 2) continue;
    const anchors = group.filter((line: SpacedLine): boolean => line.glyphs.some((glyph: SpacedGlyph): boolean => glyph.anchored));
    if (anchors.length > 1) continue;
    const heights = group.map((line: SpacedLine) => line.bounds.height()).sort((a: number, b: number) => a - b);
    const cell = Math.max(12, scriptMedian(heights, 25));
    const minGap = Math.max(2, cell * 0.12);
    let shift = 0;
    for (let i = 1; i < group.length; i++) {
      const line = group[i];
      const raw = line.bounds.Top - group[i - 1].bounds.Bottom;
      const gap = reset ? (raw + cell * 0.45) * 0.5 : Math.max(minGap, raw) * multiplier;
      shift += Math.max(minGap, gap) - raw;
      for (const glyph of line.glyphs) glyph.offset.Y = shift;
    }
    if (anchors.length === 1) {
      const dy = anchors[0].glyphs[0].offset.Y;
      for (const line of group) for (const glyph of line.glyphs) glyph.offset.Y -= dy;
    }
  }
}

export function connectedScriptSpacing(strokes: InkStroke[], groups: number[], characters?: number, lines?: number,
  preserveClearance: boolean = false, anchors?: Set<number>): Point2[] {
  const glyphs = clusterConnectedGlyphs(strokes, groups, anchors);
  const layout = rows(glyphs);
  if (characters !== undefined && Number.isFinite(characters)) {
    for (const line of layout) spaceCharacters(line, clampScript(characters, 0.6, 1.8), preserveClearance);
  }
  if (lines !== undefined && Number.isFinite(lines)) spaceLines(layout, clampScript(lines, 0.8, 2));
  const shifts: Point2[] = new Array<Point2>(strokes.length);
  for (const glyph of glyphs) {
    for (const index of glyph.strokes) shifts[index] = glyph.offset;
  }
  return shifts;
}
