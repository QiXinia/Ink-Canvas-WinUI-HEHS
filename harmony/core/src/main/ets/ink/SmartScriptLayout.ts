// @parity src/InkCanvas.Core/Ink/SmartScriptEngine.cs
import { Matrix3x2, Point2, createRotationMatrix, createTranslationMatrix, multiplyMatrix } from '../math/Matrix3x2';
import { SmartScriptStyle, scriptStyleProfile } from './SmartScriptStyle';
import { clampScript, cumulativeScriptLengths } from './SmartScriptGeometry';
import type { SmartScriptStyleProfile } from './SmartScriptStyle';
import { ScriptAlphabet, ScriptGlyph, ScriptLine, analyzeLatinZones, prepareScriptLine, scriptCjkCenter,
  ScriptStroke, scriptMedian, transformScriptGlyph, transformScriptStroke, updateGlyphMetrics,
  updateScriptLineBounds } from './SmartScriptClusters';

export interface SmartScriptOptions {
  strength: number;
  levelBaseline: boolean;
  harmonizeSlant: boolean;
  harmonizeHeight: boolean;
  harmonizeSpacing: boolean;
  characterSpacing: number;
  lineSpacing: number;
  straightenStrokes: boolean;
  optimizeCjk: boolean;
  style?: SmartScriptStyle;
}

const MAX_BASELINE_ANGLE: number = Math.PI / 12;
const MAX_SLANT_ANGLE: number = 32 * Math.PI / 180;
const MAX_SLANT_CORRECTION: number = 12 * Math.PI / 180;

interface BaselineFit {
  slope: number;
  intercept: number;
}

function leastSquares(samples: Point2[]): BaselineFit | null {
  let sx = 0;
  let sy = 0;
  let sxx = 0;
  let sxy = 0;
  for (const point of samples) {
    sx += point.X;
    sy += point.Y;
    sxx += point.X * point.X;
    sxy += point.X * point.Y;
  }
  const n = samples.length;
  const denominator = n * sxx - sx * sx;
  if (Math.abs(denominator) < 1e-6) return null;
  const slope = (n * sxy - sx * sy) / denominator;
  const intercept = (sy - slope * sx) / n;
  return Number.isFinite(slope) && Number.isFinite(intercept) ? { slope, intercept } : null;
}

function trimmedFit(samples: Point2[]): BaselineFit | null {
  if (samples.length < 2) return null;
  const fit = leastSquares(samples);
  if (fit === null || samples.length < 5) return fit;
  const residual = (point: Point2): number => Math.abs(point.Y - (fit.slope * point.X + fit.intercept));
  const residuals = samples.map(residual).sort((a: number, b: number) => a - b);
  const cutoff = Math.max(4, residuals[Math.floor(residuals.length * 0.8)]);
  const inliers = samples.filter((point: Point2) => residual(point) <= cutoff);
  return inliers.length >= 2 ? leastSquares(inliers) : fit;
}

function levelLine(line: ScriptLine, strength: number): void {
  if (line.body.length < 3 && line.bounds.width() <= line.cell * 2.2) return;
  const samples = line.body.map((glyph: ScriptGlyph) => new Point2(glyph.bounds.centerX(),
    glyph.cjk && line.cjk ? scriptCjkCenter(glyph) : glyph.descender ? glyph.bounds.Top + line.xHeight : glyph.baseline));
  const fit = trimmedFit(samples);
  if (fit === null) return;
  const angle = Math.atan(fit.slope);
  if (Math.abs(angle) <= 0.008 || Math.abs(angle) > MAX_BASELINE_ANGLE) return;
  const rotation = createRotationMatrix(-angle * strength);
  const x = line.bounds.centerX();
  const y = line.bounds.centerY();
  rotation.M31 = x - x * rotation.M11 - y * rotation.M21;
  rotation.M32 = y - x * rotation.M12 - y * rotation.M22;
  for (const glyph of line.glyphs) transformScriptGlyph(glyph, rotation);
  updateScriptLineBounds(line);
  analyzeLatinZones(line);
}

