import { Matrix3x2 } from '@inkcanvas/core';
import type { InkPoint } from '@inkcanvas/core';
import type { ConstructionPath, ConstructionSolution, GeometryConstruction } from './ConstructionSolver';

export function constructionSideDock(width: number, height: number): boolean {
  return width >= 760 || (width >= 500 && height < 470 && width >= height * 1.35);
}

export function constructionDockWidth(width: number): number {
  return Math.min(350, Math.max(166, Math.round(width * 0.3)));
}

export function constructionPanelPadding(height: number): number { return height < 480 ? 6 : 10; }

export function constructionQuickTileWidth(width: number, height: number, count: number): number {
  const available = width - 2 * constructionPanelPadding(height) - 4 * (count - 1);
  return Math.max(44, Math.min(74, Math.floor(available / count)));
}

export function constructionTrayHeight(height: number, extraChrome: boolean): number {
  return Math.max(0, Math.min(230, Math.floor(height * 0.33), Math.floor(height - (extraChrome ? 330 : 280))));
}

export function constructionTrayOverlays(width: number, height: number): boolean {
  return height < 390 && !constructionSideDock(width, height);
}

export function constructionCompactLabels(width: number, height: number): boolean {
  return width < 365 || (width < 620 && height < 430);
}

export function constructionStacksCoordinates(width: number, height: number): boolean {
  const editor = constructionSideDock(width, height) ? constructionDockWidth(width) - 14 :
    width - 2 * constructionPanelPadding(height) - 10;
  return editor < 226;
}

export class ConstructionFrameQueue {
  private scheduled: boolean = false;
  private generation: number = 0;
  private schedule: (next: () => void) => void;
  private draw: () => void;

  constructor(schedule: (next: () => void) => void, draw: () => void) {
    this.schedule = schedule;
    this.draw = draw;
  }

  request(): void {
    if (this.scheduled) return;
    this.scheduled = true;
    const generation = this.generation;
    this.schedule(() => {
      if (generation !== this.generation) return;
      this.scheduled = false;
      this.draw();
    });
  }

  reset(): void {
    this.generation++;
    this.scheduled = false;
  }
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

export interface ConstructionTouch {
  id: number;
  x: number;
  y: number;
}

export class ConstructionPinch {
  private first: number = -1;
  private second: number = -1;
  private distance: number = 0;
  private x: number = 0;
  private y: number = 0;

  reset(): void {
    this.first = -1;
    this.second = -1;
    this.distance = 0;
  }

  update(view: Matrix3x2, touches: ConstructionTouch[]): Matrix3x2 {
    if (touches.length < 2) {
      this.reset();
      return view;
    }
    const a = touches.find((touch: ConstructionTouch): boolean => touch.id === this.first) ?? touches[0];
    const oldSecond = touches.find((touch: ConstructionTouch): boolean => touch.id === this.second && touch.id !== a.id);
    const b = oldSecond ?? touches.find((touch: ConstructionTouch): boolean => touch.id !== a.id);
    if (b === undefined) return view;
    const measure = Math.hypot(b.x - a.x, b.y - a.y);
    const x = (a.x + b.x) / 2;
    const y = (a.y + b.y) / 2;
    if (!Number.isFinite(measure) || !Number.isFinite(x) || !Number.isFinite(y)) return view;
    const samePair = (this.first === a.id && this.second === b.id) || (this.first === b.id && this.second === a.id);
    const changed = this.distance !== measure || this.x !== x || this.y !== y;
    const next = samePair && changed && this.distance >= 4 && measure >= 4 ?
      zoomConstructionViewport(view, measure / this.distance, this.x, this.y, x, y) : view;
    this.first = a.id;
    this.second = b.id;
    this.distance = measure;
    this.x = x;
    this.y = y;
    return next;
  }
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
