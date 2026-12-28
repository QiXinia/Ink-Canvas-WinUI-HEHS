// @parity src/InkCanvas.Core/Ink/StrokePathBuilder.cs
import { Point2 } from '../math/Matrix3x2';
import { InkPoint } from './InkPoint';

export enum StrokePathMode { Simple, Curved, Modeled }

const STEP_SECONDS: number = Math.fround(1 / 120);
const STOP_DISTANCE: number = 0.05;
const MAX_END_STEPS: number = 20;
const MAX_STEPS_PER_SAMPLE: number = 200;

type EmitSample = (sample: InkPoint) => void;

function lerp(a: number, b: number, weight: number): number {
  return a + (b - a) * weight;
}

function tangent(a: number, b: number, c: number, first: number, second: number): number {
  return (c - b) / second - (c - a) / (first + second) + (b - a) / first;
}

function limitHandle(x: number, y: number, limit: number): Point2 {
  const length = Math.sqrt(x * x + y * y);
  const scale = length > limit ? limit / length : 1;
  return new Point2(x * scale, y * scale);
}

function cubic(a: number, b: number, c: number, d: number, t: number): number {
  const u = 1 - t;
  return u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
}

function emitCurve(p0: Point2, p1: InkPoint, p2: InkPoint, p3: Point2, emit: EmitSample): void {
  const chord = Math.hypot(p2.X - p1.X, p2.Y - p1.Y);
  if (chord < 1e-4 || !Number.isFinite(chord)) {
    emit(p2);
    return;
  }
  const d01 = Math.sqrt(Math.max(1e-4, Math.hypot(p1.X - p0.X, p1.Y - p0.Y)));
  const d12 = Math.sqrt(Math.max(1e-4, chord));
  const d23 = Math.sqrt(Math.max(1e-4, Math.hypot(p3.X - p2.X, p3.Y - p2.Y)));
  const scale = d12 / 3;
  const limit = chord * 0.65;
  const first = limitHandle(tangent(p0.X, p1.X, p2.X, d01, d12) * scale,
    tangent(p0.Y, p1.Y, p2.Y, d01, d12) * scale, limit);
  const last = limitHandle(-tangent(p1.X, p2.X, p3.X, d12, d23) * scale,
    -tangent(p1.Y, p2.Y, p3.Y, d12, d23) * scale, limit);
  const cp1 = new Point2(p1.X + first.X, p1.Y + first.Y);
  const cp2 = new Point2(p2.X + last.X, p2.Y + last.Y);
  const bend = Math.hypot(cp1.X - lerp(p1.X, p2.X, 1 / 3), cp1.Y - lerp(p1.Y, p2.Y, 1 / 3)) +
    Math.hypot(cp2.X - lerp(p1.X, p2.X, 2 / 3), cp2.Y - lerp(p1.Y, p2.Y, 2 / 3));
  const steps = Math.min(10, Math.max(1, Math.ceil((chord + bend * 0.5) / 3)));
  for (let i = 1; i <= steps; i++) {
    const t = i / steps;
    emit(new InkPoint(cubic(p1.X, cp1.X, cp2.X, p2.X, t), cubic(p1.Y, cp1.Y, cp2.Y, p2.Y, t),
      lerp(p1.Pressure, p2.Pressure, t), 0, lerp(p1.TimeMs, p2.TimeMs, t),
      lerp(p1.TiltX, p2.TiltX, t), lerp(p1.TiltY, p2.TiltY, t), p1.HasPressure || p2.HasPressure));
  }
}

export class StrokePathBuilder {
  private readonly mode: StrokePathMode;
  private buffer: InkPoint[] = [];
  private modeled: InkPoint | null = null;
  private target: InkPoint | null = null;
  private velocityX: number = 0;
  private velocityY: number = 0;

  constructor(mode: StrokePathMode) { this.mode = mode; }

  add(sample: InkPoint, emit: EmitSample): void {
    if (this.mode === StrokePathMode.Curved) this.addCurved(sample, emit);
    else if (this.mode === StrokePathMode.Modeled) this.addModeled(sample, emit);
    else emit(sample);
  }

  flush(emit: EmitSample): void {
    if (this.mode === StrokePathMode.Curved) this.flushCurved(emit);
    else if (this.mode === StrokePathMode.Modeled) this.flushModeled(emit);
    this.buffer = [];
    this.modeled = null;
    this.target = null;
  }