interface WeightedAngle {
  angle: number;
  weight: number;
}

function weightedMedian(samples: WeightedAngle[]): number {
  samples.sort((a: WeightedAngle, b: WeightedAngle) => a.angle - b.angle);
  const total = samples.reduce((sum: number, item: WeightedAngle) => sum + item.weight, 0);
  let accumulated = 0;
  for (const sample of samples) {
    accumulated += sample.weight;
    if (accumulated >= total * 0.5) return sample.angle;
  }
  return samples[samples.length - 1].angle;
}

function clusterSlant(glyph: ScriptGlyph): WeightedAngle | null {
  const angles: WeightedAngle[] = [];
  let weight = 0;
  for (const stroke of glyph.strokes) {
    if (stroke.micro) continue;
    const points = stroke.positions;
    for (let i = 1; i < points.length; i++) {
      const dx = points[i].X - points[i - 1].X;
      const dy = points[i].Y - points[i - 1].Y;
      const length = Math.sqrt(dx * dx + dy * dy);
      if (length < 2) continue;
      const angle = Math.atan2(dy < 0 ? -dx : dx, Math.abs(dy));
      if (Math.abs(angle) <= MAX_SLANT_ANGLE) {
        angles.push({ angle: angle, weight: length });
        weight += length;
      }
    }
  }
  return weight < 6 ? null : { angle: weightedMedian(angles), weight: weight };
}

function harmonizeSlant(line: ScriptLine, strength: number, styleSlant: number | null): void {
  const measured: Map<ScriptGlyph, WeightedAngle> = new Map<ScriptGlyph, WeightedAngle>();
  const angles: WeightedAngle[] = [];
  for (const glyph of line.body) {
    if (glyph.alphabet !== ScriptAlphabet.Latin) continue;
    const slant = clusterSlant(glyph);
    if (slant !== null) {
      angles.push(slant);
      measured.set(glyph, slant);
    }
  }
  if (angles.length < 2) return;
  const global = weightedMedian(angles);
  const wordGap = Math.max(line.xHeight, line.cell * 0.7) * 0.55;
  let start = 0;
  while (start < line.body.length) {
    if (line.body[start].alphabet !== ScriptAlphabet.Latin) {
      start++;
      continue;
    }
    let end = start + 1;
    while (end < line.body.length && line.body[end].alphabet === ScriptAlphabet.Latin &&
      line.body[end].bounds.Left - line.body[end - 1].bounds.Right <= wordGap) end++;
    const word: WeightedAngle[] = [];
    for (let i = start; i < end; i++) {
      const slant = measured.get(line.body[i]);
      if (slant !== undefined) word.push(slant);
    }
    const wordSlant = word.length >= 2 ? weightedMedian(word) : global;
    const target = styleSlant === null ? wordSlant * 0.65 + global * 0.35 : styleSlant * 0.62 + wordSlant * 0.38;
    for (let i = start; i < end; i++) {
      const glyph = line.body[i];
      const slant = measured.get(glyph);
      if (slant === undefined) continue;
      const stem = glyph.narrowStem ? 0.5 : 1;
      const max = MAX_SLANT_CORRECTION * strength * stem;
      const delta = clampScript((target - slant.angle) * 0.65 * strength * stem, -max, max);
      if (Math.abs(delta) < 0.025) continue;
      const shear = -Math.tan(delta);
      transformScriptGlyph(glyph, new Matrix3x2(1, 0, shear, 1, -shear * glyph.baseline, 0));
    }
    start = end;
  }
}

