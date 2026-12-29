// @parity src/InkCanvas.Core/Selection/LassoGeometry.cs
// 闭合手绘多边形（视图 DIP 坐标），自交用 even/odd 填充；点/线段/笔画/元素框相交判定。
// 有效性：包围盒 ≥4×4 且三角形面积和 ≥16（排除单击与直线横扫，绝对面积同时接受 8 字环）。
import { Rect, InkStroke, SelectionFrameState } from '../ink/InkStroke';
import { StrokeAttributes } from '../ink/StrokeAttributes';
import { buildSegmentOutline } from '../ink/StrokeGeometry';
import { Matrix3x2, multiplyMatrix, transformPointByMatrix, invertMatrix, identityMatrix } from '../math/Matrix3x2';

export interface LassoPoint {
  X: number;
  Y: number;
}

function onSegment(px: number, py: number, ax: number, ay: number, bx: number, by: number): boolean {
  const cross = (bx - ax) * (py - ay) - (by - ay) * (px - ax);
  if (Math.abs(cross) > 1e-9) {
    return false;
  }
  return px >= Math.min(ax, bx) - 1e-9 && px <= Math.max(ax, bx) + 1e-9
    && py >= Math.min(ay, by) - 1e-9 && py <= Math.max(ay, by) + 1e-9;
}

function segmentsIntersect(
  ax: number, ay: number, bx: number, by: number,
  cx: number, cy: number, dx: number, dy: number
): boolean {
  const d1 = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
  const d2 = (bx - ax) * (dy - ay) - (by - ay) * (dx - ax);
  const d3 = (dx - cx) * (ay - cy) - (dy - cy) * (ax - cx);
  const d4 = (dx - cx) * (by - cy) - (dy - cy) * (bx - cx);
  return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0))
    && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
}

export class LassoGeometry {
  private readonly points: LassoPoint[];
  Bounds: Rect = Rect.empty();
  IsValid: boolean = false;

  constructor(points: LassoPoint[]) {
    const finite: LassoPoint[] = [];
    for (let i = 0; i < points.length; i++) {
      if (Number.isFinite(points[i].X) && Number.isFinite(points[i].Y)) {
        finite.push(points[i]);
      }
    }
    this.points = finite;
    if (this.points.length < 3) {
      return;
    }
    let left = Number.MAX_VALUE;
    let top = Number.MAX_VALUE;
    let right = -Number.MAX_VALUE;
    let bottom = -Number.MAX_VALUE;
    let area = 0;
    const first = this.points[0];
    for (let i = 0; i < this.points.length; i++) {
      const p = this.points[i];
      left = Math.min(left, p.X);
      top = Math.min(top, p.Y);
      right = Math.max(right, p.X);
      bottom = Math.max(bottom, p.Y);
      if (i > 0) {
        const next = this.points[(i + 1) % this.points.length];
        const cross = (p.X - first.X) * (next.Y - first.Y) - (p.Y - first.Y) * (next.X - first.X);
        area += Math.abs(cross);
      }
    }
    this.Bounds = new Rect(left, top, right, bottom);
    this.IsValid = this.Bounds.width() >= 4 && this.Bounds.height() >= 4 && area >= 16;
  }

  Contains(px: number, py: number): boolean {
    if (!this.IsValid || !this.Bounds.contains(px, py)) {
      return false;
    }
    let inside = false;
    for (let i = 0, j = this.points.length - 1; i < this.points.length; j = i++) {
      const a = this.points[j];
      const b = this.points[i];
      if (onSegment(px, py, a.X, a.Y, b.X, b.Y)) {
        return true;
      }
      if ((a.Y > py) !== (b.Y > py)
        && px < a.X + (py - a.Y) * (b.X - a.X) / (b.Y - a.Y)) {
        inside = !inside;
      }
    }
    return inside;
  }

