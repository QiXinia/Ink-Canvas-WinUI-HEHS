import { Matrix3x2 } from '@inkcanvas/core';
import type { InkPoint } from '@inkcanvas/core';
import type { ConstructionPath, ConstructionSolution, GeometryConstruction } from './ConstructionSolver';

export function constructionSideDock(width: number, height: number): boolean {
  return width >= 760 || (width >= 620 && height < 470);
}

export function constructionDockWidth(width: number): number {
  return Math.min(350, Math.max(200, Math.round(width * 0.3)));
}

export function resizeConstructionViewport(view: Matrix3x2, oldWidth: number, oldHeight: number,
  width: number, height: number): Matrix3x2 {
  return new Matrix3x2(view.M11, 0, 0, view.M22,
    view.M31 + (width - oldWidth) / 2, view.M32 + (height - oldHeight) / 2);
}

export function zoomConstructionViewport(view: Matrix3x2, factor: number, fromX: number, fromY: number,
  toX: number = fromX, toY: number = fromY): Matrix3x2 {
  const scale = Math.max(1e-8, Math.min(10000, view.M11 * factor));
  const ratio = scale / view.M11;
  return new Matrix3x2(scale, 0, 0, -scale, toX + (view.M31 - fromX) * ratio,
    toY + (view.M32 - fromY) * ratio);
}

export function constructionGridStep(scale: number): number {
  const target = 52 / Math.abs(scale);
  const unit = Math.pow(10, Math.floor(Math.log10(target)));
  const multiple = target / unit;
  return unit * (multiple < 1.5 ? 1 : multiple < 3.5 ? 2 : multiple < 7.5 ? 5 : 10);
}

function distanceToEdge(x: number, y: number, a: InkPoint, b: InkPoint,
  minimum: number, maximum: number): number {
  const dx = b.X - a.X;
  const dy = b.Y - a.Y;
  const square = dx * dx + dy * dy;
  if (square === 0) return Math.hypot(x - a.X, y - a.Y);
  const fraction = Math.max(minimum, Math.min(maximum, ((x - a.X) * dx + (y - a.Y) * dy) / square));
  return Math.hypot(x - a.X - dx * fraction, y - a.Y - dy * fraction);
}

function distanceToShape(path: ConstructionPath, x: number, y: number): number {
  const points = path.vertices;
  if (path.kind === 'circle') return Math.abs(Math.hypot(x - points[0].X, y - points[0].Y) - path.radius);
  if (path.kind === 'line' || path.kind === 'ray') {
    return distanceToEdge(x, y, points[0], points[1], path.kind === 'ray' ? 0 : -Infinity, Infinity);
  }
  let distance = Infinity;
  for (let index = 1; index < points.length; index++) {
    distance = Math.min(distance, distanceToEdge(x, y, points[index - 1], points[index], 0, 1));
  }
  return path.kind === 'polygon' ? Math.min(distance,
    distanceToEdge(x, y, points[points.length - 1], points[0], 0, 1)) : distance;
}

export function hitConstructionShape(model: GeometryConstruction, state: ConstructionSolution,
  view: Matrix3x2, x: number, y: number, tolerance: number = 14): string {
  const worldX = (x - view.M31) / view.M11;
  const worldY = (y - view.M32) / view.M22;
  let closest = tolerance / view.M11;
  let label = '';
  for (const shape of model.shapes) {
    const path = state.paths.get(shape.label);
    if (!shape.visible || !path) continue;
    const distance = distanceToShape(path, worldX, worldY);
    if (distance < closest) {
      closest = distance;
      label = shape.label;
    }
  }
  return label;
}
