import { InkPoint } from '@inkcanvas/core';

export interface ConstructionPoint {
  label: string;
  x: number;
  y: number;
  inputs: string[];
  visible: boolean;
  kind?: string;
  branch?: number;
}

export interface ConstructionShape {
  label: string;
  kind: string;
  inputs: string[];
  visible: boolean;
}

export interface GeometryConstruction {
  points: ConstructionPoint[];
  shapes: ConstructionShape[];
  skipped: number;
  placement?: number[];
  labelScale?: number;
}

// Lines store their true defining points. Extension to the viewport is a drawing operation only.
export interface ConstructionPath {
  kind: string;
  vertices: InkPoint[];
  radius: number;
}

export interface ConstructionSolution {
  points: Map<string, InkPoint>;
  paths: Map<string, ConstructionPath>;
  unresolved: number;
}

const EPSILON = 1e-8;
const LIMIT = 1e8;

function valid(p: InkPoint): boolean {
  return Math.abs(p.X) <= LIMIT && Math.abs(p.Y) <= LIMIT;
}

function length(a: InkPoint, b: InkPoint): number {
  return Math.hypot(b.X - a.X, b.Y - a.Y);
}

function along(a: InkPoint, b: InkPoint, t: number): InkPoint {
  return new InkPoint(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
}

function linear(path: ConstructionPath): boolean {
  return path.kind === 'line' || path.kind === 'ray' || path.kind === 'segment' || path.kind === 'vector';
}

function line(a: InkPoint, b: InkPoint, kind: string = 'line'): ConstructionPath | undefined {
  if (length(a, b) <= EPSILON) return undefined;
  return { kind, vertices: [a, b], radius: 0 };
}

function circle(centre: InkPoint, radius: number): ConstructionPath | undefined {
  if (radius <= EPSILON || !(radius <= LIMIT)) return undefined;
  return { kind: 'circle', vertices: [centre], radius };
}

function circumcircle(a: InkPoint, b: InkPoint, c: InkPoint): ConstructionPath | undefined {
  const x = b.X - a.X;
  const y = b.Y - a.Y;
  const u = c.X - a.X;
  const v = c.Y - a.Y;
  const cross = 2 * (x * v - y * u);
  if (Math.abs(cross) < EPSILON * Math.hypot(x, y) * Math.hypot(u, v)) return undefined;
  const s = x * x + y * y;
  const t = u * u + v * v;
  const centre = new InkPoint(a.X + (s * v - t * y) / cross, a.Y + (t * x - s * u) / cross);
  return circle(centre, length(a, centre));
}

function solvePath(shape: ConstructionShape, state: ConstructionSolution): ConstructionPath | undefined {
  const inputs = shape.inputs;
  const kind = shape.kind;
  const a = state.points.get(inputs[0]);
  const b = state.points.get(inputs[1]);
  const c = state.points.get(inputs[2]);
  if (kind === 'bisector') {
    const base = state.paths.get(inputs[0]);
    const start = inputs.length === 1 && base?.kind === 'segment' ? base.vertices[0] : a;
    const end = inputs.length === 1 && base?.kind === 'segment' ? base.vertices[1] : b;
    if (!start || !end) return undefined;
    const m = along(start, end, 0.5);
    return line(m, new InkPoint(m.X + start.Y - end.Y, m.Y + end.X - start.X));
  }
  if (!a) return undefined;
  if (kind === 'circle') {
    if (inputs.length === 3) return b && c ? circumcircle(a, b, c) : undefined;
    const segment = state.paths.get(inputs[1]);
    const radius = segment?.kind === 'segment' ? length(segment.vertices[0], segment.vertices[1]) :
      b ? length(a, b) : Number(inputs[1]);
    return circle(a, radius);
  }
  if (kind === 'polygon' || kind === 'polyline') {
    const vertices: InkPoint[] = [];
    for (const name of inputs) {
      const vertex = state.points.get(name);
      if (!vertex) return undefined;
      vertices.push(vertex);
    }
    if (vertices.length < (kind === 'polygon' ? 3 : 2)) return undefined;
    return { kind, vertices, radius: 0 };
  }
  if (kind === 'parallel' || kind === 'perpendicular' || (kind === 'line' && !b)) {
    const base = state.paths.get(inputs[1]);
    if (!base || !linear(base)) return undefined;
    const dx = base.vertices[1].X - base.vertices[0].X;
    const dy = base.vertices[1].Y - base.vertices[0].Y;
    return line(a, kind === 'perpendicular' ? new InkPoint(a.X - dy, a.Y + dx) : new InkPoint(a.X + dx, a.Y + dy));
  }
  if (kind === 'vector' && inputs.length === 1) return line(new InkPoint(0, 0), a, kind);
  if (!b) return undefined;
  if (kind === 'angleBisector' && c) {
    const ba = length(b, a);
    const bc = length(b, c);
    if (Math.min(ba, bc) < EPSILON) return undefined;
    return line(b, new InkPoint(b.X + (a.X - b.X) / ba + (c.X - b.X) / bc,
      b.Y + (a.Y - b.Y) / ba + (c.Y - b.Y) / bc));
  }
  if (kind === 'line' || kind === 'segment' || kind === 'ray' || kind === 'vector') return line(a, b, kind);
  return undefined;
}

function constrain(path: ConstructionPath, t: number): number {
  if (path.kind === 'line') return t;
  if (path.kind === 'ray') return Math.max(0, t);
  return Math.min(1, Math.max(0, t));
}

function onPath(path: ConstructionPath, t: number): boolean {
  return Math.abs(constrain(path, t) - t) < EPSILON;
}

function projection(path: ConstructionPath, p: InkPoint): number {
  const a = path.vertices[0];
  const b = path.vertices[1];
  const dx = b.X - a.X;
  const dy = b.Y - a.Y;
  return ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / (dx * dx + dy * dy);
}

function closest(path: ConstructionPath, p: InkPoint): InkPoint | undefined {
  const a = path.vertices[0];
  if (path.kind === 'circle') {
    const d = length(a, p);
    return d <= EPSILON ? undefined : along(a, p, path.radius / d);
  }
  if (!linear(path)) return undefined;
  return along(a, path.vertices[1], constrain(path, projection(path, p)));
}

function intersection(first: ConstructionPath, second: ConstructionPath, branch: number): InkPoint | undefined {
  const a = first.vertices[0];
  const b = first.vertices[1];
  const c = second.vertices[0];
  const d = second.vertices[1];
  if (linear(first) && linear(second)) {
    const cross = (b.X - a.X) * (d.Y - c.Y) - (b.Y - a.Y) * (d.X - c.X);
    if (branch > 0 || Math.abs(cross) < EPSILON * length(a, b) * length(c, d)) return undefined;
    const t = ((c.X - a.X) * (d.Y - c.Y) - (c.Y - a.Y) * (d.X - c.X)) / cross;
    const u = ((c.X - a.X) * (b.Y - a.Y) - (c.Y - a.Y) * (b.X - a.X)) / cross;
    return onPath(first, t) && onPath(second, u) ? along(a, b, t) : undefined;
  }
  if (first.kind === 'circle' && linear(second)) return intersection(second, first, branch);
  if (second.kind !== 'circle') return undefined;
  const r = second.radius;
  if (linear(first)) {
    const middle = projection(first, c);
    const dist = length(along(a, b, middle), c);
    if (dist > r + EPSILON || (branch > 0 && Math.abs(dist - r) <= EPSILON)) return undefined;
    const delta = Math.sqrt(Math.max(0, (r - dist) * (r + dist))) / length(a, b);
    const t = middle + (branch === 0 ? -delta : delta);
    if (onPath(first, t)) return along(a, b, t);
    return undefined;
  }
  if (first.kind !== 'circle') return undefined;
  const distance = length(a, c);
  const s = first.radius;
  if (distance <= EPSILON || distance > s + r + EPSILON || distance < Math.abs(s - r) - EPSILON) return undefined;
  const axial = (distance * distance + (s - r) * (s + r)) / (2 * distance);
  const height = Math.sqrt(Math.max(0, (s + axial) * (s - axial)));
  if (branch > 0 && height <= EPSILON) return undefined;
  const m = along(a, c, axial / distance);
  const k = (branch === 0 ? 1 : -1) * height / distance;
  return new InkPoint(m.X - (c.Y - a.Y) * k, m.Y + (c.X - a.X) * k);
}

function centroid(shape: ConstructionPath): InkPoint | undefined {
  if (shape.kind !== 'polygon') return undefined;
  const origin = shape.vertices[0];
  let area = 0;
  let x = 0;
  let y = 0;
  for (let index = 1; index + 1 < shape.vertices.length; index++) {
    const a = shape.vertices[index];
    const b = shape.vertices[index + 1];
    const cross = (a.X - origin.X) * (b.Y - origin.Y) - (a.Y - origin.Y) * (b.X - origin.X);
    area += cross;
    x += (origin.X + a.X + b.X) * cross;
    y += (origin.Y + a.Y + b.Y) * cross;
  }
  return Math.abs(area) < EPSILON ? undefined : new InkPoint(x / (3 * area), y / (3 * area));
}

function solvePoint(point: ConstructionPoint, state: ConstructionSolution): InkPoint | undefined {
  const args = point.inputs;
  if (args.length === 0) return new InkPoint(point.x, point.y);
  const kind = point.kind ?? 'midpoint'; // 3.5.0 文稿的二输入点为中点。
  const a = state.points.get(args[0]);
  const b = state.points.get(args[1]);
  const path = state.paths.get(args[0]);
  const other = state.paths.get(args[1]);
  if (kind === 'midpoint') {
    if (args.length === 1 && path?.kind === 'segment') return along(path.vertices[0], path.vertices[1], 0.5);
    return a && b ? along(a, b, 0.5) : undefined;
  }
  if (kind === 'center' && path?.kind === 'circle') return path.vertices[0];
  if (kind === 'centroid' && path) return centroid(path);
  if (kind === 'intersection' && path && other) return intersection(path, other, point.branch ?? 0);
  if (kind === 'closest' && path && b) return closest(path, b);
  if (!a) return undefined;
  if (kind === 'reflect') {
    if (b) return along(a, b, 2);
    if (!other || !linear(other)) return undefined;
    const foot = along(other.vertices[0], other.vertices[1], projection(other, a));
    return along(a, foot, 2);
  }
  if (kind === 'translate' && other?.kind === 'vector') {
    return new InkPoint(a.X + other.vertices[1].X - other.vertices[0].X, a.Y + other.vertices[1].Y - other.vertices[0].Y);
  }
  if (kind === 'rotate' || kind === 'dilate') {
    const centre = args.length >= 3 ? state.points.get(args[2]) : new InkPoint(0, 0);
    if (!centre) return undefined;
    const degrees = kind === 'rotate' && args[1].endsWith('°');
    const n = degrees ? Number(args[1].slice(0, -1)) * Math.PI / 180 : Number(args[1]);
    if (!Number.isFinite(n)) return undefined;
    if (kind === 'dilate') return along(centre, a, n);
    const x = a.X - centre.X;
    const y = a.Y - centre.Y;
    return new InkPoint(centre.X + x * Math.cos(n) - y * Math.sin(n), centre.Y + y * Math.cos(n) + x * Math.sin(n));
  }
  return undefined;
}

// Iterate the dependency graph once. Cycles and missing references stay unresolved, never at a fictitious (0,0).
export function solveConstruction(model: GeometryConstruction): ConstructionSolution {
  const state: ConstructionSolution = { points: new Map<string, InkPoint>(), paths: new Map<string, ConstructionPath>(),
    unresolved: model.points.length + model.shapes.length };
  const names = new Set<string>();
  for (const point of model.points) names.add(point.label);
  for (const shape of model.shapes) names.add(shape.label);
  const waiting = new Map<string, number[]>();
  const pending: number[] = [];
  const ready: number[] = [];
  const count = model.points.length;
  for (let index = 0; index < count + model.shapes.length; index++) {
    const args = index < count ? model.points[index].inputs : model.shapes[index - count].inputs;
    let required = 0;
    for (const name of args) {
      if (!names.has(name)) continue; // Radius, angle and factor may be literals.
      let list = waiting.get(name);
      if (!list) {
        list = [];
        waiting.set(name, list);
      }
      list.push(index);
      required++;
    }
    pending.push(required);
    if (required === 0) ready.push(index);
  }
  for (let next = 0; next < ready.length; next++) {
    const index = ready[next];
    let label: string;
    if (index < count) {
      const point = model.points[index];
      const value = solvePoint(point, state);
      if (!value || !valid(value)) continue;
      label = point.label;
      state.points.set(label, value);
    } else {
      const shape = model.shapes[index - count];
      const path = solvePath(shape, state);
      if (!path || !path.vertices.every((p: InkPoint): boolean => valid(p))) continue;
      label = shape.label;
      state.paths.set(label, path);
    }
    state.unresolved--;
    const list = waiting.get(label);
    if (!list) continue;
    for (const target of list) {
      pending[target]--;
      if (pending[target] === 0) ready.push(target);
    }
  }
  return state;
}