  private addCurved(sample: InkPoint, emit: EmitSample): void {
    const buffer = this.buffer;
    const previous = buffer.length;
    if (previous === 0) {
      buffer.push(sample);
      emit(sample);
      return;
    }
    const last = buffer[previous - 1];
    if (Math.abs(sample.X - last.X) < 1e-4 && Math.abs(sample.Y - last.Y) < 1e-4 &&
      Math.abs(sample.Pressure - last.Pressure) < 0.03) return;
    buffer.push(sample);
    if (buffer.length === 3) {
      const first = buffer[0];
      emitCurve(new Point2(2 * first.X - buffer[1].X, 2 * first.Y - buffer[1].Y), first, buffer[1],
        new Point2(buffer[2].X, buffer[2].Y), emit);
    } else if (buffer.length >= 4) {
      emitCurve(new Point2(buffer[0].X, buffer[0].Y), buffer[1], buffer[2], new Point2(sample.X, sample.Y), emit);
      buffer.shift();
    }
  }

  private flushCurved(emit: EmitSample): void {
    const n = this.buffer.length;
    if (n === 2) emit(this.buffer[1]);
    else if (n >= 3) {
      const before = this.buffer[n - 3];
      const first = this.buffer[n - 2];
      const last = this.buffer[n - 1];
      emitCurve(new Point2(before.X, before.Y), first, last, new Point2(2 * last.X - first.X, 2 * last.Y - first.Y), emit);
    }
  }

  private resetModeled(sample: InkPoint, emit: EmitSample): void {
    this.modeled = sample.clone();
    this.target = sample;
    this.velocityX = 0;
    this.velocityY = 0;
    emit(sample);
  }

  private stepModeled(current: InkPoint, target: InkPoint, dt: number, alpha: number): void {
    this.velocityX += (2200 * (target.X - current.X) - 94 * this.velocityX) * dt;
    this.velocityY += (2200 * (target.Y - current.Y) - 94 * this.velocityY) * dt;
    current.X += this.velocityX * dt;
    current.Y += this.velocityY * dt;
    current.Pressure = lerp(current.Pressure, target.Pressure, alpha);
    current.TiltX = lerp(current.TiltX, target.TiltX, alpha);
    current.TiltY = lerp(current.TiltY, target.TiltY, alpha);
    current.HasPressure = current.HasPressure || target.HasPressure;
  }

  private addModeled(sample: InkPoint, emit: EmitSample): void {
    const current = this.modeled;
    const previous = this.target;
    if (current === null || previous === null) {
      this.resetModeled(sample, emit);
      return;
    }
    const oldTime = current.TimeMs;
    const elapsed = Math.fround(sample.TimeMs - oldTime);
    if (!Number.isFinite(elapsed) || elapsed < 0) return;
    const dx = sample.X - previous.X;
    const dy = sample.Y - previous.Y;
    if (elapsed === 0 && dx * dx + dy * dy < 1e-4) return;
    const seconds = Math.fround(elapsed / 1000);
    const count = seconds <= 0 ? 1 : Math.ceil(Math.fround(seconds / STEP_SECONDS));
    if (seconds > 0.5 || count > MAX_STEPS_PER_SAMPLE) {
      this.resetModeled(sample, emit);
      return;
    }
    const dt = seconds > 0 ? seconds / count : STEP_SECONDS;
    const alpha = 1 - Math.exp(-dt / 0.014);
    const target = new InkPoint();
    target.HasPressure = sample.HasPressure;
    for (let i = 1; i <= count; i++) {
      const frac = i / count;
      target.X = lerp(previous.X, sample.X, frac);
      target.Y = lerp(previous.Y, sample.Y, frac);
      target.Pressure = lerp(previous.Pressure, sample.Pressure, frac);
      target.TiltX = lerp(previous.TiltX, sample.TiltX, frac);
      target.TiltY = lerp(previous.TiltY, sample.TiltY, frac);
      current.TimeMs = lerp(oldTime, sample.TimeMs, frac);
      this.stepModeled(current, target, dt, alpha);
      emit(current.clone());
    }
    this.target = sample;
  }

  private flushModeled(emit: EmitSample): void {
    const current = this.modeled;
    const target = this.target;
    if (current === null || target === null) return;
    const alpha = 1 - Math.exp(-STEP_SECONDS / 0.014);
    for (let i = 0; i < MAX_END_STEPS; i++) {
      if (Math.hypot(current.X - target.X, current.Y - target.Y) <= STOP_DISTANCE) break;
      current.TimeMs += STEP_SECONDS * 1000;
      this.stepModeled(current, target, STEP_SECONDS, alpha);
      emit(current.clone());
    }
    const dx = current.X - target.X;
    const dy = current.Y - target.Y;
    if (dx * dx + dy * dy > 1e-4 || Math.abs(current.Pressure - target.Pressure) > 1e-3 ||
      Math.abs(current.TiltX - target.TiltX) > 1e-2 || Math.abs(current.TiltY - target.TiltY) > 1e-2) {
      emit(new InkPoint(target.X, target.Y, target.Pressure, 0, current.TimeMs, target.TiltX, target.TiltY, current.HasPressure));
    }
  }
}
