// @parity src/InkCanvas.Core/Ink/SmartScriptEngine.cs
import { Point2 } from '../math/Matrix3x2';
import { InkPoint } from './InkPoint';
import { InkStroke } from './InkStroke';
import { PressureCurve } from './PressureCurve';
import { TaperKind } from './StrokeAttributes';
import { ScriptStroke, groupScriptLines, prepareScriptLine } from './SmartScriptClusters';
import { clampScript, refineScriptGeometry, scriptDistanceSquared, scriptSpeedWidthScale,
  scriptStyledWidthScales } from './SmartScriptGeometry';
import { adjustScriptCharacterSpacing, harmonizeScriptLine, spaceScriptLines } from './SmartScriptLayout';
import type { SmartScriptOptions } from './SmartScriptLayout';
import { SmartScriptStyle, scriptStyleProfile } from './SmartScriptStyle';
import type { SmartScriptStyleProfile } from './SmartScriptStyle';

export enum SmartScriptMode { Off, Subtle, Balanced, Strong }

export function smartScriptOptions(mode: SmartScriptMode, characterSpacing: number = 1, lineSpacing: number = 1,
  straightenStrokes: boolean = true, alignLines: boolean = true, optimizeCjk: boolean = true,
  style: SmartScriptStyle = SmartScriptStyle.Natural): SmartScriptOptions {
  const strength = mode === SmartScriptMode.Subtle ? 0.40 : mode === SmartScriptMode.Balanced ? 0.68 :
    mode === SmartScriptMode.Strong ? 0.90 : 0;
  const harmonize = mode === SmartScriptMode.Balanced || mode === SmartScriptMode.Strong;
  return {
    strength: strength,
    levelBaseline: strength > 0 && alignLines,
    harmonizeSlant: harmonize,
    harmonizeHeight: harmonize,
    harmonizeSpacing: harmonize,
    characterSpacing: Number.isFinite(characterSpacing) ? clampScript(characterSpacing, 0.6, 1.8) : 1,
    lineSpacing: Number.isFinite(lineSpacing) ? clampScript(lineSpacing, 0.8, 2) : 1,
    straightenStrokes: straightenStrokes,
    optimizeCjk: optimizeCjk,
    style: style
  };
}

enum Handwriting { Excluded, Micro, Body }

export function isRawSmartScriptInk(stroke: InkStroke): boolean {
  return stroke.Count > 0 && !stroke.IsRecognizedShape && stroke.ShapeSource === null && stroke.FileId === null &&
    !stroke.Attributes.IsHighlighter;
}

function handwriting(stroke: InkStroke): Handwriting {
  if (!isRawSmartScriptInk(stroke)) return Handwriting.Excluded;
  const bounds = stroke.bounds();
  if (bounds.isEmpty() || bounds.height() > 220) return Handwriting.Excluded;
  let arc = 0;
  const points = stroke.Points;
  for (let i = 1; i < points.length; i++) {
    const dx = points[i].X - points[i - 1].X;
    const dy = points[i].Y - points[i - 1].Y;
    arc += Math.sqrt(dx * dx + dy * dy);
  }
  const dx = points[0].X - points[points.length - 1].X;
  const dy = points[0].Y - points[points.length - 1].Y;
  const chord = Math.sqrt(dx * dx + dy * dy);
  if (chord > 180 && arc > 0 && chord / arc > 0.96) return Handwriting.Excluded;
  return points.length < 4 || arc < Math.max(8, stroke.Attributes.BaseWidth * 2.5) ? Handwriting.Micro : Handwriting.Body;
}

export function isHandwritingStroke(stroke: InkStroke): boolean {
  return handwriting(stroke) !== Handwriting.Excluded;
}

export function isHandwritingBody(stroke: InkStroke): boolean {
  return handwriting(stroke) === Handwriting.Body;
}

function hardwareWidths(source: InkStroke, strength: number): number[] {
  const points = source.Points;
  const last = points.length - 1;
  const blend = clampScript(0.38 * strength, 0, 0.45);
  const result: number[] = [points[0].Width];
  for (let i = 1; i < last; i++) {
    const width = points[i].Width;
    const gaussian = (points[Math.max(0, i - 2)].Width + 4 * points[i - 1].Width + 6 * width +
      4 * points[i + 1].Width + points[Math.min(last, i + 2)].Width) / 16;
    result.push(Math.max(0.25, width + (gaussian - width) * blend));
  }
  result.push(points[last].Width);
  return result;
}

