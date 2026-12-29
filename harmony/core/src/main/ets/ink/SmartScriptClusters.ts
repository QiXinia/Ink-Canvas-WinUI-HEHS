// @parity src/InkCanvas.Core/Ink/SmartScriptEngine.cs
import { Matrix3x2, Point2, transformPointByMatrix } from '../math/Matrix3x2';
import { InkStroke, Rect } from './InkStroke';
import { scriptBounds, scriptDistanceSquared } from './SmartScriptGeometry';

export class ScriptStroke {
  readonly source: InkStroke;
  positions: Point2[];
  bounds: Rect;
  readonly micro: boolean;
  changed: boolean;

  constructor(source: InkStroke, positions: Point2[], micro: boolean, changed: boolean) {
    this.source = source;
    this.positions = positions;
    this.bounds = scriptBounds(positions, source.Attributes.BaseWidth);
    this.micro = micro;
    this.changed = changed;
  }
}

export enum ScriptAlphabet { Latin, Cjk, Punctuation }

export class ScriptGlyph {
  strokes: ScriptStroke[];
  bounds: Rect;
  baseline: number = 0;
  inkCenter: number = 0;
  axisRatio: number = 0;
  alphabet: ScriptAlphabet;
  hasBody: boolean;
  flat: boolean = false;
  narrowVertical: boolean = false;
  narrowStem: boolean = false;
  ascender: boolean = false;
  descender: boolean = false;

  constructor(stroke: ScriptStroke) {
    this.strokes = [stroke];
    this.bounds = stroke.bounds;
    this.hasBody = !stroke.micro;
    this.alphabet = this.hasBody ? ScriptAlphabet.Latin : ScriptAlphabet.Punctuation;
  }

  get cjk(): boolean {
    return this.alphabet === ScriptAlphabet.Cjk;
  }
}

export class ScriptLine {
  readonly strokes: ScriptStroke[];
  glyphs: ScriptGlyph[] = [];
  body: ScriptGlyph[] = [];
  layout: ScriptGlyph[] = [];
  bounds: Rect = Rect.empty();
  cell: number = 0;
  xHeight: number = 0;
  baseline: number = 0;
  hasCjk: boolean = false;
  cjk: boolean = false;

  constructor(stroke: ScriptStroke) {
    this.strokes = [stroke];
  }
}

export function scriptMedian(sorted: number[], fallback: number): number {
  return sorted.length > 0 ? sorted[Math.floor(sorted.length / 2)] : fallback;
}

function flatStroke(bounds: Rect): boolean {
  return bounds.height() < 0.35 * bounds.width();
}

function joinsBar(stem: ScriptStroke, bar: ScriptStroke): boolean {
  const stemBounds = stem.bounds;
  const barBounds = bar.bounds;
  const height = stemBounds.height();
  const width = barBounds.width();
  if (stem.micro || bar.micro || stemBounds.width() > 0.40 * height || !flatStroke(barBounds) ||
    width < 0.35 * height || width > 1.25 * height || stem.source.InkLayerIndex !== bar.source.InkLayerIndex ||
    stem.source.Attributes.effectiveColor().packedArgb() !== bar.source.Attributes.effectiveColor().packedArgb()) return false;
  const margin = (barBounds.height() + stem.source.Attributes.BaseWidth) * 0.5;
  const onBar = (point: Point2): boolean =>
    point.X >= barBounds.Left && point.X <= barBounds.Right && Math.abs(point.Y - barBounds.centerY()) <= margin;
  return onBar(stem.positions[0]) || onBar(stem.positions[stem.positions.length - 1]);
}

function meanStrokeCenter(line: ScriptLine): number {
  return line.strokes.reduce((sum: number, stroke: ScriptStroke) => sum + stroke.bounds.centerY(), 0) / line.strokes.length;
}

