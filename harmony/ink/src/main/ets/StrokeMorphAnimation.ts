// @parity src/InkCanvas.Ink/InkController.SmartScript.cs
// The cross-platform timing and retargeting fixture is shared/mobile/ink-morph.json.
import { InkPoint, InkStroke } from '@inkcanvas/core';

export const ONLINE_MORPH_MS: number = 190;
export const SELECTION_MORPH_MS: number = 220;
const MAX_MORPHS = 64;
const MAX_MORPH_POINTS = 4096;
const MAX_POINTS_PER_STROKE = 256;

export enum StrokeMorphStart { None, Started, Retargeted }

export function morphEase(progress: number): number {
  const rest = 1 - Math.min(1, Math.max(0, progress));
  return 1 - rest * rest * rest;
}

function interpolate(a: InkPoint, b: InkPoint, t: number, time: number): InkPoint {
  return new InkPoint(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t,
    a.Pressure + (b.Pressure - a.Pressure) * t, a.Width + (b.Width - a.Width) * t, time,
    a.TiltX + (b.TiltX - a.TiltX) * t, a.TiltY + (b.TiltY - a.TiltY) * t, a.HasPressure || b.HasPressure);
}

function resample(points: InkPoint[], count: number): InkPoint[] {
  if (points.length === count) return points;
  const distance: number[] = [0];
  for (let i = 1; i < points.length; i++) {
    distance.push(distance[i - 1] + Math.hypot(points[i].X - points[i - 1].X, points[i].Y - points[i - 1].Y));
  }
  const total = distance[distance.length - 1];
  if (points.length === 1 || count === 1 || total < 1e-4) return new Array<InkPoint>(count).fill(points[0]);
  const samples: InkPoint[] = [points[0]];
  let cursor = 0;
  for (let i = 1; i < count - 1; i++) {
    const pos = total * i / (count - 1);
    while (cursor < distance.length - 2 && distance[cursor + 1] < pos) cursor++;
    const span = distance[cursor + 1] - distance[cursor];
    const t = span > 1e-6 ? Math.min(1, Math.max(0, (pos - distance[cursor]) / span)) : 0;
    const a = points[cursor];
    const b = points[cursor + 1];
    samples.push(interpolate(a, b, t, a.TimeMs + (b.TimeMs - a.TimeMs) * t));
  }
  samples.push(points[points.length - 1]);
  return samples;
}

function visibleDelta(a: InkStroke, b: InkStroke): boolean {
  if (a.Count !== b.Count) return true;
  return a.Points.some((point: InkPoint, i: number): boolean => {
    const target = b.Points[i];
    const dx = target.X - point.X;
    const dy = target.Y - point.Y;
    return dx * dx + dy * dy > 0.16 || Math.abs(target.Width - point.Width) > 0.25;
  });
}

class StrokeMorphAnimation {
  readonly preview: InkStroke;
  readonly version: number;
  progress: number = 0;
  private from: InkPoint[];
  private target: InkPoint[];
  private start: number;
  private duration: number;

  constructor(source: InkStroke, target: InkStroke, start: number, duration: number) {
    this.version = target.GeometryVersion;
    this.start = start;
    this.duration = duration;
    this.from = resample(source.Points, target.Count).map((point: InkPoint): InkPoint => point.clone());
    this.target = target.Points.map((point: InkPoint): InkPoint => point.clone());
    this.preview = new InkStroke(target.Attributes.clone());
    this.preview.IsCompleted = true;
    this.preview.InkLayerIndex = target.InkLayerIndex;
    this.preview.LayerOrder = target.LayerOrder;
    this.preview.InkWash = target.InkWash;
    this.preview.InkWashSeed = target.InkWashSeed;
    this.update(start);
  }

  update(now: number): boolean {
    if (now >= this.start + this.duration) return false;
    const t = morphEase((now - this.start) / this.duration);
    if (t === this.progress && this.preview.Count > 0) return true;
    this.progress = t;
    this.preview.restorePoints(this.from.map((point: InkPoint, i: number): InkPoint =>
      interpolate(point, this.target[i], t, this.target[i].TimeMs)));
    return true;
  }
}

export class StrokeMorphs {
  private readonly entries = new Map<InkStroke, StrokeMorphAnimation>();

  get active(): boolean { return this.entries.size > 0; }

  clear(): void { this.entries.clear(); }

  retarget(updates: Map<InkStroke, InkStroke>, now: number, online: boolean): StrokeMorphStart {
    if (updates.size > MAX_MORPHS) {
      this.clear();
      return StrokeMorphStart.None;
    }
    let points = 0;
    let started = StrokeMorphStart.None;
    for (const stroke of this.entries.keys()) if (!updates.has(stroke)) points += stroke.Count;
    updates.forEach((target: InkStroke, previous: InkStroke): void => {
      const existing = this.entries.get(previous);
      const source = existing !== undefined && existing.version === previous.GeometryVersion ? existing.preview : previous;
      this.entries.delete(previous);
      if (source.Count === 0 || target.Count === 0 || Math.max(source.Count, target.Count) > MAX_POINTS_PER_STROKE ||
        this.entries.size >= MAX_MORPHS || points + target.Count > MAX_MORPH_POINTS || !visibleDelta(source, target)) return;
      this.entries.set(target, new StrokeMorphAnimation(source, target, now, online ? ONLINE_MORPH_MS : SELECTION_MORPH_MS));
      if (source !== previous) started = StrokeMorphStart.Retargeted;
      else if (started === StrokeMorphStart.None) started = StrokeMorphStart.Started;
      points += target.Count;
    });
    return started;
  }

  advance(now: number): boolean {
    let different = false;
    this.entries.forEach((morph: StrokeMorphAnimation, target: InkStroke): void => {
      const previous = morph.progress;
      if (morph.version !== target.GeometryVersion || !morph.update(now)) this.entries.delete(target);
      else if (morph.progress !== previous) different = true;
    });
    return different;
  }

  get(target: InkStroke): InkStroke | undefined { return this.entries.get(target)?.preview; }

  forEachPose(visit: (target: InkStroke, pose: InkStroke) => void): void {
    this.entries.forEach((morph: StrokeMorphAnimation, target: InkStroke): void => visit(target, morph.preview));
  }
}
