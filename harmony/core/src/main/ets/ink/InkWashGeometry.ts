// @parity src/InkCanvas.Core/Ink/CalligraphyBrushGeometry.cs
import type { InkPoint } from './InkPoint';
import type { InkStroke } from './InkStroke';
import { TaperKind } from './StrokeAttributes';
import type { InkWashOptions } from '../settings/AppSettings';

export const WASH_CHUNK = 24;
export const WASH_OPACITY: number[] = [184, 77, 199, 240];

export interface InkWashChunk {
  layers: number[][][];
  cutouts: number[][];
  bounds: number[];
}

export function washOptions(value: Object | null): InkWashOptions {
  const item = value as InkWashOptions | null;
  return {
    Dryness: item && Number.isFinite(item.Dryness) ? clamp(item.Dryness, 0, 1) : 0.42,
    Angle: item && Number.isFinite(item.Angle) ? clamp(item.Angle, -180, 180) : 44,
    Flatness: item && Number.isFinite(item.Flatness) ? clamp(item.Flatness, 0, 0.9) : 0.44
  };
}

export function usesInkWash(stroke: InkStroke): boolean {
  return stroke.Count > 1 && !stroke.IsRecognizedShape &&
    stroke.Attributes.effectiveTaper() === TaperKind.InkWash;
}

export function washKey(stroke: InkStroke): string {
  if (stroke.Attributes.effectiveTaper() !== TaperKind.InkWash) return '';
  const style = washOptions(stroke.InkWash);
  return style.Dryness + '|' + style.Angle + '|' + style.Flatness + '|' + stroke.InkWashSeed;
}

function clamp(value: number, low: number, high: number): number {
  return Math.min(high, Math.max(low, value));
}

function mix(a: number, b: number, t: number): number {
  return a + (b - a) * t;
}

function smooth(t: number): number {
  return t * t * (3 - 2 * t);
}

// Keep the single-precision phase of the Windows brush. A tiny difference before
// the fractional part would change the grain on every reload.
function hash(x: number, y: number = 1): number {
  const phase = Math.fround(Math.fround(Math.fround(x) * Math.fround(127.1)) +
    Math.fround(Math.fround(y) * Math.fround(311.7)));
  const n = Math.fround(Math.fround(Math.sin(phase)) * Math.fround(43758.5453));
  return n - Math.floor(n);
}

function noise(x: number, seed: number): number {
  const i = Math.floor(x);
  const shift = Math.fround(Math.fround(seed) * Math.fround(57.3));
  return mix(hash(i + shift), hash(i + 1 + shift), smooth(x - i));
}

function grainAt(x: number, y: number): number {
  const i = Math.floor(x);
  const j = Math.floor(y);
  const sx = smooth(x - i);
  return mix(mix(hash(i, j), hash(i + 1, j), sx), mix(hash(i, j + 1), hash(i + 1, j + 1), sx), smooth(y - j));
}

function makePaper(): Float32Array {
  const lut = new Float32Array(64 * 64);
  for (let y = 0; y < 64; y++) {
    for (let x = 0; x < 64; x++) {
      lut[y * 64 + x] = 0.62 * grainAt(x / 4, y / 4) + 0.38 * grainAt(x / 2, y / 2);
    }
  }
  return lut;
}

let paper: Float32Array | null = null;

class PaperRow {
  private top: number;
  private bottom: number;
  private blend: number;
  private lut: Float32Array;

  constructor(eta: number, seed: number) {
    if (paper === null) paper = makePaper();
    this.lut = paper;
    const y = (eta * 16 + seed) * 0.34;
    const j = Math.floor(y);
    this.top = (j & 63) * 64;
    this.bottom = ((j + 1) & 63) * 64;
    this.blend = y - j;
  }

  tooth(x: number): number {
    const i = Math.floor(x);
    const a = i & 63;
    const b = (i + 1) & 63;
    return mix(mix(this.lut[this.top + a], this.lut[this.top + b], x - i),
      mix(this.lut[this.bottom + a], this.lut[this.bottom + b], x - i), this.blend);
  }
}

interface SpinePoint {
  x: number;
  y: number;
  tx: number;
  ty: number;
  radius: number;
  speed: number;
  turn: number;
  arc: number;
  reserve: number;
  column: number;
}

function speedAt(points: InkPoint[], index: number): number {
  let total = 0;
  let weight = 0;
  for (let offset = 0; offset < 4 && index - offset > 0; offset++) {
    const a = points[index - offset - 1];
    const b = points[index - offset];
    const dt = Math.max(1, b.TimeMs - a.TimeMs);
    total += Math.min(1.5, Math.hypot(b.X - a.X, b.Y - a.Y) * 0.8 / dt) / (offset + 1);
    weight += 1 / (offset + 1);
  }
  return weight > 0 ? total / weight : 0.14;
}

