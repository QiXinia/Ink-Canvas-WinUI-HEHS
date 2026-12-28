// @parity src/InkCanvas.Core/Shapes/SolidShapes.cs
import { ShapeKind, point, ellipseArc } from './ShapeKind';
import type { PointLike } from './ShapeKind';

const TOP_SCALE: number = 0.55;

function frustum(kind: number): boolean {
  return kind === ShapeKind.SquareFrustum || kind === ShapeKind.TriangularFrustum ||
    kind === ShapeKind.PentagonalFrustum || kind === ShapeKind.HexagonalFrustum;
}

export function isTwoStepSolid(kind: number): boolean {
  return kind === ShapeKind.Cuboid || kind === ShapeKind.Cube || kind === ShapeKind.SquarePyramid ||
    kind === ShapeKind.TriangularPrism || kind === ShapeKind.PentagonalPrism ||
    kind === ShapeKind.HexagonalPrism || frustum(kind);
}

export function solidBaseEnd(kind: number, start: PointLike, end: PointLike): PointLike {
  if (kind !== ShapeKind.Cube) return end;
  const side = Math.max(Math.abs(end.X - start.X), Math.abs(end.Y - start.Y));
  return point(start.X + (end.X < start.X ? -side : side), start.Y + (end.Y < start.Y ? -side : side));
}

export function solidBase(kind: number, start: PointLike, target: PointLike): PointLike[] {
  const end = solidBaseEnd(kind, start, target);
  const l = Math.min(start.X, end.X);
  const t = Math.min(start.Y, end.Y);
  const r = Math.max(start.X, end.X);
  const b = Math.max(start.Y, end.Y);
  if (!Number.isFinite(r - l) || !Number.isFinite(b - t) || r - l < 0.01 || b - t < 0.01) return [];
  if (kind === ShapeKind.SquarePyramid || kind === ShapeKind.SquareFrustum) {
    return [point((l + r) / 2, t), point(r, (t + b) / 2), point((l + r) / 2, b), point(l, (t + b) / 2)];
  }
  const n = kind === ShapeKind.TriangularPrism || kind === ShapeKind.TriangularFrustum ? 3 :
    kind === ShapeKind.PentagonalPrism || kind === ShapeKind.PentagonalFrustum ? 5 :
    kind === ShapeKind.HexagonalPrism || kind === ShapeKind.HexagonalFrustum ? 6 : 4;
  if (n === 4) return [point(l, t), point(r, t), point(r, b), point(l, b)];
  const xy: PointLike[] = [];
  let x0 = 1;
  let x1 = -1;
  let y0 = 1;
  let y1 = -1;
  for (let i = 0; i < n; i++) {
    const angle = -Math.PI / 2 + 2 * Math.PI * i / n;
    const x = Math.cos(angle);
    const y = Math.sin(angle);
    x0 = Math.min(x, x0);
    x1 = Math.max(x, x1);
    y0 = Math.min(y, y0);
    y1 = Math.max(y, y1);
    xy.push(point(x, y));
  }
  // Fit odd-sided faces to the actual drag bounds too.
  return xy.map((p: PointLike) => point(l + (p.X - x0) * (r - l) / (x1 - x0),
    t + (p.Y - y0) * (b - t) / (y1 - y0)));
}

export interface SolidEdge {
  start: PointLike;
  end: PointLike;
  visible: boolean;
}

// In this oblique projection the signed projected area is the dot product of
// the 3-D face normal and the viewing ray. An edge is visible from either face.
function addFace(face: number[], vertices: PointLike[], edges: Map<number, boolean>, direction: number): void {
  const a = vertices[face[0]];
  const b = vertices[face[1]];
  const c = vertices[face[2]];
  const visible = direction * ((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X)) > 0.00001;
  for (let i = 0; i < face.length; i++) {
    const first = face[i];
    const second = face[(i + 1) % face.length];
    const key = Math.min(first, second) * vertices.length + Math.max(first, second);
    edges.set(key, visible || edges.get(key) === true);
  }
}