function harmonizeVertical(line: ScriptLine, options: SmartScriptOptions, profile: SmartScriptStyleProfile): void {
  let anchors = line.body.filter((glyph: ScriptGlyph) => glyph.cjk && !glyph.flat).map(scriptCjkCenter);
  if (anchors.length === 0) anchors = line.body.filter((glyph: ScriptGlyph) => !glyph.flat)
    .map((glyph: ScriptGlyph) => line.cjk ? scriptCjkCenter(glyph) : glyph.baseline);
  if (anchors.length === 0) anchors = line.body.map((glyph: ScriptGlyph) => line.cjk ? scriptCjkCenter(glyph) : glyph.baseline);
  anchors.sort((a: number, b: number) => a - b);
  const cjkCenter = scriptMedian(anchors, 0);
  const latin = line.body.filter((glyph: ScriptGlyph) => glyph.alphabet === ScriptAlphabet.Latin);
  let latinBaseline = cjkCenter + 0.32 * line.cell;
  if (latin.length >= 2) {
    const bases = latin.filter((glyph: ScriptGlyph) => !glyph.descender).map((glyph: ScriptGlyph) => glyph.baseline);
    bases.sort((a: number, b: number) => a - b);
    latinBaseline = scriptMedian(bases, line.baseline);
    if (line.hasCjk) latinBaseline = clampScript(latinBaseline, cjkCenter + 0.18 * line.cell, cjkCenter + 0.48 * line.cell);
  } else if (latin.length === 1 && !line.hasCjk) {
    latinBaseline = latin[0].baseline;
  }
  for (const glyph of line.layout) {
    let scale = 1;
    let dy = 0;
    let pivotY = glyph.baseline;
    if (glyph.alphabet === ScriptAlphabet.Punctuation) {
      pivotY = glyph.bounds.Bottom;
      const target = line.cjk ? cjkCenter + 0.28 * line.cell : latinBaseline;
      const delta = target - pivotY;
      if (options.levelBaseline && Math.abs(delta) <= line.cell * 0.85 && (delta > 0.15 * line.cell || delta < -0.35 * line.cell)) {
        dy = delta * 0.55 * options.strength;
      }
    } else {
      const referenceHeight = glyph.cjk ? line.cell : line.xHeight;
      const size = glyph.bounds.height();
      const protectedHeight = glyph.cjk ? glyph.flat || glyph.narrowVertical : glyph.ascender || glyph.descender || glyph.narrowStem;
      const comparable = glyph.cjk ? line.body.length : latin.length;
      if (options.harmonizeHeight && !protectedHeight && comparable >= 3 && size > 4) {
        const ratio = size / referenceHeight;
        if (ratio < (glyph.cjk ? 0.75 : 0.72) || ratio > (glyph.cjk ? 1.25 : 1.30)) {
          const desired = clampScript(Math.pow(1 / ratio, profile.heightGain * options.strength), 0.82, 1.22);
          if (Math.abs(desired - 1) > 0.03) scale = desired;
        }
      }
      if (glyph.cjk) pivotY = scriptCjkCenter(glyph);
      const delta = glyph.cjk ? cjkCenter - pivotY : glyph.descender ? latinBaseline - line.xHeight - glyph.bounds.Top : latinBaseline - pivotY;
      if (options.levelBaseline && Math.abs(delta) > 0.5 && Math.abs(delta) <= line.cell * 0.65) {
        dy = delta * profile.baselineGain * options.strength;
      }
    }
    if (dy !== 0 || scale !== 1) {
      transformScriptGlyph(glyph, new Matrix3x2(scale, 0, 0, scale,
        glyph.bounds.centerX() * (1 - scale), pivotY * (1 - scale) + dy));
    }
  }
}

function strokeArc(stroke: ScriptStroke): number {
  const lengths = cumulativeScriptLengths(stroke.positions);
  return lengths[lengths.length - 1];
}