export function groupScriptLines(strokes: ScriptStroke[], optimizeCjk: boolean, canceled?: () => boolean): ScriptLine[] {
  const body = strokes.filter((stroke: ScriptStroke) => !stroke.micro && stroke.bounds.height() > 2);
  const nonFlat = body.filter((stroke: ScriptStroke) => !(optimizeCjk && flatStroke(stroke.bounds)));
  const heights = (nonFlat.length > 0 ? nonFlat : body).map((stroke: ScriptStroke) => stroke.bounds.height());
  heights.sort((a: number, b: number) => a - b);
  const medianHeight = scriptMedian(heights, 28);
  const band = Math.max(18, medianHeight * 0.72);
  const ordered = strokes.slice().sort((a: ScriptStroke, b: ScriptStroke) =>
    Number(flatStroke(a.bounds)) - Number(flatStroke(b.bounds)) ||
    a.bounds.centerY() - b.bounds.centerY() || a.bounds.Left - b.bounds.Left);
  const lines: ScriptLine[] = [];
  const centers: number[] = [];
  const count: number[] = [];
  for (let index = 0; index < ordered.length; index++) {
    if (index % 32 === 0 && canceled?.()) return [];
    const stroke = ordered[index];
    const center = stroke.bounds.centerY();
    let best = -1;
    let distance = band;
    for (let i = 0; i < lines.length; i++) {
      const delta = Math.abs(center - centers[i]);
      if (delta <= distance) {
        distance = delta;
        best = i;
      }
    }
    if (best < 0 && flatStroke(stroke.bounds)) {
      distance = medianHeight * 1.25;
      for (let i = 0; i < lines.length; i++) {
        const delta = Math.abs(center - centers[i]);
        if (delta >= distance || !lines[i].strokes.some((stem: ScriptStroke): boolean => joinsBar(stem, stroke))) continue;
        best = i;
        distance = delta;
      }
    }
    if (best < 0) {
      lines.push(new ScriptLine(stroke));
      centers.push(center);
      count.push(flatStroke(stroke.bounds) ? 0 : 1);
    } else {
      lines[best].strokes.push(stroke);
      if (!flatStroke(stroke.bounds)) {
        const next = count[best] + 1;
        centers[best] += (center - centers[best]) / next;
        count[best] = next;
      }
    }
  }
  for (const line of lines) line.strokes.sort((a: ScriptStroke, b: ScriptStroke) => a.bounds.Left - b.bounds.Left);
  lines.sort((a: ScriptLine, b: ScriptLine) => meanStrokeCenter(a) - meanStrokeCenter(b));
  return lines;
}

function axisRatio(strokes: ScriptStroke[]): number {
  let axial = 0;
  let total = 0;
  for (const stroke of strokes) {
    if (stroke.micro) continue;
    const points = stroke.positions;
    for (let i = 1; i < points.length; i++) {
      const dx = Math.abs(points[i].X - points[i - 1].X);
      const dy = Math.abs(points[i].Y - points[i - 1].Y);
      const length = Math.sqrt(dx * dx + dy * dy);
      if (length < 1) continue;
      const angle = Math.atan2(dy, dx);
      total += length;
      if (angle <= Math.PI / 12 || angle >= 5 * Math.PI / 12) axial += length;
    }
  }
  return total > 0 ? axial / total : 0;
}

function detectCjk(strokes: ScriptStroke[], cell: number): boolean {
  const body = strokes.filter((stroke: ScriptStroke) => !stroke.micro);
  if (body.length < 2) return false;
  let overlaps = 0;
  let neighbors = 0;
  for (let i = 0; i < body.length; i++) {
    const a = body[i].bounds;
    for (let j = i + 1; j < body.length; j++) {
      const b = body[j].bounds;
      if (b.Left > a.Right + cell * 0.25) break;
      neighbors++;
      if (Math.min(a.Right, b.Right) > Math.max(a.Left, b.Left)) overlaps++;
    }
  }
  const ratio = axisRatio(body);
  if ((neighbors > 0 && overlaps / neighbors >= 0.25) || ratio >= 0.72) return true;
  if (ratio < 0.55) return false;
  let start = 0;
  while (start < body.length) {
    let box = body[start].bounds;
    let end = start + 1;
    while (end < body.length && body[end].bounds.Left <= box.Right + cell * 0.12 &&
      Math.max(box.Right, body[end].bounds.Right) - box.Left <= cell * 1.25) {
      box = box.union(body[end].bounds);
      end++;
    }
    const aspect = box.width() / box.height();
    if (end - start >= 2 && box.height() > 4 && aspect >= 0.45 && aspect <= 1.85) return true;
    start = end;
  }
  return false;
}

