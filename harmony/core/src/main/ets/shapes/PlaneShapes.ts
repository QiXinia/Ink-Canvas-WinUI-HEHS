// @parity src/InkCanvas.Core/Shapes/GridShapes.cs
// @parity src/InkCanvas.Core/Shapes/ShapeGenerator.Teaching.cs
import { ShapeKind, point, ellipseArc } from './ShapeKind';
import type { PointLike } from './ShapeKind';

export class GridShapeOptions {
  spacing: number = 32;
  rows: number = 4;
  columns: number = 5;
  rings: number = 5;
  sectors: number = 12;
}

export function isGridShape(kind: number): boolean {
  return kind >= ShapeKind.SquareGrid && kind <= ShapeKind.PolarGrid;
}

function bounded(value: number, min: number, max: number, fallback: number): number {
  return Number.isFinite(value) ? Math.max(min, Math.min(max, Math.round(value))) : fallback;
}

export function polygonSides(value: number): number {
  return bounded(value, 3, 16, 5);
}

function grid(kind: number, a: PointLike, b: PointLike, options: GridShapeOptions): PointLike[][] {
  const l = Math.min(a.X, b.X);
  const r = Math.max(a.X, b.X);
  const t = Math.min(a.Y, b.Y);
  const bottom = Math.max(a.Y, b.Y);
  const w = r - l;
  const h = bottom - t;
  if (Math.min(w, h) < 0.01) return [];
  const lines: PointLike[][] = [];
  if (kind === ShapeKind.PolarGrid) {
    const center = point(l + w / 2, t + h / 2);
    const radius = Math.min(w, h) / 2;
    const rings = bounded(options.rings, 1, 16, 5);
    const sectors = bounded(options.sectors, 2, 48, 12);
    for (let i = 1; i <= rings; i++) {
      const arc = ellipseArc(center, radius * i / rings, radius * i / rings, 0, 2 * Math.PI, 72);
      arc[72] = arc[0];
      lines.push(arc);
    }
    for (let i = 0; i < sectors; i++) {
      const angle = 2 * Math.PI * i / sectors;
      lines.push([center, point(center.X + radius * Math.cos(angle), center.Y + radius * Math.sin(angle))]);
    }
    return lines;
  }
  // Bound vertex counts even when a user zooms far out on an infinite board.
  const spacing = Math.max(bounded(options.spacing, 4, 256, 32), (kind === ShapeKind.RuledLines ? h : Math.max(w, h)) / 96);
  if (kind === ShapeKind.RuledLines) {
    const first = Math.min(h, spacing) / 2;
    for (let i = 0; first + i * spacing < h; i++) {
      const y = t + first + i * spacing;
      lines.push([point(l, y), point(r, y)]);
    }
    return lines;
  }
  lines.push([point(l, t), point(r, t), point(r, bottom), point(l, bottom), point(l, t)]);
  const table = kind === ShapeKind.TableGrid;
  const rows = table ? bounded(options.rows, 1, 48, 4) : Math.ceil((h - 0.001) / spacing);
  const cols = table ? bounded(options.columns, 1, 48, 5) : Math.ceil((w - 0.001) / spacing);
  for (let i = 1; i < rows; i++) {
    const y = t + (table ? h * i / rows : spacing * i);
    lines.push([point(l, y), point(r, y)]);
  }
  for (let i = 1; i < cols; i++) {
    const x = l + (table ? w * i / cols : spacing * i);
    lines.push([point(x, t), point(x, bottom)]);
  }
  return lines;
}

