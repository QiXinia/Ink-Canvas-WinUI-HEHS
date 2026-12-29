// @parity src/InkCanvas.Core/Ink/SmartScriptEngine.cs
import { Point2 } from '../math/Matrix3x2';
import { Rect } from './InkStroke';
import type { InkPoint } from './InkPoint';
import { SmartScriptStyle, scriptStyleProfile } from './SmartScriptStyle';
import type { SmartScriptStyleProfile } from './SmartScriptStyle';

const FILTER: number[] = [-2 / 21, 3 / 21, 6 / 21, 7 / 21, 6 / 21, 3 / 21, -2 / 21];
const AXIS_ANGLE: number = 12 * Math.PI / 180;

export function clampScript(value: number, min: number, max: number): number {
  return Math.min(max, Math.max(min, value));
}

function subtract(a: Point2, b: Point2): Point2 {
  return new Point2(a.X - b.X, a.Y - b.Y);
}

function dot(a: Point2, b: Point2): number {
  return a.X * b.X + a.Y * b.Y;
}

function length(vector: Point2): number {
  return Math.sqrt(dot(vector, vector));
}

export function scriptDistanceSquared(a: Point2, b: Point2): number {
  const dx = a.X - b.X;
  const dy = a.Y - b.Y;
  return dx * dx + dy * dy;
}

function inkVertexDistanceSquared(point: InkPoint, start: InkPoint, end: InkPoint): number {
  const dx = end.X - start.X;
  const dy = end.Y - start.Y;
  const len = dx * dx + dy * dy;
  const weight = len > 1e-8 ? clampScript(((point.X - start.X) * dx + (point.Y - start.Y) * dy) / len, 0, 1) : 0;
  const offX = point.X - start.X - weight * dx;
  const offY = point.Y - start.Y - weight * dy;
  return offX * offX + offY * offY;
}