function balanceRadicals(glyph: ScriptGlyph, cell: number, scale: number): void {
  const middle = glyph.bounds.centerX();
  const left = glyph.strokes.filter((stroke: ScriptStroke) => stroke.bounds.centerX() < middle);
  const right = glyph.strokes.filter((stroke: ScriptStroke) => stroke.bounds.centerX() >= middle);
  if (left.length === 0 || right.length === 0 ||
    Math.max(...left.map((stroke: ScriptStroke) => stroke.bounds.Right)) >
    Math.min(...right.map((stroke: ScriptStroke) => stroke.bounds.Left)) + cell * 0.08) return;
  const leftY = (Math.min(...left.map((stroke: ScriptStroke) => stroke.bounds.Top)) +
    Math.max(...left.map((stroke: ScriptStroke) => stroke.bounds.Bottom))) * 0.5;
  const rightY = (Math.min(...right.map((stroke: ScriptStroke) => stroke.bounds.Top)) +
    Math.max(...right.map((stroke: ScriptStroke) => stroke.bounds.Bottom))) * 0.5;
  const shift = clampScript((rightY - leftY) * 0.5 * scale, -cell * 0.14, cell * 0.14);
  if (Math.abs(shift) < 0.4) return;
  const leftMatrix = createTranslationMatrix(0, shift);
  const rightMatrix = createTranslationMatrix(0, -shift);
  for (const stroke of left) transformScriptStroke(stroke, leftMatrix);
  for (const stroke of right) transformScriptStroke(stroke, rightMatrix);
  updateGlyphMetrics(glyph);
}

function beautifyStructure(glyph: ScriptGlyph, cell: number, options: SmartScriptOptions, profile: SmartScriptStyleProfile): void {
  if (!glyph.cjk || cell < 8) return;
  const strength = options.strength;
  if (profile.parallelAlign > 0 && options.straightenStrokes && !profile.roundCorners) {
    const maxTilt = 14 * Math.PI / 180;
    const maxRotate = 10 * Math.PI / 180;
    for (const stroke of glyph.strokes) {
      if (stroke.micro || stroke.positions.length < 2) continue;
      const a = stroke.positions[0];
      const b = stroke.positions[stroke.positions.length - 1];
      const dx = b.X - a.X;
      const dy = b.Y - a.Y;
      const chord = Math.sqrt(dx * dx + dy * dy);
      if (chord < cell * 0.22 || chord / strokeArc(stroke) < 0.90) continue;
      const angle = Math.atan2(dy, dx);
      let target: number;
      if (dx > 0 && Math.abs(angle) <= maxTilt) target = profile.horizontalLift;
      else if (Math.abs(Math.abs(angle) - Math.PI * 0.5) <= maxTilt) target = Math.sign(angle) * Math.PI * 0.5;
      else continue;
      const rotate = clampScript((target - angle) * profile.parallelAlign * strength, -maxRotate, maxRotate);
      if (Math.abs(rotate) >= 0.008) {
        const x = (a.X + b.X) * 0.5;
        const y = (a.Y + b.Y) * 0.5;
        transformScriptStroke(stroke, multiplyMatrix(multiplyMatrix(createTranslationMatrix(-x, -y),
          createRotationMatrix(rotate)), createTranslationMatrix(x, y)));
      }
    }
    updateGlyphMetrics(glyph);
  }
  if (profile.radicalBalance > 0 && glyph.strokes.length >= 2) balanceRadicals(glyph, cell, profile.radicalBalance * strength);
  if (profile.tightenCenter > 0 && glyph.strokes.length >= 3) {
    const x = glyph.bounds.centerX();
    const y = scriptCjkCenter(glyph);
    const pull = profile.tightenCenter * strength;
    for (const stroke of glyph.strokes) {
      if (stroke.micro || strokeArc(stroke) >= cell * 0.55) continue;
      const dx = (x - stroke.bounds.centerX()) * pull;
      const dy = (y - stroke.bounds.centerY()) * pull;
      if (dx * dx + dy * dy >= 0.09) transformScriptStroke(stroke, createTranslationMatrix(dx, dy));
    }
    updateGlyphMetrics(glyph);
  }
  const width = glyph.bounds.width();
  const height = glyph.bounds.height();
  if (profile.squareAspect <= 0 || glyph.flat || glyph.narrowVertical || width <= 4 || height <= 4) return;
  const aspect = width / height;
  if (aspect >= 0.72 && aspect <= 1.24) return;
  const ratio = Math.sqrt(clampScript(aspect, 0.82, 1.14) / aspect);
  const blend = profile.squareAspect * strength;
  const sx = 1 + (clampScript(ratio, 0.86, 1.16) - 1) * blend;
  const sy = 1 + (clampScript(1 / ratio, 0.86, 1.16) - 1) * blend;
  if (Math.abs(sx - 1) > 0.015 || Math.abs(sy - 1) > 0.015) {
    transformScriptGlyph(glyph, new Matrix3x2(sx, 0, 0, sy, glyph.bounds.centerX() * (1 - sx), scriptCjkCenter(glyph) * (1 - sy)));
  }
}