export function solidEdges(kind: number, start: PointLike, end: PointLike, dx: number, dy: number): SolidEdge[] {
  const length = Math.sqrt(dx * dx + dy * dy);
  if (!isTwoStepSolid(kind) || !Number.isFinite(length) || length < 0.01) return [];
  const vertices = solidBase(kind, start, end);
  const count = vertices.length;
  if (count === 0) return [];
  if (kind === ShapeKind.Cube) {
    const scale = Math.abs(vertices[1].X - vertices[0].X) * 0.55 / length;
    dx *= scale;
    dy *= scale;
  }
  const pyramid = kind === ShapeKind.SquarePyramid;
  const center = point((start.X + end.X) / 2, (start.Y + end.Y) / 2);
  const ratio = frustum(kind) ? TOP_SCALE : 1;
  const face: number[] = [];
  const top: number[] = [];
  for (let i = 0; i < count; i++) {
    face.push(count - i - 1);
    if (!pyramid) {
      vertices.push(point(center.X + dx + (vertices[i].X - center.X) * ratio,
        center.Y + dy + (vertices[i].Y - center.Y) * ratio));
      top.push(i + count);
    }
  }
  if (pyramid) vertices.push(point(center.X + dx, center.Y + dy));
  const direction = dy > 0 || (dy === 0 && dx < 0) ? 1 : -1;
  const visible = new Map<number, boolean>();
  addFace(face, vertices, visible, direction);
  if (!pyramid) addFace(top, vertices, visible, direction);
  for (let i = 0; i < count; i++) {
    const next = (i + 1) % count;
    addFace(pyramid ? [i, next, count] : [i, next, count + next, count + i], vertices, visible, direction);
  }
  const edges: SolidEdge[] = [];
  visible.forEach((solid: boolean, key: number) => {
    const a = vertices[Math.floor(key / vertices.length)];
    const b = vertices[key % vertices.length];
    if ((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) >= 0.0001) {
      edges.push({ start: a, end: b, visible: solid });
    }
  });
  return edges;
}

function rim(paths: PointLike[][], center: PointLike, rx: number, ry: number,
  near: boolean, angle: number, dash: number, period: number): void {
  if (near) {
    paths.push(ellipseArc(center, rx, ry, 0, 2 * Math.PI, 72));
    return;
  }
  paths.push(ellipseArc(center, rx, ry, angle, Math.PI - angle, 36));
  const radius = Math.max(rx, ry);
  for (let a = Math.PI - angle; a < 2 * Math.PI + angle; a += Math.max(0.01, period / radius)) {
    const b = Math.min(2 * Math.PI + angle, a + dash / radius);
    paths.push(ellipseArc(center, rx, ry, a, b, Math.max(1, Math.ceil((b - a) * radius / 2))));
  }
}

export function roundSolid(kind: number, start: PointLike, end: PointLike, dash: number, period: number,
  ellipseRatio: number): PointLike[][] {
  const w = Math.abs(end.X - start.X);
  const h = Math.abs(end.Y - start.Y);
  if (!Number.isFinite(w) || !Number.isFinite(h) || w < 0.01 || h < 0.01) return [];
  const paths: PointLike[][] = [];
  const cx = (start.X + end.X) / 2;
  const sign = end.Y < start.Y ? -1 : 1;
  if (kind === ShapeKind.Sphere) {
    const radius = Math.min(w, h) / 2;
    const center = point(cx, (start.Y + end.Y) / 2);
    rim(paths, center, radius, radius, true, 0, dash, period);
    rim(paths, center, radius, radius * 0.3, false, 0, dash, period);
  } else if (kind === ShapeKind.Hemisphere) {
    const ry = h / 1.3;
    const center = point(cx, end.Y - sign * ry * 0.3);
    const angle = sign < 0 ? 0 : Math.PI;
    paths.push(ellipseArc(center, w / 2, ry, angle, angle + Math.PI, 36));
    rim(paths, center, w / 2, ry * 0.3, false, 0, dash, period);
  } else {
    const rx = w / 2;
    const ry = Math.min(rx / ellipseRatio, h / 4);
    const large = point(cx, end.Y - sign * ry);
    const small = point(cx, start.Y + sign * ry * TOP_SCALE);
    const angle = Math.asin(Math.min(1, Math.max(-1, (1 - TOP_SCALE) * ry / (small.Y - large.Y))));
    rim(paths, large, rx, ry, sign < 0, angle, dash, period);
    rim(paths, small, rx * TOP_SCALE, ry * TOP_SCALE, sign > 0, angle, dash, period);
    for (const a of [angle, Math.PI - angle]) {
      const x = Math.cos(a) * rx;
      const y = Math.sin(a) * ry;
      paths.push([point(large.X + x, large.Y + y), point(small.X + x * TOP_SCALE, small.Y + y * TOP_SCALE)]);
    }
  }
  return paths;
}