function styledWidths(source: InkStroke, positions: Point2[], profile: SmartScriptStyleProfile,
  strength: number, hasPressure: boolean): number[] {
  const base = Math.max(0.5, source.Attributes.BaseWidth);
  if (profile.uniformPull > 0) {
    const pull = clampScript(profile.uniformPull * strength, 0, 0.90);
    return source.Points.map((point: InkPoint, index: number) => {
      const width = point.Width > 0.1 ? point.Width : base;
      const taper = index === 0 || index === source.Count - 1 ? 1 - 0.06 * strength : 1;
      return Math.max(0.25, clampScript((width + (base * 1.02 - width) * pull) * taper,
        base * profile.minScale, base * profile.maxScale));
    });
  }
  const scales = scriptStyledWidthScales(positions, base, strength, profile);
  if (scales === null) return source.Points.map((point: InkPoint) => Math.max(0.25, point.Width));
  const smoothed = hasPressure && source.Count >= 5 ? hardwareWidths(source, strength) : null;
  return source.Points.map((point: InkPoint, index: number) => {
    if (hasPressure) return Math.max(0.25, (smoothed?.[index] ?? point.Width) * (1 + (scales[index] - 1) * 0.48));
    const width = source.Attributes.TaperKind === TaperKind.None || point.Width <= 0.1 ? base :
      Math.max(base * 0.5, point.Width * 0.35 + base * 0.65);
    return Math.max(0.25, width * scales[index]);
  });
}

function rebuildStroke(work: ScriptStroke, strength: number, spacingOnly: boolean, profile: SmartScriptStyleProfile): InkStroke {
  const source = work.source;
  const result = new InkStroke(source.Attributes.clone());
  result.Id = source.Id;
  result.InkLayerIndex = source.InkLayerIndex;
  result.LayerOrder = source.LayerOrder;
  result.InkWash = source.InkWash;
  result.InkWashSeed = source.InkWashSeed;
  const points: InkPoint[] = [];
  const dynamicWidth = !spacingOnly && source.Attributes.PressureCurve !== PressureCurve.Const;
  const hasPressure = source.Points.some((point: InkPoint) => point.HasPressure);
  const styled = dynamicWidth && profile.customWidth && source.Count >= 3 ?
    styledWidths(source, work.positions, profile, strength, hasPressure) : null;
  const hardware = dynamicWidth && styled === null && hasPressure && source.Count >= 5 ? hardwareWidths(source, strength) : null;
  const scale = dynamicWidth && styled === null && !hasPressure && source.Attributes.TaperKind !== TaperKind.None && source.Count >= 4 ?
    scriptSpeedWidthScale(work.positions, source.Attributes.BaseWidth, strength) : null;
  for (let i = 0; i < source.Count; i++) {
    const original = source.Points[i];
    const p = work.positions[i];
    const width = styled?.[i] ?? hardware?.[i] ?? (scale !== null ? Math.max(0.25, original.Width * scale[i]) : original.Width);
    points.push(new InkPoint(p.X, p.Y, original.Pressure, width, original.TimeMs, original.TiltX, original.TiltY, original.HasPressure));
  }
  result.restorePoints(points);
  result.complete();
  return result;
}