function accumulateEdge(glyph: ScriptGlyph, top: number, bandHeight: number, edge: number[], right: boolean): void {
  for (const stroke of glyph.strokes) {
    const points = stroke.positions;
    const halfWidth = Math.max(0.5, stroke.source.Attributes.BaseWidth * 0.5);
    for (let i = points.length === 1 ? 0 : 1; i < points.length; i++) {
      const a = points[Math.max(0, i - 1)];
      const b = points[i];
      const pad = points.length === 1 ? 0 : halfWidth;
      const low = clampScript(Math.floor((Math.min(a.Y, b.Y) - pad - top) / bandHeight), 0, edge.length - 1);
      const high = clampScript(Math.floor((Math.max(a.Y, b.Y) + pad - top) / bandHeight), 0, edge.length - 1);
      for (let band = low; band <= high; band++) {
        const dy = b.Y - a.Y;
        let x0 = a.X;
        let x1 = b.X;
        if (Math.abs(dy) >= 1e-4) {
          const lo = top + band * bandHeight - halfWidth;
          const hi = top + (band + 1) * bandHeight + halfWidth;
          x0 = a.X + (b.X - a.X) * clampScript((lo - a.Y) / dy, 0, 1);
          x1 = a.X + (b.X - a.X) * clampScript((hi - a.Y) / dy, 0, 1);
        }
        edge[band] = right ? Math.max(edge[band], Math.max(x0, x1) + halfWidth) : Math.min(edge[band], Math.min(x0, x1) - halfWidth);
      }
    }
  }
}

function opticalInset(a: ScriptGlyph, b: ScriptGlyph, reference: number, bothCjk: boolean): number {
  const bands = 12;
  const top = Math.min(a.bounds.Top, b.bounds.Top);
  const span = Math.max(a.bounds.Bottom, b.bounds.Bottom) - top;
  if (span < 1) return 0;
  const right = new Array<number>(bands).fill(-Infinity);
  const left = new Array<number>(bands).fill(Infinity);
  accumulateEdge(a, top, span / bands, right, true);
  accumulateEdge(b, top, span / bands, left, false);
  const limit = reference * 0.38;
  let depth = 0;
  let shared = 0;
  for (let i = 0; i < bands; i++) {
    if (!Number.isFinite(right[i]) || !Number.isFinite(left[i])) continue;
    depth += Math.min(Math.max(0, a.bounds.Right - right[i]) + Math.max(0, left[i] - b.bounds.Left), limit);
    shared++;
  }
  if (bothCjk) {
    const missing = Math.max(0, 0.72 * bands - shared);
    return (depth + missing * limit) / Math.max(1, shared + missing);
  }
  return shared > 0 ? depth / shared : 0;
}

interface ScriptGap {
  target: number;
  minimum: number;
}