function mayMergeRadicals(a: ScriptGlyph, b: ScriptGlyph, cell: number): boolean {
  const gap = b.bounds.Left - a.bounds.Right;
  const width = Math.max(a.bounds.Right, b.bounds.Right) - Math.min(a.bounds.Left, b.bounds.Left);
  if (gap >= 0.36 * cell || width > 1.28 * cell) return false;
  const aw = a.bounds.width();
  const bw = b.bounds.width();
  const bothWide = aw >= 0.58 * cell && bw >= 0.58 * cell;
  const thirdNarrow = a.strokes.length >= 2 && aw < 0.85 * cell && bw < 0.45 * cell && gap < 0.28 * cell;
  if (bothWide && !thirdNarrow) return false;
  if ((a.bounds.height() < 0.30 * cell && aw > 0.50 * cell) ||
    (b.bounds.height() < 0.30 * cell && bw > 0.50 * cell)) return false;
  if ((a.axisRatio < 0.68 && a.strokes.length < 2) || (b.axisRatio < 0.68 && b.strokes.length < 2)) return false;
  const overlap = Math.min(a.bounds.Bottom, b.bounds.Bottom) - Math.max(a.bounds.Top, b.bounds.Top);
  const minHeight = Math.min(a.bounds.height(), b.bounds.height());
  return (minHeight > 0 && overlap >= 0.35 * minHeight) || Math.abs(a.bounds.centerY() - b.bounds.centerY()) <= 0.35 * cell;
}

export function updateGlyphMetrics(glyph: ScriptGlyph): void {
  let bounds = Rect.empty();
  const ys: number[] = [];
  let weightedY = 0;
  let total = 0;
  for (const stroke of glyph.strokes) {
    bounds = bounds.union(stroke.bounds);
    if (stroke.micro && glyph.hasBody) continue;
    const points = stroke.positions;
    for (let i = 0; i < points.length; i++) {
      ys.push(points[i].Y);
      if (i === 0) continue;
      const length = Math.sqrt(scriptDistanceSquared(points[i - 1], points[i]));
      weightedY += (points[i - 1].Y + points[i].Y) * 0.5 * length;
      total += length;
    }
  }
  glyph.bounds = bounds;
  glyph.inkCenter = total > 1e-4 ? weightedY / total : bounds.centerY();
  ys.sort((a: number, b: number) => a - b);
  glyph.baseline = ys.length === 0 ? bounds.Bottom : ys[Math.floor((ys.length - 1) * 0.92)];
}

function classifyGlyphs(glyphs: ScriptGlyph[], cell: number, isCjk: boolean, optimizeCjk: boolean): void {
  for (const glyph of glyphs) {
    updateGlyphMetrics(glyph);
    const width = glyph.bounds.width();
    const height = glyph.bounds.height();
    glyph.flat = height < 0.45 * cell && width > 1.5 * height;
    glyph.narrowVertical = width < 0.30 * cell && height >= 0.65 * cell;
    if (!glyph.hasBody || !optimizeCjk) continue;
    glyph.axisRatio = axisRatio(glyph.strokes);
    const aspect = height > 4 ? width / height : 0;
    const cjk = (glyph.strokes.length >= 2 && (glyph.axisRatio >= 0.48 ||
      (aspect >= 0.52 && aspect <= 1.85 && glyph.axisRatio >= 0.35))) ||
      (glyph.axisRatio >= 0.65 && (width >= 0.42 * cell || glyph.flat)) || (isCjk && glyph.flat);
    glyph.alphabet = cjk ? ScriptAlphabet.Cjk : ScriptAlphabet.Latin;
  }
  if (!optimizeCjk) return;
  const body = glyphs.filter((glyph: ScriptGlyph) => glyph.hasBody);
  const scripts = body.map((glyph: ScriptGlyph) => glyph.alphabet);
  for (let i = 1; i < body.length - 1; i++) {
    const glyph = body[i];
    const gapL = glyph.bounds.Left - body[i - 1].bounds.Right;
    const gapR = body[i + 1].bounds.Left - glyph.bounds.Right;
    if (scripts[i - 1] === ScriptAlphabet.Cjk && scripts[i + 1] === ScriptAlphabet.Cjk && gapL < 0.65 * cell && gapR < 0.65 * cell) {
      glyph.alphabet = ScriptAlphabet.Cjk;
    } else if (scripts[i - 1] === ScriptAlphabet.Latin && scripts[i + 1] === ScriptAlphabet.Latin &&
      glyph.bounds.width() < 0.45 * cell && gapL < 0.48 * cell && gapR < 0.48 * cell) {
      glyph.alphabet = ScriptAlphabet.Latin;
    }
  }
}

function addToGlyph(glyph: ScriptGlyph, stroke: ScriptStroke): void {
  glyph.strokes.push(stroke);
  glyph.bounds = glyph.bounds.union(stroke.bounds);
}