  IntersectsSegment(ax: number, ay: number, bx: number, by: number): boolean {
    if (!this.IsValid) {
      return false;
    }
    const segmentBounds = new Rect(Math.min(ax, bx), Math.min(ay, by), Math.max(ax, bx), Math.max(ay, by));
    if (!this.Bounds.intersects(segmentBounds)) {
      return false;
    }
    if (this.Contains(ax, ay) || this.Contains(bx, by)) {
      return true;
    }
    for (let i = 0; i < this.points.length; i++) {
      const a = this.points[i];
      const b = this.points[(i + 1) % this.points.length];
      if (segmentsIntersect(ax, ay, bx, by, a.X, a.Y, b.X, b.Y)) {
        return true;
      }
    }
    return false;
  }

  IntersectsStroke(stroke: InkStroke, worldToView: Matrix3x2): boolean {
    if (!this.IsValid || stroke.Count === 0) {
      return false;
    }
    const strokeBounds = this.transformBounds(stroke.bounds(), worldToView);
    if (!this.Bounds.intersects(strokeBounds)) {
      return false;
    }
    const previous = transformPointByMatrix(worldToView, stroke.Points[0].X, stroke.Points[0].Y);
    if (this.Contains(previous.X, previous.Y)) {
      return true;
    }
    for (let i = 1; i < stroke.Count; i++) {
      const current = transformPointByMatrix(worldToView, stroke.Points[i].X, stroke.Points[i].Y);
      if (this.IntersectsSegment(previous.X, previous.Y, current.X, current.Y)) {
        return true;
      }
      previous.X = current.X;
      previous.Y = current.Y;
    }
    return false;
  }

  IntersectsFrame(frame: SelectionFrameState, worldToView: Matrix3x2): boolean {
    if (!this.IsValid || frame.Bounds.isEmpty()) {
      return false;
    }
    const combined = multiplyMatrix(frame.Transform, worldToView);
    const bounds = frame.Bounds;
    const corners: LassoPoint[] = [
      { X: bounds.Left, Y: bounds.Top },
      { X: bounds.Right, Y: bounds.Top },
      { X: bounds.Right, Y: bounds.Bottom },
      { X: bounds.Left, Y: bounds.Bottom }
    ];
    for (let i = 0; i < corners.length; i++) {
      const a = transformPointByMatrix(combined, corners[i].X, corners[i].Y);
      const b = transformPointByMatrix(combined, corners[(i + 1) % corners.length].X, corners[(i + 1) % corners.length].Y);
      if (this.IntersectsSegment(a.X, a.Y, b.X, b.Y)) {
        return true;
      }
    }
    // 套索可整个落在实心图片/视频矩形内部。
    if (this.points.length === 0) {
      return false;
    }
    const inverse = invertMatrix(combined);
    const local = transformPointByMatrix(inverse, this.points[0].X, this.points[0].Y);
    return bounds.contains(local.X, local.Y);
  }

  protected transformBounds(bounds: Rect, transform: Matrix3x2): Rect {
    const corners: LassoPoint[] = [
      { X: bounds.Left, Y: bounds.Top },
      { X: bounds.Right, Y: bounds.Top },
      { X: bounds.Right, Y: bounds.Bottom },
      { X: bounds.Left, Y: bounds.Bottom }
    ];
    let left = Number.MAX_VALUE;
    let top = Number.MAX_VALUE;
    let right = -Number.MAX_VALUE;
    let bottom = -Number.MAX_VALUE;
    for (let i = 0; i < corners.length; i++) {
      const p = transformPointByMatrix(transform, corners[i].X, corners[i].Y);
      left = Math.min(left, p.X);
      top = Math.min(top, p.Y);
      right = Math.max(right, p.X);
      bottom = Math.max(bottom, p.Y);
    }
    return new Rect(left, top, right, bottom);
  }
}

const REGION_EPSILON = 1e-7;
const MAX_REGION_EDGE_TESTS = 1_000_000;

