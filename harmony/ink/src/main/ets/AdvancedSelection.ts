// @parity src/InkCanvas.Ink/InkController.AdvancedSelection.cs
import { Matrix3x2, Point2, Rect, createRotationMatrix, createScaleMatrix, createTranslationMatrix,
  identityMatrix, invertMatrix, multiplyMatrix, transformPointByMatrix } from '@inkcanvas/core';

export enum AdvancedSelectionMode { Rotate, PointReflection, AxisReflection }

export class AdvancedSelectionState {
  constructor(readonly Mode: AdvancedSelectionMode, readonly First: Point2 | null = null,
    readonly Second: Point2 | null = null, readonly Angle: number = 0) {}

  get IsReady(): boolean {
    if (this.First === null || !finite(this.First)) return false;
    if (this.Mode === AdvancedSelectionMode.Rotate) return Number.isFinite(this.Angle);
    if (this.Mode === AdvancedSelectionMode.PointReflection) return true;
    if (this.Mode !== AdvancedSelectionMode.AxisReflection || this.Second === null || !finite(this.Second)) return false;
    const span = distanceSquared(this.First, this.Second);
    return Number.isFinite(span) && span > 1e-12;
  }

  get CanApply(): boolean {
    return this.IsReady && (this.Mode !== AdvancedSelectionMode.Rotate || Math.abs(this.Angle) >= 0.001);
  }

  get Matrix(): Matrix3x2 {
    const center = this.First;
    if (center === null || !this.IsReady) return identityMatrix();
    let linear: Matrix3x2;
    if (this.Mode === AdvancedSelectionMode.Rotate) {
      linear = createRotationMatrix(this.Angle * Math.PI / 180);
    } else if (this.Mode === AdvancedSelectionMode.PointReflection) {
      linear = createScaleMatrix(-1, -1);
    } else {
      const second = this.Second as Point2;
      const dx = second.X - center.X, dy = second.Y - center.Y;
      const length = Math.hypot(dx, dy);
      const x = dx / length, y = dy / length;
      const diagonal = x * x - y * y;
      const off = 2 * x * y;
      linear = new Matrix3x2(diagonal, off, off, -diagonal, 0, 0);
    }
    return multiplyMatrix(multiplyMatrix(createTranslationMatrix(-center.X, -center.Y), linear),
      createTranslationMatrix(center.X, center.Y));
  }
}

enum ReferenceDrag { First, Second, MoveFirst, MoveSecond, NewAxis, MoveAxis, Angle }

class DragState {
  constructor(readonly id: number, readonly part: ReferenceDrag, readonly start: Point2,
    readonly before: AdvancedSelectionState) {}
}

function finite(point: Point2): boolean { return Number.isFinite(point.X) && Number.isFinite(point.Y); }

function distanceSquared(a: Point2, b: Point2): number {
  const dx = a.X - b.X, dy = a.Y - b.Y;
  return dx * dx + dy * dy;
}

function screenSegmentDistance(p: Point2, a: Point2, b: Point2): number {
  const dx = b.X - a.X, dy = b.Y - a.Y;
  const span = dx * dx + dy * dy;
  const t = span > 0 ? Math.max(0, Math.min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / span)) : 0;
  return Math.hypot(p.X - (a.X + t * dx), p.Y - (a.Y + t * dy));
}

function normalizedAngle(angle: number): number {
  const delta = angle % 360;
  return delta > 180 ? delta - 360 : delta < -180 ? delta + 360 : delta;
}

/** Pointer interaction mutates guides only. The caller owns the selected objects and history. */
export class AdvancedSelectionSession {
  State: AdvancedSelectionState;
  private drag: DragState | null = null;

  constructor(mode: AdvancedSelectionMode, readonly SourceBounds: Rect) {
    this.State = new AdvancedSelectionState(mode);
  }

  get IsDragging(): boolean { return this.drag !== null; }
  get CanApply(): boolean { return !this.IsDragging && this.State.CanApply; }

  useSelectionCenter(): boolean {
    if (this.IsDragging || this.State.Mode !== AdvancedSelectionMode.Rotate || this.SourceBounds.isEmpty()) return false;
    const center = new Point2(this.SourceBounds.centerX(), this.SourceBounds.centerY());
    this.State = new AdvancedSelectionState(this.State.Mode, center, null, this.State.Angle);
    return true;
  }

  setAngle(angle: number): boolean {
    if (this.IsDragging || this.State.Mode !== AdvancedSelectionMode.Rotate || !Number.isFinite(angle)) return false;
    const degrees = normalizedAngle(angle);
    if (degrees === this.State.Angle) return false;
    this.State = new AdvancedSelectionState(this.State.Mode, this.State.First, null, degrees);
    return true;
  }