function turnAt(points: InkPoint[], index: number): number {
  if (index <= 0 || index + 1 >= points.length) return 0;
  const x = points[index].X - points[index - 1].X;
  const y = points[index].Y - points[index - 1].Y;
  const dx = points[index + 1].X - points[index].X;
  const dy = points[index + 1].Y - points[index].Y;
  const length = Math.hypot(x, y) * Math.hypot(dx, dy);
  return length > 0.0001 ? clamp((x * dy - y * dx) * 1.6 / length, -0.42, 0.42) : 0;
}

// Retain arc lengths while appending live points. A replacement sample list
// starts a new cache, including after erasing, transforming and undoing.
export function extendWashArcs(points: InkPoint[], lengths: number[]): void {
  if (lengths.length === 0 && points.length) lengths.push(0);
  for (let i = lengths.length; i < points.length; i++) {
    lengths.push(lengths[i - 1] + Math.hypot(points[i].X - points[i - 1].X, points[i].Y - points[i - 1].Y));
  }
}

function spine(points: InkPoint[], arcs: number[], first: number, end: number,
  base: number, seed: number, nx: number, ny: number, flat: number): SpinePoint[] {
  const samples: SpinePoint[] = [];
  const length = arcs[arcs.length - 1];
  const entry = Math.min(26, base * 1.9);
  const exit = Math.min(length * 0.45, Math.max(24, base * 3.2));
  let lastSpeed = speedAt(points, first);
  let lastTurn = turnAt(points, first);
  for (let i = first; i < end; i++) {
    const a = points[Math.max(0, i - 1)];
    const b = points[i];
    const c = points[i + 1];
    const d = points[Math.min(points.length - 1, i + 2)];
    const v = speedAt(points, i + 1);
    const k = turnAt(points, i + 1);
    const distance = Math.hypot(b.X - c.X, b.Y - c.Y);
    const steps = clamp(Math.ceil(distance / 3), 1, 128);
    const x1 = c.X - a.X;
    const y1 = c.Y - a.Y;
    const x2 = 2 * a.X - 5 * b.X + 4 * c.X - d.X;
    const y2 = 2 * a.Y - 5 * b.Y + 4 * c.Y - d.Y;
    const x3 = -a.X + 3 * b.X - 3 * c.X + d.X;
    const y3 = -a.Y + 3 * b.Y - 3 * c.Y + d.Y;
    for (let j = i === first ? 0 : 1; j <= steps; j++) {
      const t = j / steps;
      const x = b.X + 0.5 * t * (x1 + t * (x2 + t * x3));
      const y = b.Y + 0.5 * t * (y1 + t * (y2 + t * y3));
      let dx = 0.5 * (x1 + t * (2 * x2 + 3 * t * x3));
      let dy = 0.5 * (y1 + t * (2 * y2 + 3 * t * y3));
      if (Math.hypot(dx, dy) <= 0.0001) {
        dx = distance > 0.0001 ? c.X - b.X : 1;
        dy = distance > 0.0001 ? c.Y - b.Y : 0;
      }
      const magnitude = Math.hypot(dx, dy);
      const tx = dx / magnitude;
      const ty = dy / magnitude;
      const turn = mix(lastTurn, k, t);
      const arc = arcs[i] + t * distance;
      const tiltX = mix(b.TiltX, c.TiltX, t);
      const tiltY = mix(b.TiltY, c.TiltY, t);
      const tilt = Math.hypot(tiltX, tiltY);
      const projected = tilt > 0.01 ? Math.abs(tiltY * tx - tiltX * ty) / Math.max(75, tilt) : 0;
      const oblique = Math.hypot(ny * tx - nx * ty, (1 - flat) * (nx * tx + ny * ty)) * (1 + 0.35 * projected);
      let envelope = arc < entry ? 0.56 + 0.44 * Math.sin(arc / Math.max(1, entry) * Math.PI / 2) : 1;
      if (length > 12 && length - arc < exit) {
        envelope *= Math.pow(Math.max(0.05, (length - arc) / Math.max(1, exit)), 0.68);
      }
      const breath = 1 + (noise(arc / base * 0.36, seed * 0.01 + 3) - 0.5) * 0.07;
      const radius = Math.max(0.025, mix(Math.max(b.Width, 0.05), Math.max(c.Width, 0.05), t) *
        0.5 * oblique * envelope * (1 + Math.min(0.15, Math.abs(turn) * 0.3)) * breath);
      samples.push({ x, y, tx, ty, turn, arc, radius, speed: mix(lastSpeed, v, t),
        reserve: 0.76 + 0.28 * Math.exp(-arc / (base * 46.67)), column: arc / base * 15 * 0.34 });
    }
    lastSpeed = v;
    lastTurn = k;
  }
  return samples;
}