// The cut parameters divide subject edges into intervals of constant region membership.
// Collinear overlap contributes both endpoints, including a zero-width touch.
function addEdgeCuts(cuts: number[], a: LassoPoint, b: LassoPoint, c: LassoPoint, d: LassoPoint): void {
  const x = b.X - a.X;
  const y = b.Y - a.Y;
  const u = d.X - c.X;
  const v = d.Y - c.Y;
  const q = c.X - a.X;
  const r = c.Y - a.Y;
  const cross = x * v - y * u;
  if (Math.abs(cross) > REGION_EPSILON) {
    const first = (q * v - r * u) / cross;
    const second = (q * y - r * x) / cross;
    if (first >= -REGION_EPSILON && first <= 1 + REGION_EPSILON &&
      second >= -REGION_EPSILON && second <= 1 + REGION_EPSILON) {
      cuts.push(Math.min(1, Math.max(0, first)));
    }
    return;
  }
  const length = x * x + y * y;
  if (length <= REGION_EPSILON * REGION_EPSILON || Math.abs(q * y - r * x) > REGION_EPSILON) return;
  const first = (q * x + r * y) / length;
  const second = first + (u * x + v * y) / length;
  const low = Math.max(0, Math.min(first, second));
  const high = Math.min(1, Math.max(first, second));
  if (low <= high) cuts.push(low, high);
}

function insideFill(paths: LassoPoint[][], x: number, y: number, countBoundary: boolean): boolean {
  let winding = 0;
  for (const path of paths) {
    for (let i = 0; i < path.length; i++) {
      const a = path[i];
      const b = path[(i + 1) % path.length];
      if (onSegment(x, y, a.X, a.Y, b.X, b.Y)) return countBoundary;
      const cross = (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);
      if (a.Y <= y && b.Y > y && cross > 0) winding++;
      if (a.Y > y && b.Y <= y && cross < 0) winding--;
    }
  }
  return winding !== 0;
}

/** Closed rectangle or even/odd lasso against visible-width ink and oriented object frames. */
export class SelectionRegion extends LassoGeometry {
  private readonly outline: LassoPoint[];
  private readonly rectangular: boolean;
  private edgeTests: number = 0;
  HasExceededBudget: boolean = false;

  constructor(outline: LassoPoint[], rectangular: boolean = false) {
    const finite = outline.filter((point: LassoPoint) => Number.isFinite(point.X) && Number.isFinite(point.Y));
    super(finite);
    this.outline = finite;
    this.rectangular = rectangular;
  }

  private spend(cost: number): boolean {
    this.edgeTests += cost;
    if (this.edgeTests > MAX_REGION_EDGE_TESTS) this.HasExceededBudget = true;
    return !this.HasExceededBudget;
  }

  private containsBounds(bounds: Rect): boolean {
    if (!this.Bounds.contains(bounds.Left, bounds.Top) ||
      !this.Bounds.contains(bounds.Right, bounds.Bottom)) return false;
    if (this.rectangular) return true;
    if (!this.spend(this.outline.length * 2)) return false;
    for (let i = 0; i < this.outline.length; i++) {
      const a = this.outline[i];
      const b = this.outline[(i + 1) % this.outline.length];
      if (Math.min(a.X, b.X) <= bounds.Right && Math.max(a.X, b.X) >= bounds.Left &&
        Math.min(a.Y, b.Y) <= bounds.Bottom && Math.max(a.Y, b.Y) >= bounds.Top) return false;
    }
    return this.Contains(bounds.centerX(), bounds.centerY());
  }