function numberLine(a: PointLike, b: PointLike, length: number): PointLike[][] {
  if (length < 8) return [];
  const ux = (b.X - a.X) / length;
  const uy = (b.Y - a.Y) / length;
  const arrow = Math.max(5, Math.min(18, length / 9));
  const x = b.X - ux * arrow;
  const y = b.Y - uy * arrow;
  const d = arrow * 0.45;
  const paths: PointLike[][] = [[a, b], [point(x - uy * d, y + ux * d), b, point(x + uy * d, y - ux * d)]];
  const spacing = Math.max(24, length / 64);
  const ticks = Math.floor(length / 2 / spacing);
  for (let i = -ticks; i <= ticks; i++) {
    const mx = (a.X + b.X) / 2 + i * spacing * ux;
    const my = (a.Y + b.Y) / 2 + i * spacing * uy;
    const size = i === 0 ? 7 : 4;
    paths.push([point(mx + size * uy, my - size * ux), point(mx - size * uy, my + size * ux)]);
  }
  return paths;
}

function equalityMark(paths: PointLike[][], a: PointLike, b: PointLike): void {
  const dx = b.X - a.X;
  const dy = b.Y - a.Y;
  const length = Math.sqrt(dx * dx + dy * dy);
  if (length < 3) return;
  const k = Math.min(8, Math.max(3, length * 0.07)) / length;
  const x = (a.X + b.X) / 2;
  const y = (a.Y + b.Y) / 2;
  paths.push([point(x + dy * k, y - dx * k), point(x - dy * k, y + dx * k)]);
}

export function planePaths(kind: number, a: PointLike, b: PointLike, sides: number, options?: GridShapeOptions): PointLike[][] {
  const w = b.X - a.X;
  const h = b.Y - a.Y;
  const length = Math.sqrt(w * w + h * h);
  if (!Number.isFinite(length)) return [];
  if (isGridShape(kind)) return grid(kind, a, b, options ?? new GridShapeOptions());
  if (kind === ShapeKind.NumberLine) return numberLine(a, b, length);
  if (kind === ShapeKind.Sector || kind === ShapeKind.CircularArc || kind === ShapeKind.CircularSegment) {
    let angle = Math.atan2(h, w);
    if (kind === ShapeKind.Sector) {
      if (length < 0.01) return [];
      const path = ellipseArc(a, length, length, angle, angle + Math.PI / 2, 18);
      path[0] = b;
      path.unshift(a);
      path.push(a);
      return [path];
    }
    if (length < 2) return [];
    if (Math.abs(angle) < 0.035) angle = angle < 0 ? -0.035 : 0.035;
    const path = ellipseArc(a, length, length, 0, angle, Math.min(64, Math.max(5, Math.ceil(Math.abs(angle) * 20))));
    if (kind === ShapeKind.CircularSegment) path.push(path[0]);
    return [path];
  }
  if (kind === ShapeKind.Polygon) {
    // Like Android, constrain an uneven bounding drag to a regular polygon.
    const radius = Math.min(Math.abs(w), Math.abs(h)) / 2;
    if (radius < 0.01) return [];
    const count = polygonSides(sides);
    const start = count === 4 ? -3 * Math.PI / 4 : -Math.PI / 2;
    const outline = ellipseArc(point(a.X + w / 2, a.Y + h / 2), radius, radius, start, start + 2 * Math.PI, count);
    outline[count] = outline[0];
    return [outline];
  }
  const corner = point(a.X, b.Y);
  if (kind === ShapeKind.RightTrapezoid) {
    const mx = Math.max(-12, Math.min(12, w / 6));
    const my = -Math.max(-12, Math.min(12, h / 6));
    return [[a, point(a.X + 0.65 * w, a.Y), b, corner, a],
      [point(a.X + mx, b.Y), point(a.X + mx, b.Y + my), point(a.X, b.Y + my)]];
  }
  if (kind === ShapeKind.IsoscelesTriangle || kind === ShapeKind.EquilateralTriangle) {
    const equal = kind === ShapeKind.EquilateralTriangle;
    const apex = point(a.X + w / 2, equal ? b.Y - (h < 0 ? -1 : 1) * Math.abs(w) * Math.sqrt(3) / 2 : a.Y);
    const paths: PointLike[][] = [[apex, corner, b, apex]];
    equalityMark(paths, apex, corner);
    equalityMark(paths, apex, b);
    if (equal) equalityMark(paths, corner, b);
    return paths;
  }
  return [];
}