function refine(strokes: InkStroke[], options: SmartScriptOptions,
  characterSpacing?: number, lineSpacing?: number, canceled?: () => boolean): InkStroke[] | null {
  const spacingOnly = characterSpacing !== undefined || lineSpacing !== undefined;
  if (strokes.length === 0 || (!spacingOnly && options.strength <= 0)) return null;
  const works: ScriptStroke[] = [];
  const indexed: number[] = [];
  const strength = clampScript(options.strength, 0, 1);
  const style = options.style ?? SmartScriptStyle.Natural;
  const profile = scriptStyleProfile(style);
  for (let index = 0; index < strokes.length; index++) {
    if (index % 32 === 0 && canceled?.()) return null;
    const stroke = strokes[index];
    const kind = handwriting(stroke);
    if (kind === Handwriting.Excluded) continue;
    const raw = stroke.Points.map((point: InkPoint) => new Point2(point.X, point.Y));
    const positions = spacingOnly || kind === Handwriting.Micro ? raw :
      refineScriptGeometry(raw, stroke.Attributes.BaseWidth, strength, options.straightenStrokes, options.optimizeCjk, canceled, style);
    const changed = positions !== raw && ((profile.customWidth && stroke.Attributes.PressureCurve !== PressureCurve.Const) ||
      raw.some((p: Point2, i: number) => scriptDistanceSquared(p, positions[i]) > 0.04));
    works.push(new ScriptStroke(stroke, positions, kind === Handwriting.Micro, changed));
    indexed.push(index);
  }
  const needsLayout = spacingOnly || options.levelBaseline || options.harmonizeSlant || options.harmonizeHeight ||
    options.harmonizeSpacing || profile.customWidth || Math.abs(options.characterSpacing - 1) > 0.01 || Math.abs(options.lineSpacing - 1) > 0.01;
  if (works.length >= 2 && needsLayout) {
    const lines = groupScriptLines(works, options.optimizeCjk, canceled);
    if (spacingOnly) {
      for (const line of lines) {
        if (canceled?.()) return null;
        prepareScriptLine(line, options.optimizeCjk, canceled);
        if (characterSpacing !== undefined && Number.isFinite(characterSpacing)) {
          adjustScriptCharacterSpacing(line, clampScript(characterSpacing, 0.6, 1.8));
        }
      }
      if (lineSpacing !== undefined && Number.isFinite(lineSpacing) && lines.length >= 2) {
        spaceScriptLines(lines, clampScript(lineSpacing, 0.8, 2), 0, false, true);
      }
    } else {
      for (const line of lines) {
        if (canceled?.()) return null;
        harmonizeScriptLine(line, options, canceled);
      }
      if (lines.length >= 2 && (options.levelBaseline || Math.abs(options.lineSpacing - 1) > 0.01)) {
        spaceScriptLines(lines, options.lineSpacing, strength, options.levelBaseline, false);
      }
    }
  }
  let output: InkStroke[] | null = null;
  for (let i = 0; i < works.length; i++) {
    if (i % 32 === 0 && canceled?.()) return null;
    const work = works[i];
    if (!work.changed) continue;
    output ??= strokes.slice();
    output[indexed[i]] = rebuildStroke(work, strength, spacingOnly, profile);
  }
  return output;
}

export function refineSmartScriptStrokes(strokes: InkStroke[], options: SmartScriptOptions, canceled?: () => boolean): InkStroke[] | null {
  return refine(strokes, options, undefined, undefined, canceled);
}

export function adjustSmartScriptSpacing(strokes: InkStroke[], characterSpacing?: number, lineSpacing?: number,
  optimizeCjk: boolean = true): InkStroke[] | null {
  return refine(strokes, smartScriptOptions(SmartScriptMode.Off, 1, 1, true, true, optimizeCjk), characterSpacing, lineSpacing);
}

function shifted(original: InkStroke, updated: InkStroke, threshold: number): boolean {
  for (let i = 0; i < original.Count; i++) {
    const dx = original.Points[i].X - updated.Points[i].X;
    const dy = original.Points[i].Y - updated.Points[i].Y;
    if (dx * dx + dy * dy > threshold) return true;
  }
  return false;
}

export function refineSmartScriptOnline(latest: InkStroke, recent: InkStroke[], options: SmartScriptOptions): Map<InkStroke, InkStroke> {
  const updates = new Map<InkStroke, InkStroke>();
  if (options.strength <= 0 || !isHandwritingStroke(latest)) return updates;
  const latestBounds = latest.bounds();
  const padY = Math.max(28, latestBounds.height() * 1.4);
  const gapX = Math.max(180, latestBounds.height() * 6);
  const color = latest.Attributes.effectiveColor().packedArgb();
  const scope: InkStroke[] = [];
  for (const candidate of recent) {
    if (candidate === latest || candidate.InkLayerIndex !== latest.InkLayerIndex ||
      candidate.Attributes.effectiveColor().packedArgb() !== color || !isHandwritingStroke(candidate)) continue;
    const box = candidate.bounds();
    const dx = Math.max(0, box.Left - latestBounds.Right, latestBounds.Left - box.Right);
    if (dx <= gapX && Math.abs(box.centerY() - latestBounds.centerY()) <= padY) scope.push(candidate);
  }
  scope.push(latest);
  const online: SmartScriptOptions = {
    strength: options.strength,
    levelBaseline: scope.length > 2 && options.levelBaseline,
    harmonizeSlant: scope.length > 2 && options.harmonizeSlant,
    harmonizeHeight: scope.length > 2 && options.harmonizeHeight,
    harmonizeSpacing: scope.length > 2 && options.harmonizeSpacing,
    characterSpacing: options.characterSpacing,
    lineSpacing: options.lineSpacing,
    straightenStrokes: options.straightenStrokes,
    optimizeCjk: options.optimizeCjk,
    style: options.style
  };
  const refined = refine(scope, online);
  if (refined === null) return updates;
  for (let i = 0; i < scope.length; i++) {
    if (scope[i] !== refined[i] && (scope[i] === latest || shifted(scope[i], refined[i], 0.36))) updates.set(scope[i], refined[i]);
  }
  return updates;
}