function inkOrientation(a: InkPoint, b: InkPoint, c: InkPoint): number {
  return (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
}

export function scriptInkSegmentsTouch(a: InkPoint, b: InkPoint, c: InkPoint, d: InkPoint, radius: number): boolean {
  if (Math.max(a.X, b.X) + radius < Math.min(c.X, d.X) || Math.max(c.X, d.X) + radius < Math.min(a.X, b.X) ||
    Math.max(a.Y, b.Y) + radius < Math.min(c.Y, d.Y) || Math.max(c.Y, d.Y) + radius < Math.min(a.Y, b.Y)) return false;
  if (inkOrientation(a, b, c) * inkOrientation(a, b, d) < 0 && inkOrientation(c, d, a) * inkOrientation(c, d, b) < 0) return true;
  const squared = radius * radius;
  return inkVertexDistanceSquared(a, c, d) <= squared || inkVertexDistanceSquared(b, c, d) <= squared ||
    inkVertexDistanceSquared(c, a, b) <= squared || inkVertexDistanceSquared(d, a, b) <= squared;
}

function distance(a: Point2, b: Point2): number {
  return Math.sqrt(scriptDistanceSquared(a, b));
}

function interpolate(a: Point2, b: Point2, weight: number): Point2 {
  return new Point2(a.X + (b.X - a.X) * weight, a.Y + (b.Y - a.Y) * weight);
}

export function cumulativeScriptLengths(points: Point2[]): number[] {
  const lengths: number[] = new Array<number>(points.length).fill(0);
  for (let i = 1; i < points.length; i++) lengths[i] = lengths[i - 1] + distance(points[i - 1], points[i]);
  return lengths;
}

export function scriptBounds(points: Point2[], baseWidth: number): Rect {
  if (points.length === 0) return Rect.empty();
  let left = points[0].X;
  let right = left;
  let top = points[0].Y;
  let bottom = top;
  for (const point of points) {
    left = Math.min(left, point.X);
    right = Math.max(right, point.X);
    top = Math.min(top, point.Y);
    bottom = Math.max(bottom, point.Y);
  }
  const pad = Math.max(0.5, baseWidth * 0.5);
  return new Rect(left - pad, top - pad, right + pad, bottom + pad);
}

function sharp(incoming: Point2, outgoing: Point2, round: boolean): boolean {
  const legs = length(incoming) * length(outgoing);
  return legs >= 1e-6 && dot(incoming, outgoing) <= (round ? -0.71 : -0.35) * legs;
}

function fold(incoming: Point2, outgoing: Point2, minimum: number): boolean {
  const a = length(incoming);
  const b = length(outgoing);
  return a >= minimum && b >= minimum && dot(incoming, outgoing) <= 0.25 * a * b;
}

function cornerCosine(points: Point2[], index: number, span: number): number {
  const incoming = subtract(points[index], points[index - span]);
  const outgoing = subtract(points[index + span], points[index]);
  return dot(incoming, outgoing) / Math.max(1e-6, length(incoming) * length(outgoing));
}

function denoise(points: Point2[], baseWidth: number, optimizeCjk: boolean, round: boolean): Point2[] {
  const n = points.length;
  if (n < 5) return points.slice();
  const pinned: boolean[] = new Array<boolean>(n).fill(false);
  pinned[0] = true;
  pinned[n - 1] = true;
  const span = clampScript(Math.floor(n / 6), 2, 4);
  const minLeg = Math.max(6, baseWidth * 2.2);
  for (let i = span; i < n - span; i++) {
    const incoming = subtract(points[i], points[i - span]);
    const outgoing = subtract(points[i + span], points[i]);
    if (!sharp(incoming, outgoing, round) && !(optimizeCjk && fold(incoming, outgoing, minLeg))) continue;
    const angle = cornerCosine(points, i, span);
    if ((i === span || cornerCosine(points, i - 1, span) >= angle) &&
      (i === n - span - 1 || cornerCosine(points, i + 1, span) >= angle)) pinned[i] = true;
  }
  const result: Point2[] = [points[0]];
  let start = 0;
  for (let end = 1; end < n; end++) {
    if (!pinned[end]) continue;
    for (let i = start + 1; i < end; i++) {
      let x = 0;
      let y = 0;
      for (let k = -3; k <= 3; k++) {
        const p = points[clampScript(i + k, start, end)];
        x += p.X * FILTER[k + 3];
        y += p.Y * FILTER[k + 3];
      }
      result.push(new Point2(x, y));
    }
    result.push(points[end]);
    start = end;
  }
  return result;
}

function reduceCorners(points: Point2[], tolerance: number, canceled?: () => boolean): Point2[] {
  const last = points.length - 1;
  const keep: boolean[] = new Array<boolean>(points.length).fill(false);
  keep[0] = true;
  keep[last] = true;
  const stack: number[] = [0, last];
  while (stack.length > 0) {
    if (canceled?.()) return [];
    const end = stack.pop() as number;
    const start = stack.pop() as number;
    if (end <= start + 1) continue;
    const axis = subtract(points[end], points[start]);
    const axisSq = dot(axis, axis);
    let furthest = -1;
    let maxSq = tolerance * tolerance;
    for (let i = start + 1; i < end; i++) {
      const dx = points[i].X - points[start].X;
      const dy = points[i].Y - points[start].Y;
      const fraction = axisSq > 1e-6 ? clampScript((dx * axis.X + dy * axis.Y) / axisSq, 0, 1) : 0;
      const ox = dx - axis.X * fraction;
      const oy = dy - axis.Y * fraction;
      const squared = ox * ox + oy * oy;
      if (squared > maxSq) {
        furthest = i;
        maxSq = squared;
      }
    }
    if (furthest >= 0) {
      keep[furthest] = true;
      stack.push(start, furthest, furthest, end);
    }
  }
  return points.filter((_point: Point2, index: number) => keep[index]);
}

function straighten(piece: Point2[], baseWidth: number, strength: number, pin: boolean, horizontalLift: number): Point2[] | null {
  if (piece.length < 2) return null;
  const lengths = cumulativeScriptLengths(piece);
  const arc = lengths[lengths.length - 1];
  const first = piece[0];
  const last = piece[piece.length - 1];
  const chord = distance(first, last);
  if (arc < 1e-4 || chord < Math.max(10, baseWidth * 3) || chord / arc < 0.93) return null;
  const angle = Math.abs(Math.atan2(last.Y - first.Y, last.X - first.X));
  const horizontal = angle <= AXIS_ANGLE || angle >= Math.PI - AXIS_ANGLE;
  const vertical = Math.abs(angle - Math.PI * 0.5) <= AXIS_ANGLE;
  if (!horizontal && !vertical) return null;
  const align = pin ? 0 : 0.65 * strength;
  const midpoint = interpolate(first, last, 0.5);
  const lift = last.X >= first.X ? (last.X - first.X) * 0.5 * Math.tan(horizontalLift) : 0;
  const start = horizontal ? new Point2(first.X, first.Y + (midpoint.Y - lift - first.Y) * align) :
    new Point2(first.X + (midpoint.X - first.X) * align, first.Y);
  const end = horizontal ? new Point2(last.X, last.Y + (midpoint.Y + lift - last.Y) * align) :
    new Point2(last.X + (midpoint.X - last.X) * align, last.Y);
  const result: Point2[] = [start];
  for (let i = 1; i < piece.length - 1; i++) {
    const pointOnLine = interpolate(start, end, clampScript(lengths[i] / arc, 0, 1));
    result.push(interpolate(piece[i], pointOnLine, 0.72 * strength));
  }
  result.push(end);
  return result;
}

function chaikin(points: Point2[], closed: boolean, rounds: number): Point2[] {
  let curve = points;
  for (let round = 0; round < rounds && curve.length > 2; round++) {
    const edges = closed ? curve.length : curve.length - 1;
    const next: Point2[] = [];
    for (let i = 0; i < edges; i++) {
      const a = curve[i];
      const b = curve[(i + 1) % curve.length];
      next.push(interpolate(a, b, 0.25), interpolate(a, b, 0.75));
    }
    if (!closed) {
      next[0] = curve[0];
      next[next.length - 1] = curve[curve.length - 1];
    }
    curve = next;
  }
  return closed && curve.length > 0 ? curve.concat([curve[0]]) : curve;
}

function interval(a: Point2, b: Point2): number {
  return Math.sqrt(Math.max(1e-6, distance(a, b)));
}

function interpolateAt(a: Point2, b: Point2, start: number, end: number, value: number): Point2 {
  return end - start < 1e-6 ? a : interpolate(a, b, (value - start) / (end - start));
}

function catmullRom(points: Point2[]): Point2[] {
  if (points.length < 3) return points;
  const result: Point2[] = [points[0]];
  for (let i = 0; i < points.length - 1; i++) {
    const b = points[i];
    const c = points[i + 1];
    const a = i > 0 ? points[i - 1] : interpolate(b, c, -1);
    const d = i + 2 < points.length ? points[i + 2] : interpolate(c, b, -1);
    const t1 = interval(a, b);
    const t2 = t1 + interval(b, c);
    const t3 = t2 + interval(c, d);
    for (let sample = 1; sample <= 3; sample++) {
      const t = t1 + (t2 - t1) * sample / 3;
      const left = interpolateAt(a, b, 0, t1, t);
      const center = interpolateAt(b, c, t1, t2, t);
      const right = interpolateAt(c, d, t2, t3, t);
      result.push(interpolateAt(interpolateAt(left, center, 0, t2, t),
        interpolateAt(center, right, t1, t3, t), t1, t2, t));
    }
  }
  return result;
}

class ArcSampler {
  private cursor: number = 0;
  private points: Point2[];
  private lengths: number[];

  constructor(points: Point2[], lengths: number[]) {
    this.points = points;
    this.lengths = lengths;
  }

  at(position: number): Point2 {
    const last = this.points.length - 1;
    while (this.cursor < last - 1 && this.lengths[this.cursor + 1] < position) this.cursor++;
    const span = this.lengths[this.cursor + 1] - this.lengths[this.cursor];
    const fraction = span > 1e-6 ? clampScript((position - this.lengths[this.cursor]) / span, 0, 1) : 0;
    return interpolate(this.points[this.cursor], this.points[this.cursor + 1], fraction);
  }
}

function blendByArcLength(raw: Point2[], refined: Point2[], strength: number): Point2[] {
  const rawLengths = cumulativeScriptLengths(raw);
  const refinedLengths = cumulativeScriptLengths(refined);
  const rawTotal = rawLengths[rawLengths.length - 1];
  const refinedTotal = refinedLengths[refinedLengths.length - 1];
  if (rawTotal < 1e-4 || refinedTotal < 1e-4) return raw.slice();
  const sampler = new ArcSampler(refined, refinedLengths);
  const result: Point2[] = [raw[0]];
  for (let i = 1; i < raw.length - 1; i++) {
    result.push(interpolate(raw[i], sampler.at(rawLengths[i] / rawTotal * refinedTotal), strength));
  }
  result.push(raw[raw.length - 1]);
  return result;
}

export function refineScriptGeometry(raw: Point2[], baseWidth: number, strength: number,
  straightenStrokes: boolean = true, optimizeCjk: boolean = true, canceled?: () => boolean,
  style: SmartScriptStyle = SmartScriptStyle.Natural): Point2[] {
  if (raw.length < 4 || strength <= 0) return raw.slice();
  const profile = scriptStyleProfile(style);
  const round = profile.roundCorners;
  const keepFolds = optimizeCjk && !round;
  const allowStraightening = straightenStrokes && !round;
  const rounds = round ? 4 : 3;
  const filtered = denoise(raw, baseWidth, keepFolds, round);
  const unique: Point2[] = [filtered[0]];
  for (let i = 1; i < filtered.length; i++) {
    if (scriptDistanceSquared(filtered[i], unique[unique.length - 1]) > 1e-4) unique.push(filtered[i]);
  }
  if (unique.length < 3) return filtered;
  const bounds = scriptBounds(filtered, baseWidth);
  const tolerance = clampScript(Math.max(bounds.width(), bounds.height()) * 0.045, 0.8, 3.2);
  const corners = reduceCorners(unique, tolerance, canceled);
  if (corners.length === 0) return raw;
  if (corners.length < 3) {
    const line = corners.length === 2 && allowStraightening ?
      straighten(filtered, baseWidth, strength, false, profile.horizontalLift) : null;
    if (line === null) return blendByArcLength(raw, filtered, strength);
    // The original samples determine straightness. A single target segment keeps the aligned ends continuous.
    const blended = blendByArcLength(raw, [line[0], line[line.length - 1]], strength);
    blended[0] = interpolate(raw[0], line[0], strength);
    blended[blended.length - 1] = interpolate(raw[raw.length - 1], line[line.length - 1], strength);
    return blended;
  }
  const minLeg = Math.max(6, baseWidth * 2.2);
  const cuts: number[] = [0];
  const last = corners.length - 1;
  for (let i = 1; i < last; i++) {
    const a = subtract(corners[i], corners[i - 1]);
    const b = subtract(corners[i + 1], corners[i]);
    if (sharp(a, b, round) || (keepFolds && fold(a, b, minLeg))) cuts.push(i);
  }
  cuts.push(last);
  const closed = corners.length > 4 && cuts.length === 2 && distance(corners[last], corners[0]) < tolerance * 2.5 &&
    !sharp(subtract(corners[0], corners[last - 1]), subtract(corners[1], corners[0]), round);
  if (closed) return blendByArcLength(raw, catmullRom(chaikin(corners.slice(0, last), true, rounds)), strength);
  const smooth: Point2[] = [];
  for (let i = 0; i < cuts.length - 1; i++) {
    const piece = corners.slice(cuts[i], cuts[i + 1] + 1);
    const line = allowStraightening ? straighten(piece, baseWidth, strength, cuts.length > 2, profile.horizontalLift) : null;
    const segment = line ?? catmullRom(chaikin(piece, false, rounds));
    for (let p = i === 0 ? 0 : 1; p < segment.length; p++) smooth.push(segment[p]);
  }
  return blendByArcLength(raw, smooth, strength);
}

function smoothstep(value: number): number {
  const t = clampScript(value, 0, 1);
  return t * t * (3 - 2 * t);
}

export function scriptStyledWidthScales(points: Point2[], baseWidth: number, strength: number,
  profile: SmartScriptStyleProfile): number[] | null {
  const lengths = cumulativeScriptLengths(points);
  const total = lengths[lengths.length - 1];
  if (total <= baseWidth * 2) return null;
  const delta = subtract(points[points.length - 1], points[0]);
  const chord = length(delta);
  const angle = Math.atan2(delta.Y, delta.X) * 180 / Math.PI;
  const directional = total >= Math.max(8, baseWidth * 2.5) && chord >= 1e-3 && chord / total >= 0.8;
  const pie = directional && angle > 112 && angle < 158;
  const na = directional && angle > 22 && angle < 68;
  const reach = Math.min(baseWidth * 2.8, total * 0.24);
  const ramp = smoothstep((total / baseWidth - 2.5) / 4.5);
  const exitWindow = pie ? Math.max(reach, total * 0.38) : Math.max(1, 2.2 * reach);
  const behind = new ArcSampler(points, lengths);
  const ahead = new ArcSampler(points, lengths);
  const scales: number[] = [];
  for (let i = 0; i < points.length; i++) {
    const s = lengths[i];
    const a = behind.at(Math.max(0, s - reach));
    const b = ahead.at(Math.min(total, s + reach));
    const incoming = subtract(points[i], a);
    const outgoing = subtract(b, points[i]);
    const norm = length(incoming) * length(outgoing);
    const turn = norm > 1e-3 ? clampScript(1 - dot(incoming, outgoing) / norm, 0, 1) : 0;
    const direction = subtract(b, a);
    const span = length(direction);
    const dx = span > 1e-3 ? direction.X / span : 1;
    const dy = span > 1e-3 ? direction.Y / span : 0;
    const entry = smoothstep(s / Math.max(1, 1.5 * reach));
    const exit = smoothstep((total - s) / exitWindow);
    const speed = entry * exit * (1 - turn);
    const accentAt = (s / total - 0.72) / 0.16;
    const accent = na ? 0.16 * Math.exp(-accentAt * accentAt) : 0;
    const load = profile.entryWeight * (1 - entry) + profile.cornerWeight * turn + profile.midWeight * speed +
      profile.exitTaper * (1 - exit) + profile.verticalBoost * dy * dy + profile.horizontalSlim * dx * dx + accent;
    scales.push(clampScript(1 + strength * ramp * load, profile.minScale, profile.maxScale));
  }
  return scales;
}

export function scriptSpeedWidthScale(points: Point2[], baseWidth: number, strength: number): number[] | null {
  if (points.length < 3 || baseWidth <= 1.35) return null;
  const lengths = cumulativeScriptLengths(points);
  const total = lengths[lengths.length - 1];
  if (total <= baseWidth * 3) return null;
  const reach = Math.min(baseWidth * 2.8, total * 0.24);
  const ramp = smoothstep((total / Math.max(1, baseWidth) - 3) / 5);
  const behind = new ArcSampler(points, lengths);
  const ahead = new ArcSampler(points, lengths);
  const scale: number[] = [];
  for (let i = 0; i < points.length; i++) {
    const at = lengths[i];
    const a = subtract(points[i], behind.at(Math.max(0, at - reach)));
    const b = subtract(ahead.at(Math.min(total, at + reach)), points[i]);
    const norm = length(a) * length(b);
    const turn = norm > 1e-3 ? clampScript(1 - dot(a, b) / norm, 0, 1) : 0;
    const entry = smoothstep(at / (1.6 * reach));
    const exit = smoothstep((total - at) / (2 * reach));
    const speed = entry * exit * (1 - turn);
    const load = 0.07 * (1 - entry) + 0.10 * turn - 0.06 * speed - 0.24 * (1 - exit);
    scale.push(clampScript(1 + strength * ramp * load, 0.74, 1.18));
  }
  return scale;
}