  rotationHandle(view: Matrix3x2): Point2 | null {
    const state = this.State, center = state.First;
    const scale = Math.sqrt(Math.abs(view.M11 * view.M22 - view.M12 * view.M21));
    if (state.Mode !== AdvancedSelectionMode.Rotate || center === null || !Number.isFinite(scale) || scale < 0.0001) return null;
    let dx = this.SourceBounds.centerX() - center.X, dy = this.SourceBounds.centerY() - center.Y;
    if (Math.hypot(dx, dy) * scale < 24) {
      const inverse = invertMatrix(view);
      dx = -56 * inverse.M21;
      dy = -56 * inverse.M22;
    }
    const length = Math.hypot(dx, dy);
    if (length === 0 || !Number.isFinite(length)) return null;
    const extent = Math.max(48, Math.min(104, length * scale)) / (scale * length);
    return transformPointByMatrix(state.Matrix, center.X + extent * dx, center.Y + extent * dy);
  }

  begin(id: number, point: Point2, view: Matrix3x2): boolean {
    if (this.drag !== null || !finite(point)) return false;
    const before = this.State;
    const screen = transformPointByMatrix(view, point.X, point.Y);
    const first = before.First === null ? null : transformPointByMatrix(view, before.First.X, before.First.Y);
    const second = before.Second === null ? null : transformPointByMatrix(view, before.Second.X, before.Second.Y);
    const firstDistance = first === null ? Infinity : distanceSquared(first, screen);
    let part = ReferenceDrag.First;
    if (before.Mode === AdvancedSelectionMode.AxisReflection) {
      if (first !== null && second !== null) {
        const secondDistance = distanceSquared(second, screen);
        if (Math.min(firstDistance, secondDistance) <= 256) {
          part = firstDistance <= secondDistance ? ReferenceDrag.MoveFirst : ReferenceDrag.MoveSecond;
        } else {
          part = screenSegmentDistance(screen, first, second) <= 10 ? ReferenceDrag.MoveAxis : ReferenceDrag.NewAxis;
        }
      } else if (first !== null) {
        part = firstDistance <= 256 ? ReferenceDrag.MoveFirst : ReferenceDrag.Second;
      } else part = ReferenceDrag.NewAxis;
    } else {
      const handle = this.rotationHandle(view);
      const handleScreen = handle === null ? null : transformPointByMatrix(view, handle.X, handle.Y);
      if (handleScreen !== null && distanceSquared(handleScreen, screen) <= 256) part = ReferenceDrag.Angle;
      else if (firstDistance <= 256) part = ReferenceDrag.MoveFirst;
    }
    this.drag = new DragState(id, part, point, before);
    return this.move(id, point, view, false);
  }

  move(id: number, point: Point2, view: Matrix3x2, snap: boolean): boolean {
    const drag = this.drag;
    if (drag === null || drag.id !== id || !finite(point)) return false;
    const before = drag.before;
    let first = before.First, second = before.Second, angle = before.Angle;
    const dx = point.X - drag.start.X, dy = point.Y - drag.start.Y;
    switch (drag.part) {
      case ReferenceDrag.First: first = point; break;
      case ReferenceDrag.Second: second = point; break;
      case ReferenceDrag.MoveFirst:
        if (first !== null) first = new Point2(first.X + dx, first.Y + dy);
        break;
      case ReferenceDrag.MoveSecond:
        if (second !== null) second = new Point2(second.X + dx, second.Y + dy);
        break;
      case ReferenceDrag.NewAxis: first = drag.start; second = point; break;
      case ReferenceDrag.MoveAxis:
        if (first !== null && second !== null) {
          first = new Point2(first.X + dx, first.Y + dy);
          second = new Point2(second.X + dx, second.Y + dy);
        }
        break;
      case ReferenceDrag.Angle:
        if (first !== null && distanceSquared(first, point) > 0.0001 && distanceSquared(first, drag.start) > 0.0001) {
          const ax = drag.start.X - first.X, ay = drag.start.Y - first.Y;
          const bx = point.X - first.X, by = point.Y - first.Y;
          angle += Math.atan2(ax * by - ay * bx, ax * bx + ay * by) * 180 / Math.PI;
          angle = normalizedAngle(snap ? Math.round(angle / 15) * 15 : angle);
        }
        break;
    }
    if (before.Mode === AdvancedSelectionMode.AxisReflection && first !== null && second !== null) {
      const a = transformPointByMatrix(view, first.X, first.Y), b = transformPointByMatrix(view, second.X, second.Y);
      if (distanceSquared(a, b) < 64) {
        if (drag.part === ReferenceDrag.NewAxis) second = null;
        else { this.State = before; return true; }
      }
    }
    this.State = new AdvancedSelectionState(before.Mode, first, second, angle);
    return true;
  }

  finish(id: number, point: Point2, view: Matrix3x2, snap: boolean, canceled: boolean): boolean {
    const drag = this.drag;
    if (drag === null || drag.id !== id) return false;
    if (canceled) this.State = drag.before;
    else this.move(id, point, view, snap);
    this.drag = null;
    return true;
  }
}