interface RibbonPoint {
  x: number;
  y: number;
  tx: number;
  ty: number;
  width: number;
}

function atOffset(point: SpinePoint, offset: number, width: number): RibbonPoint {
  return { x: point.x - point.ty * offset, y: point.y + point.tx * offset, tx: point.tx, ty: point.ty, width };
}

// Join the two sides of each band into a single, consistently wound path. Only
// the ends of the original stroke get caps, never the seams of cached chunks.
function ribbon(points: RibbonPoint[], start: boolean, end: boolean, tipExtend: number, round: number,
  nx: number = 0, ny: number = 0): number[] {
  const n = points.length;
  const offset = start ? 1 : 0;
  const right = offset + n + (end ? 1 : 0);
  const path = new Array<number>((right + n) * 2);
  if (start) {
    const first = points[0];
    const dx = points[1].x - first.x;
    const dy = points[1].y - first.y;
    const r = Math.min(5, first.width * (0.5 + round * 0.55)) / Math.max(0.0001, Math.hypot(dx, dy));
    path[0] = first.x - dx * r;
    path[1] = first.y - dy * r;
  }
  for (let i = 0; i < n; i++) {
    const pt = points[i];
    let taper = 1;
    if (start && i === 0) taper *= round;
    else if (start && i === 1 && n >= 4) taper *= Math.min(1, round + 0.44);
    if (end && i === n - 1) taper *= 0.08;
    else if (end && i === n - 2 && n >= 4) taper *= 0.5;
    const w = Math.max(0.001, pt.width * taper);
    const slant = start && i < 3 ? (nx * pt.tx + ny * pt.ty) * w * 0.55 * (3 - i) / 3 : 0;
    const dx = -pt.ty * w + pt.tx * slant;
    const dy = pt.tx * w + pt.ty * slant;
    const a = 2 * (offset + i);
    const b = 2 * (right + n - 1 - i);
    path[a] = pt.x + dx;
    path[a + 1] = pt.y + dy;
    path[b] = pt.x - dx;
    path[b + 1] = pt.y - dy;
  }
  if (end) {
    const last = points[n - 1];
    const dx = last.x - points[n - 2].x;
    const dy = last.y - points[n - 2].y;
    const r = Math.min(9.5, last.width * 2.3 * tipExtend) / Math.max(0.0001, Math.hypot(dx, dy));
    path[2 * (offset + n)] = last.x + dx * r;
    path[2 * (offset + n) + 1] = last.y + dy * r;
  }
  let area = 0;
  for (let i = 0, j = path.length - 2; i < path.length; j = i, i += 2) {
    area += path[j] * path[i + 1] - path[i] * path[j + 1];
  }
  if (area < 0) {
    for (let i = 0, j = path.length - 2; i < j; i += 2, j -= 2) {
      const x = path[i];
      const y = path[i + 1];
      path[i] = path[j];
      path[i + 1] = path[j + 1];
      path[j] = x;
      path[j + 1] = y;
    }
  }
  return path;
}

const GREY: number[] = [-0.84, -0.50, -0.16, 0.18, 0.52, 0.86];
const FINGERS: number[][] = [
  [-0.68, 0.24, 0.92, 0.76], [-0.32, 0.34, 0.50, 0.98], [0.02, 0.38, 0.35, 1.15],
  [0.34, 0.32, 0.56, 0.90], [0.69, 0.22, 1.00, 0.66]
];

function addBand(path: SpinePoint[], layers: number[][][], index: number, grey: boolean,
  start: boolean, end: boolean, dry: number, base: number, seed: number): void {
  const track = grey ? seed * 0.059 + index * 23.1 : seed * 0.031 + index * 17.3;
  const core = !grey && index > 0 && index < 4;
  const eta = grey ? GREY[index] + (hash(track) - 0.5) * 0.12 :
    FINGERS[index][0] + (hash(track) - 0.5) * 0.09;
  const row = new PaperRow(eta, seed);
  const entry = Math.min(26, base * 1.9);
  const layer = layers[grey ? 1 : (core ? 3 : 2)];
  const segment: RibbonPoint[] = [];
  let cap = false;
  for (let i = 0; i < path.length; i++) {
    const p = path[i];
    const tooth = row.tooth(p.column);
    let touching: boolean;
    let spread: number;
    let width: number;
    if (grey) {
      touching = dry > 0 && (p.speed > 0.24 || dry > 0.25);
      spread = eta * 0.96 - p.turn * 0.16;
      width = 0.125 * (1.12 - 0.44 * Math.abs(eta)) * (0.55 + 0.65 * tooth) * dry;
    } else {
      const load = p.reserve - dry * FINGERS[index][2] * (0.34 + 0.50 * p.speed) + (tooth - 0.5) * 0.32;
      touching = core || p.arc < entry || load >= 0.46;
      spread = eta * (0.86 + 0.18 * (0.35 + 0.65 * p.speed)) - p.turn * 0.20;
      width = FINGERS[index][1] * Math.max(0.38, 1.04 - dry * 0.36 * p.speed + (tooth - 0.5) * 0.22);
    }
    if (touching) {
      if (segment.length === 0) cap = start && i === 0;
      segment.push(atOffset(p, p.radius * spread, p.radius * width));
    }
    if (!touching || i === path.length - 1) {
      const tip = end && touching;
      if (segment.length >= 2) {
        if (tip) {
          const last = segment[segment.length - 1];
          const ext = grey ? Math.min(22, base * 0.92 * (0.58 + 0.42 * hash(track + 11)) * (0.5 + 0.5 * p.speed)) :
            Math.min(20, base * 0.82 * FINGERS[index][3] * (0.45 + 0.55 * p.speed));
          if (ext > 2) segment.push({ x: last.x + p.tx * ext, y: last.y + p.ty * ext,
            tx: p.tx, ty: p.ty, width: grey ? 0.16 : 0.20 });
        }
        layer.push(ribbon(segment, cap, tip, grey ? 1.3 : 1.18, grey ? 0.28 : 0.48));
      }
      segment.length = 0;
    }
  }
}