function pairGap(a: ScriptGlyph, b: ScriptGlyph, original: number, ref: number, latin: number): ScriptGap {
  const bothCjk = a.cjk && b.cjk;
  const bothLatin = a.alphabet === ScriptAlphabet.Latin && b.alphabet === ScriptAlphabet.Latin;
  const minimum = Math.max(1.5, ref * (bothLatin ? 0.045 : 0.06));
  let target = minimum;
  if (b.alphabet === ScriptAlphabet.Punctuation) target = Math.max(minimum, ref * 0.08);
  else if (a.alphabet === ScriptAlphabet.Punctuation) target = Math.max(minimum * 2, ref * 0.26);
  else if (original > (bothLatin ? latin * 0.55 : ref * 0.85)) {
    target = bothLatin ? Math.max(ref * 0.30, latin * 0.52) : ref * 0.62;
  } else {
    const inset = opticalInset(a, b, ref, bothCjk);
    if (bothCjk) target = Math.max(minimum, ref * 0.08, ref * 0.24 - inset * 0.42);
    else if (a.cjk || b.cjk) target = Math.max(ref * 0.18, ref * 0.27 - inset * 0.18);
    else target = Math.max(minimum, latin * 0.15 - inset * 0.35);
  }
  return { target, minimum };
}

function spaceGlyphs(line: ScriptLine, multiplier: number, opticalWeight: number, adjustmentWeight: number,
  spacingOnly: boolean): void {
  if (line.layout.length < 2) return;
  line.layout.sort((a: ScriptGlyph, b: ScriptGlyph) => a.bounds.Left - b.bounds.Left);
  const cell = line.cell;
  const latin = Math.max(spacingOnly && line.xHeight <= 0 ? cell * 0.72 : line.xHeight, cell * 0.70);
  const lefts = line.layout.map((glyph: ScriptGlyph) => glyph.bounds.Left);
  const rights = line.layout.map((glyph: ScriptGlyph) => glyph.bounds.Right);
  const opticalBlend = Math.max(0, 1 - Math.abs(multiplier - 1) / 0.15);
  let shift = 0;
  for (let i = 1; i < line.layout.length; i++) {
    const raw = lefts[i] - rights[i - 1];
    if (raw > cell * 3.2) {
      shift = 0;
      continue;
    }
    let target: number;
    if (spacingOnly) {
      const base = Math.max(cell * 0.12, raw);
      target = base * multiplier;
      if (opticalBlend > 0) {
        const optical = pairGap(line.layout[i - 1], line.layout[i], raw, cell, latin);
        target += opticalBlend * clampScript(optical.target - base, -0.1 * base, 0.1 * base);
      }
      target = Math.max(1.5, target);
    } else {
      const gap = pairGap(line.layout[i - 1], line.layout[i], raw, cell, latin);
      const natural = raw + (gap.target - raw) * opticalWeight;
      target = natural + (multiplier - 1) * Math.max(natural, cell * 0.12) * adjustmentWeight;
      if (multiplier >= 0.95) target = Math.max(gap.minimum, target);
    }
    shift += target - raw;
    if (Math.abs(shift) >= 1e-7) transformScriptGlyph(line.layout[i], createTranslationMatrix(shift, 0));
  }
  updateScriptLineBounds(line);
}

export function harmonizeScriptLine(line: ScriptLine, options: SmartScriptOptions, canceled?: () => boolean): void {
  if (line.strokes.length < 2) return;
  prepareScriptLine(line, options.optimizeCjk, canceled);
  if (line.body.length === 0) return;
  if (line.cjk) {
    const heights = line.body.filter((glyph: ScriptGlyph) => !glyph.flat && !glyph.narrowVertical && glyph.bounds.height() > 4)
      .map((glyph: ScriptGlyph) => glyph.bounds.height()).sort((a: number, b: number) => a - b);
    if (heights.length > 0) {
      line.cell = Math.max(line.cell, scriptMedian(heights, 0));
      for (const glyph of line.body) {
        glyph.flat = glyph.bounds.height() < 0.45 * line.cell && glyph.bounds.width() > 1.5 * glyph.bounds.height();
        glyph.narrowVertical = glyph.bounds.width() < 0.30 * line.cell && glyph.bounds.height() >= 0.65 * line.cell;
      }
    }
  }
  const profile = scriptStyleProfile(options.style ?? SmartScriptStyle.Natural);
  if (profile.customWidth) {
    for (const glyph of line.body) beautifyStructure(glyph, line.cell, options, profile);
    updateScriptLineBounds(line);
  }
  analyzeLatinZones(line);
  if (options.levelBaseline) levelLine(line, options.strength);
  if (options.harmonizeSlant) harmonizeSlant(line, options.strength, profile.latinSlant);
  harmonizeVertical(line, options, profile);
  const spacing = clampScript(options.characterSpacing * profile.spacing, 0.6, 1.8);
  const explicit = Math.abs(spacing - 1) > 0.01;
  if (options.harmonizeSpacing || explicit) spaceGlyphs(line, spacing,
    options.harmonizeSpacing ? 0.60 * options.strength : 0, Math.max(0.82, options.strength), false);
  updateScriptLineBounds(line);
}