function clusterGlyphs(strokes: ScriptStroke[], cell: number, isCjk: boolean, optimizeCjk: boolean,
  canceled?: () => boolean): ScriptGlyph[] {
  const glyphs: ScriptGlyph[] = [];
  const micros: ScriptStroke[] = [];
  for (let index = 0; index < strokes.length; index++) {
    if (index % 32 === 0 && canceled?.()) return [];
    const stroke = strokes[index];
    if (stroke.micro) {
      micros.push(stroke);
      continue;
    }
    let target = -1;
    const b = stroke.bounds;
    for (let i = glyphs.length - 1; i >= 0; i--) {
      const a = glyphs[i].bounds;
      const overlap = Math.min(b.Right, a.Right) - Math.max(b.Left, a.Left);
      const minWidth = Math.min(b.width(), a.width());
      const gap = b.Left - a.Right;
      const width = Math.max(a.Right, b.Right) - Math.min(a.Left, b.Left);
      const gapY = Math.max(0, b.Top - a.Bottom, a.Top - b.Bottom);
      if ((minWidth > 0 && overlap >= 0.25 * minWidth && gapY <= cell * 0.75) ||
        (gap <= cell * 0.08 && (!isCjk || (width <= cell * 1.15 && gapY <= cell * 0.65)))) {
        target = i;
        break;
      }
    }
    if (target < 0) {
      glyphs.push(new ScriptGlyph(stroke));
      continue;
    }
    const joined = glyphs[target];
    addToGlyph(joined, stroke);
    if (b.width() > 0.40 * b.height()) continue;
    for (let i = target - 1; i >= 0; i--) {
      const earlier = glyphs[i];
      if (earlier.bounds.Left < b.Left - 1.25 * b.height()) break;
      if (earlier.strokes.length !== 1 || !joinsBar(stroke, earlier.strokes[0])) continue;
      addToGlyph(joined, earlier.strokes[0]);
      glyphs.splice(i, 1);
    }
  }
  const bodyCount = glyphs.length;
  const mids = glyphs.map((glyph: ScriptGlyph) => glyph.bounds.centerY()).sort((a: number, b: number) => a - b);
  const lineMid = scriptMedian(mids, 0);
  for (const micro of micros) {
    let nearest = 0;
    let best = Infinity;
    const x = micro.bounds.centerX();
    for (let i = 0; i < bodyCount; i++) {
      const bounds = glyphs[i].bounds;
      const distance = Math.max(0, bounds.Left - x, x - bounds.Right);
      if (distance < best) {
        best = distance;
        nearest = i;
      }
    }
    if (best <= 0.14 * cell || (best <= 0.24 * cell && micro.bounds.centerY() < lineMid)) addToGlyph(glyphs[nearest], micro);
    else glyphs.push(new ScriptGlyph(micro));
  }
  glyphs.sort((a: ScriptGlyph, b: ScriptGlyph) => a.bounds.Left - b.bounds.Left);
  if (optimizeCjk) {
    for (const glyph of glyphs) if (glyph.hasBody) glyph.axisRatio = axisRatio(glyph.strokes);
    let i = 0;
    while (i + 1 < glyphs.length) {
      const a = glyphs[i];
      const b = glyphs[i + 1];
      if (!a.hasBody || !b.hasBody || !mayMergeRadicals(a, b, cell)) {
        i++;
        continue;
      }
      if (i + 2 < glyphs.length) {
        const c = glyphs[i + 2];
        const gapAB = b.bounds.Left - a.bounds.Right;
        const gapBC = c.bounds.Left - b.bounds.Right;
        const widthAB = Math.max(a.bounds.Right, b.bounds.Right) - Math.min(a.bounds.Left, b.bounds.Left);
        const widthBC = Math.max(b.bounds.Right, c.bounds.Right) - Math.min(b.bounds.Left, c.bounds.Left);
        if (c.hasBody && mayMergeRadicals(b, c, cell) && gapBC + 0.04 * cell < gapAB && widthBC <= widthAB + 0.12 * cell) {
          i++;
          continue;
        }
      }
      for (const stroke of b.strokes) addToGlyph(a, stroke);
      a.axisRatio = axisRatio(a.strokes);
      glyphs.splice(i + 1, 1);
    }
  }
  classifyGlyphs(glyphs, cell, isCjk, optimizeCjk);
  return glyphs;
}