function dryGaps(path: SpinePoint[], dry: number, base: number, seed: number): number[][] {
  const result: number[][] = [];
  if (dry <= 0.08) return result;
  const start = Math.min(26, base * 1.9) * 0.95;
  const count = Math.round(7 + dry * 8);
  for (let k = 0; k < count; k++) {
    const track = seed * 0.083 + k * 31.7;
    const eta = (k / (count - 1) * 2 - 1) * 0.88 + (hash(track) - 0.5) / count;
    const row = new PaperRow(eta, seed);
    const segment: RibbonPoint[] = [];
    for (let i = 0; i < path.length; i++) {
      const p = path[i];
      if (p.arc < start) continue;
      const tooth = row.tooth(p.column);
      const streak = noise(p.arc * 0.07, track + 19);
      const score = dry * (0.36 + 0.58 * p.speed + 0.24 * Math.abs(eta) + 0.18 * (1 - p.reserve)) +
        (0.5 - tooth) * 0.56 + (streak - 0.5) * 0.28;
      if (score > 0.48) {
        const width = Math.min(0.17, (0.045 + 0.10 * dry * (0.4 + 0.6 * p.speed)) * (0.6 + 0.7 * (1 - tooth)));
        segment.push(atOffset(p, p.radius * (eta * 0.92 - p.turn * 0.18), p.radius * width));
      }
      if (score <= 0.48 || i === path.length - 1) {
        if (segment.length >= 2) result.push(ribbon(segment, false, false, 1.35, 0.16));
        segment.length = 0;
      }
    }
  }
  return result;
}

export function buildWashChunk(stroke: InkStroke, points: InkPoint[], arcs: number[],
  first: number, end: number): InkWashChunk {
  const style = washOptions(stroke.InkWash);
  const dry = style.Dryness;
  const seed = Math.abs(Math.trunc(stroke.InkWashSeed || 0) % 10000) + 17;
  const base = Math.max(0.05, stroke.Attributes.BaseWidth) / 2;
  const nx = Math.cos(-style.Angle * Math.PI / 180);
  const ny = Math.sin(-style.Angle * Math.PI / 180);
  const path = spine(points, arcs, first, end, base, seed, nx, ny, style.Flatness);
  const wet = path.map((p: SpinePoint) =>
    atOffset(p, 0, p.radius * Math.max(0.58, 0.94 - dry * 0.26 * (0.4 + 0.6 * p.speed))));
  const cap = first === 0;
  const tip = end === points.length - 1;
  const layers: number[][][] = [[], [], [], []];
  layers[0].push(ribbon(wet, cap, tip, 0.95, 0.76, nx, ny));
  if (dry > 0) {
    for (let i = 0; i < GREY.length; i++) addBand(path, layers, i, true, cap, tip, dry, base, seed);
  }
  for (let i = 0; i < FINGERS.length; i++) addBand(path, layers, i, false, cap, tip, dry, base, seed);
  const bounds = [Infinity, Infinity, -Infinity, -Infinity];
  for (const layer of layers) {
    for (const path of layer) {
      for (let i = 0; i < path.length; i += 2) {
        bounds[0] = Math.min(bounds[0], path[i]);
        bounds[1] = Math.min(bounds[1], path[i + 1]);
        bounds[2] = Math.max(bounds[2], path[i]);
        bounds[3] = Math.max(bounds[3], path[i + 1]);
      }
    }
  }
  return { layers, bounds, cutouts: dryGaps(path, dry, base, seed) };
}