function paragraphs(lines: ScriptLine[]): ScriptLine[][] {
  const sorted = lines.filter((line: ScriptLine) => !line.bounds.isEmpty())
    .sort((a: ScriptLine, b: ScriptLine) => a.bounds.centerY() - b.bounds.centerY());
  const groups: ScriptLine[][] = [];
  for (const line of sorted) {
    let match: ScriptLine[] | null = null;
    for (const group of groups) {
      const previous = group[group.length - 1];
      const height = Math.max(line.cell, line.bounds.height(), previous.cell, previous.bounds.height());
      const dy = line.bounds.centerY() - previous.bounds.centerY();
      if (dy > 0 && dy <= height * 3.5 && line.bounds.Left <= previous.bounds.Right + height * 2 &&
        previous.bounds.Left <= line.bounds.Right + height * 2) match = group;
    }
    if (match === null) groups.push([line]);
    else match.push(line);
  }
  return groups;
}

function translateLine(line: ScriptLine, dx: number, dy: number): void {
  const matrix = createTranslationMatrix(dx, dy);
  for (const glyph of line.glyphs) transformScriptGlyph(glyph, matrix);
  updateScriptLineBounds(line);
}

export function spaceScriptLines(lines: ScriptLine[], multiplier: number, strength: number, level: boolean, spacingOnly: boolean): void {
  const explicit = Math.abs(multiplier - 1) > 0.01;
  for (const group of paragraphs(lines)) {
    if (group.length < 2) continue;
    const heights = group.map((line: ScriptLine) => Math.max(line.cell, line.bounds.height())).sort((a: number, b: number) => a - b);
    const height = scriptMedian(heights, 0);
    const natural: number[] = [];
    for (let i = 1; i < group.length; i++) {
      const pitch = group[i].bounds.centerY() - group[i - 1].bounds.centerY();
      if (pitch > (spacingOnly ? 0 : height * 0.5)) natural.push(pitch);
    }
    natural.sort((a: number, b: number) => a - b);
    const median = scriptMedian(natural, height * 1.45);
    let pitch = Math.max(height * 1.45, median) * multiplier;
    if (spacingOnly) pitch = Math.abs(multiplier - 1) < 0.005 ? height * 1.45 : Math.max(height * 1.05, median * multiplier);
    const anchor = group[0].bounds.centerY();
    const weight = spacingOnly ? 1 : explicit ? Math.max(0.85, strength) : 0.50 * strength;
    for (let i = 1; i < group.length; i++) {
      const dy = (anchor + i * pitch - group[i].bounds.centerY()) * weight;
      if (Math.abs(dy) >= 0.4) translateLine(group[i], 0, dy);
    }
    if (!level) continue;
    const lefts = group.map((line: ScriptLine) => line.bounds.Left).sort((a: number, b: number) => a - b);
    if (lefts[lefts.length - 1] - lefts[0] <= height * 0.85) {
      const target = scriptMedian(lefts, 0);
      for (const line of group) {
        const dx = (target - line.bounds.Left) * 0.50 * strength;
        if (Math.abs(dx) >= 0.4) translateLine(line, dx, 0);
      }
    }
  }
}

export function adjustScriptCharacterSpacing(line: ScriptLine, multiplier: number): void {
  spaceGlyphs(line, multiplier, 0, 1, true);
}