  MatchesStroke(stroke: InkStroke, view: Matrix3x2, full: boolean): boolean {
    if (!this.IsValid || stroke.Count === 0 || this.HasExceededBudget) return false;
    const bounds = this.transformBounds(stroke.bounds(), view);
    if (!this.Bounds.intersects(bounds)) return false;
    if (this.containsBounds(bounds)) return true;
    const contourLengths = stroke.ShapeSource?.FilledContourLengths;
    if (contourLengths !== undefined && contourLengths.length > 0) {
      const paths: LassoPoint[][] = [];
      let start = 0;
      for (const count of contourLengths) {
        if (!Number.isInteger(count) || count < 3 || start + count > stroke.Count) break;
        if (stroke.Count * this.outline.length * 3 > MAX_REGION_EDGE_TESTS - this.edgeTests) {
          this.HasExceededBudget = true;
          return false;
        }
        const path: LassoPoint[] = [];
        for (let i = start; i < start + count; i++) {
          const point = stroke.Points[i];
          path.push(transformPointByMatrix(view, point.X, point.Y));
        }
        paths.push(path);
        start += count;
      }
      if (start === stroke.Count && paths.length === contourLengths.length) {
        return this.matchesPaths(paths, full, stroke.Count);
      }
    }
    const nib = stroke.Attributes.nibTransform();
    const toNib = invertMatrix(nib);
    const toView = multiplyMatrix(nib, view);
    const scaleX = Math.hypot(toView.M11, toView.M21);
    const scaleY = Math.hypot(toView.M12, toView.M22);
    for (let i = 0; i < Math.max(1, stroke.Count - 1); i++) {
      const a = stroke.Points[i];
      const b = stroke.Points[Math.min(i + 1, stroke.Count - 1)];
      const r0 = Math.max(a.Width, 0.5) / 2;
      const r1 = Math.max(b.Width, 0.5) / 2;
      const screenA = transformPointByMatrix(view, a.X, a.Y);
      const screenB = transformPointByMatrix(view, b.X, b.Y);
      const segmentBounds = new Rect(
        Math.min(screenA.X - r0 * scaleX, screenB.X - r1 * scaleX),
        Math.min(screenA.Y - r0 * scaleY, screenB.Y - r1 * scaleY),
        Math.max(screenA.X + r0 * scaleX, screenB.X + r1 * scaleX),
        Math.max(screenA.Y + r0 * scaleY, screenB.Y + r1 * scaleY));
      if (!this.Bounds.intersects(segmentBounds)) {
        if (full) return false;
        continue;
      }
      if (this.rectangular && this.Bounds.contains(segmentBounds.Left, segmentBounds.Top) &&
        this.Bounds.contains(segmentBounds.Right, segmentBounds.Bottom)) {
        if (!full) return true;
        continue;
      }
      const localA = transformPointByMatrix(toNib, a.X, a.Y);
      const localB = transformPointByMatrix(toNib, b.X, b.Y);
      const flat = buildSegmentOutline(localA.X, localA.Y, r0, localB.X, localB.Y, r1);
      const path: LassoPoint[] = [];
      for (let j = 0; j + 1 < flat.length; j += 2) path.push(transformPointByMatrix(toView, flat[j], flat[j + 1]));
      const hit = this.matchesPaths([path], full, path.length);
      if (this.HasExceededBudget || !hit && full) return false;
      if (hit && !full) return true;
    }
    return full;
  }

  MatchesFrame(frame: SelectionFrameState, view: Matrix3x2, full: boolean): boolean {
    if (!this.IsValid || frame.Bounds.isEmpty() || this.HasExceededBudget) return false;
    const matrix = multiplyMatrix(frame.Transform, view);
    const box = frame.Bounds;
    const bounds = this.transformBounds(box, matrix);
    if (!this.Bounds.intersects(bounds)) return false;
    if (this.containsBounds(bounds)) return true;
    const path: LassoPoint[] = [
      transformPointByMatrix(matrix, box.Left, box.Top), transformPointByMatrix(matrix, box.Right, box.Top),
      transformPointByMatrix(matrix, box.Right, box.Bottom), transformPointByMatrix(matrix, box.Left, box.Bottom)
    ];
    return this.matchesPaths([path], full, 4);
  }