export function updateScriptLineBounds(line: ScriptLine): void {
  let bounds = Rect.empty();
  for (const glyph of line.glyphs) bounds = bounds.union(glyph.bounds);
  line.bounds = bounds;
}

export function prepareScriptLine(line: ScriptLine, optimizeCjk: boolean, canceled?: () => boolean): void {
  const nonMicro = line.strokes.filter((stroke: ScriptStroke) => !stroke.micro && stroke.bounds.height() > 2);
  const nonFlat = nonMicro.filter((stroke: ScriptStroke) => !flatStroke(stroke.bounds));
  const heights = (nonFlat.length > 0 ? nonFlat : nonMicro).map((stroke: ScriptStroke) => stroke.bounds.height());
  heights.sort((a: number, b: number) => a - b);
  line.cell = Math.max(12, scriptMedian(heights, 28));
  line.cjk = optimizeCjk && detectCjk(line.strokes, line.cell);
  line.glyphs = clusterGlyphs(line.strokes, line.cell, line.cjk, optimizeCjk, canceled);
  line.body = line.glyphs.filter((glyph: ScriptGlyph) => glyph.hasBody);
  line.layout = line.glyphs.filter((glyph: ScriptGlyph) => glyph.hasBody || glyph.alphabet === ScriptAlphabet.Punctuation);
  const cjk = line.body.filter((glyph: ScriptGlyph) => glyph.cjk).length;
  line.hasCjk = cjk > 0;
  line.cjk = line.body.length > 0 && cjk * 2 >= line.body.length;
  updateScriptLineBounds(line);
}

export function scriptCjkCenter(glyph: ScriptGlyph): number {
  return glyph.bounds.centerY() * 0.60 + glyph.inkCenter * 0.40;
}

export function analyzeLatinZones(line: ScriptLine): void {
  const latin = line.body.filter((glyph: ScriptGlyph) => glyph.alphabet === ScriptAlphabet.Latin);
  if (latin.length === 0) {
    line.xHeight = Math.max(8, line.cell * 0.72);
    line.baseline = line.bounds.isEmpty() ? 0 : line.bounds.Bottom;
    return;
  }
  let heights = latin.filter((glyph: ScriptGlyph) => glyph.bounds.height() > 4 && glyph.bounds.width() >= 0.33 * glyph.bounds.height())
    .map((glyph: ScriptGlyph) => glyph.bounds.height());
  if (heights.length === 0) heights = latin.map((glyph: ScriptGlyph) => glyph.bounds.height()).filter((height: number) => height > 4);
  heights.sort((a: number, b: number) => a - b);
  const height = Math.max(8, heights.length >= 4 ? heights[Math.floor(heights.length * 0.40)] : scriptMedian(heights, line.cell * 0.72));
  line.xHeight = height;
  const allBases = latin.map((glyph: ScriptGlyph) => glyph.baseline).sort((a: number, b: number) => a - b);
  const medianBase = scriptMedian(allBases, 0);
  const bases = latin.filter((glyph: ScriptGlyph) => !isDescender(glyph, medianBase, height))
    .map((glyph: ScriptGlyph) => glyph.baseline).sort((a: number, b: number) => a - b);
  line.baseline = scriptMedian(bases, medianBase);
  for (const glyph of latin) {
    glyph.narrowStem = glyph.bounds.height() > 4 && glyph.bounds.width() < 0.33 * glyph.bounds.height();
    glyph.descender = isDescender(glyph, line.baseline, height);
    glyph.ascender = !glyph.descender && glyph.bounds.height() > 1.32 * height &&
      Math.abs(glyph.baseline - line.baseline) <= 0.35 * height;
  }
}

function isDescender(glyph: ScriptGlyph, baseline: number, height: number): boolean {
  return glyph.bounds.Bottom > baseline + 0.25 * height && glyph.bounds.height() > 1.15 * height &&
    glyph.bounds.Top >= baseline - 1.25 * height;
}

export function transformScriptStroke(stroke: ScriptStroke, matrix: Matrix3x2): void {
  stroke.positions = stroke.positions.map((p: Point2) => transformPointByMatrix(matrix, p.X, p.Y));
  stroke.bounds = scriptBounds(stroke.positions, stroke.source.Attributes.BaseWidth);
  stroke.changed = true;
}

export function transformScriptGlyph(glyph: ScriptGlyph, matrix: Matrix3x2): void {
  for (const stroke of glyph.strokes) transformScriptStroke(stroke, matrix);
  updateGlyphMetrics(glyph);
}