  private matchesPaths(paths: LassoPoint[][], full: boolean, points: number): boolean {
    const edgeCount = this.outline.length;
    if (!this.spend(points * edgeCount * 3)) return false;
    for (const path of paths) {
      for (let i = 0; i < path.length; i++) {
        const a = path[i];
        const b = path[(i + 1) % path.length];
        const inside = this.Contains(a.X, a.Y);
        if (inside !== full) return !full;
        if (this.rectangular && full) continue;
        const cuts: number[] = [];
        for (let e = 0; e < edgeCount; e++) {
          addEdgeCuts(cuts, a, b, this.outline[e], this.outline[(e + 1) % edgeCount]);
        }
        if (cuts.length === 0) continue;
        if (!full) return true;
        cuts.push(0, 1);
        cuts.sort((first: number, second: number) => first - second);
        for (let j = 1; j < cuts.length; j++) {
          if (cuts[j] - cuts[j - 1] <= REGION_EPSILON) continue;
          if (!this.spend(edgeCount)) return false;
          const t = (cuts[j] + cuts[j - 1]) / 2;
          if (!this.Contains(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t)) return false;
        }
      }
    }
    if (!full) {
      return this.outline.some((point: LassoPoint) => insideFill(paths, point.X, point.Y, true));
    }
    if (this.rectangular) return true;
    // A retraced bridge contributes no filled area. Probe both sides of an edge
    // that runs through the subject, so internal even/odd holes are excluded.
    for (let i = 0; i < edgeCount; i++) {
      const a = this.outline[i];
      const b = this.outline[(i + 1) % edgeCount];
      const dx = b.X - a.X;
      const dy = b.Y - a.Y;
      const length = Math.hypot(dx, dy);
      if (length <= REGION_EPSILON) continue;
      const cuts: number[] = [0, 1];
      for (const path of paths) {
        for (let j = 0; j < path.length; j++) addEdgeCuts(cuts, a, b, path[j], path[(j + 1) % path.length]);
      }
      cuts.sort((first: number, second: number) => first - second);
      for (let j = 1; j < cuts.length; j++) {
        const gap = cuts[j] - cuts[j - 1];
        if (gap <= REGION_EPSILON) continue;
        const t = (cuts[j] + cuts[j - 1]) / 2;
        const x = a.X + dx * t;
        const y = a.Y + dy * t;
        if (!this.spend(points + edgeCount * 2)) return false;
        if (!insideFill(paths, x, y, false)) continue;
        const offset = Math.min(0.0005, length * gap / 10) / length;
        if (!this.Contains(x - dy * offset, y + dx * offset) ||
          !this.Contains(x + dy * offset, y - dx * offset)) return false;
      }
    }
    return true;
  }
}

// ---- 确定性向量入口（视图=单位阵） --------------------------------------------

export function lassoValidProbe(points: number[][]): { Valid: boolean; Bounds: number[] } {
  const lasso = new LassoGeometry(toPoints(points));
  return { Valid: lasso.IsValid, Bounds: [lasso.Bounds.Left, lasso.Bounds.Top, lasso.Bounds.Right, lasso.Bounds.Bottom] };
}

export function lassoContainsProbe(points: number[][], tests: number[][]): boolean[] {
  const lasso = new LassoGeometry(toPoints(points));
  const results: boolean[] = [];
  for (let i = 0; i < tests.length; i++) {
    results.push(lasso.Contains(tests[i][0], tests[i][1]));
  }
  return results;
}

export function lassoSegmentProbe(points: number[][], segments: number[][]): boolean[] {
  const lasso = new LassoGeometry(toPoints(points));
  const results: boolean[] = [];
  for (let i = 0; i < segments.length; i++) {
    results.push(lasso.IntersectsSegment(segments[i][0], segments[i][1], segments[i][2], segments[i][3]));
  }
  return results;
}

export function lassoStrokeProbe(points: number[][], strokes: number[][]): boolean[] {
  const lasso = new LassoGeometry(toPoints(points));
  const results: boolean[] = [];
  for (let i = 0; i < strokes.length; i++) {
    const stroke = new InkStroke(new StrokeAttributes());
    const rows = strokes[i];
    for (let j = 0; j + 1 < rows.length; j += 2) {
      stroke.addPoint(rows[j], rows[j + 1]);
    }
    stroke.complete();
    results.push(lasso.IntersectsStroke(stroke, identityMatrix()));
  }
  return results;
}

function toPoints(rows: number[][]): LassoPoint[] {
  const points: LassoPoint[] = [];
  for (let i = 0; i < rows.length; i++) {
    points.push({ X: rows[i][0], Y: rows[i][1] });
  }
  return points;
}
