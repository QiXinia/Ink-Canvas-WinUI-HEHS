import { InkPoint, InkStroke, Matrix3x2, StrokeAttributes, matrixFromArray, matrixToArray, multiplyMatrix, t, transformPointByMatrix } from '@inkcanvas/core';
import type { ConstructionPath, ConstructionSolution, GeometryConstruction } from './ConstructionSolver';
import { solveConstruction } from './ConstructionSolver';

export { solveConstruction } from './ConstructionSolver';
export type { ConstructionPoint, ConstructionShape, GeometryConstruction } from './ConstructionSolver';

export const GEOMETRY_PROVIDER = 'inkcanvas.harmony.geometry-construction';

function isLabel(value: string): boolean {
  return typeof value === 'string' && value.trim().length > 0 && value.length <= 128;
}

export function constructionNumber(text: string): number | undefined {
  const value = text.trim();
  if (!/^[+-]?(?:\d+\.?\d*|\.\d+)(?:[Ee][+-]?\d+)?$/.test(value)) return undefined;
  const result = Number(value);
  return Math.abs(result) <= 1e8 ? result : undefined;
}

// The same validation applies to the WebView result and to embedded definitions in documents from other clients.
export function parseConstruction(text: string, objectFrame: number[] | null = null): GeometryConstruction {
  const invalid = new Error(t('app.construction.importFailed'));
  if (text.length > 16000) throw invalid;
  const model = JSON.parse(text) as GeometryConstruction;
  if (!model || !Array.isArray(model.points) || !Array.isArray(model.shapes) ||
    model.points.length < 1 || model.points.length + model.shapes.length > 1500 ||
    !Number.isInteger(model.skipped) || model.skipped < 0) throw invalid;
  const names = new Set<string>();
  const check = (label: string, inputs: string[], visible: boolean): void => {
    if (!isLabel(label) || names.has(label) || typeof visible !== 'boolean' || !Array.isArray(inputs) ||
      inputs.length > 128 || !inputs.every((name: string): boolean => isLabel(name))) throw invalid;
    names.add(label);
  };
  for (const point of model.points) {
    if (!point || !Number.isFinite(point.x) || !Number.isFinite(point.y) ||
      Math.max(Math.abs(point.x), Math.abs(point.y)) > 1e8 ||
      (point.kind !== undefined && !isLabel(point.kind)) ||
      (point.branch !== undefined && point.branch !== 0 && point.branch !== 1)) throw invalid;
    check(point.label, point.inputs, point.visible);
  }
  for (const shape of model.shapes) {
    if (!shape || !isLabel(shape.kind)) throw invalid;
    check(shape.label, shape.inputs, shape.visible);
  }
  const frame = model.placement;
  if (frame !== undefined) {
    if (!Array.isArray(frame) || frame.length !== 6 || !frame.every((n: number): boolean => Number.isFinite(n) && Math.abs(n) < 1e14) ||
      Math.abs(frame[0] * frame[3] - frame[1] * frame[2]) < 1e-16) throw invalid;
    // The original definition is shared by all contours. The selection transform lives in the object frame.
    if (objectFrame?.length === 10) {
      model.placement = matrixToArray(multiplyMatrix(matrixFromArray(frame), matrixFromArray(objectFrame.slice(4))));
    }
  }
  return model;
}

export function newConstruction(): GeometryConstruction {
  return {
    points: [
      { label: 'A', x: -2, y: -1, inputs: [], visible: true },
      { label: 'B', x: 2, y: -1, inputs: [], visible: true },
      { label: 'C', x: 0, y: 2, inputs: [], visible: true },
      { label: 'M', x: 0, y: 0, inputs: ['A', 'B'], visible: true }
    ],
    shapes: [
      { label: 'ABC', kind: 'polygon', inputs: ['A', 'B', 'C'], visible: true },
      { label: 'CM', kind: 'segment', inputs: ['C', 'M'], visible: true }
    ],
    skipped: 0
  };
}

interface ConstructionBounds {
  left: number;
  right: number;
  bottom: number;
  top: number;
}

function bounds(model: GeometryConstruction, state: ConstructionSolution): ConstructionBounds {
  let left = Infinity;
  let right = -Infinity;
  let top = -Infinity;
  let bottom = Infinity;
  const include = (point: InkPoint, radius: number = 0): void => {
    left = Math.min(left, point.X - radius);
    right = Math.max(right, point.X + radius);
    top = Math.max(top, point.Y + radius);
    bottom = Math.min(bottom, point.Y - radius);
  };
  for (const p of model.points) {
    const position = state.points.get(p.label);
    if (position && p.visible) include(position);
  }
  for (const shape of model.shapes) {
    const path = state.paths.get(shape.label);
    if (!path || !shape.visible) continue;
    for (const p of path.vertices) include(p, path.radius);
  }
  if (!Number.isFinite(left)) include(new InkPoint(0, 0));
  return { left, right, top, bottom };
}

export function constructionPlacement(model: GeometryConstruction, width: number, height: number,
  fill: number = 0.5): Matrix3x2 {
  const box = bounds(model, solveConstruction(model));
  const scale = Math.min(width * fill / Math.max(4, box.right - box.left), height * fill / Math.max(4, box.top - box.bottom));
  return new Matrix3x2(scale, 0, 0, -scale, width / 2 - (box.left + box.right) / 2 * scale,
    height / 2 + (box.top + box.bottom) / 2 * scale);
}

function pathsForShape(path: ConstructionPath, extent: number): InkPoint[][] {
  const a = path.vertices[0];
  const b = path.vertices[1];
  if (path.kind === 'circle') {
    const points: InkPoint[] = [];
    for (let index = 0; index < 96; index++) {
      const angle = Math.PI * 2 * index / 96;
      points.push(new InkPoint(a.X + path.radius * Math.cos(angle), a.Y + path.radius * Math.sin(angle)));
    }
    points.push(points[0]);
    return [points];
  }
  if (path.kind === 'polygon') return [path.vertices.concat([a])];
  if (path.kind === 'segment' || path.kind === 'polyline') return [path.vertices];
  const dx = b.X - a.X;
  const dy = b.Y - a.Y;
  const length = Math.hypot(dx, dy);
  if (path.kind === 'vector') {
    const scale = Math.min(length * 0.25, extent * 0.045) / length;
    const x = dx * scale;
    const y = dy * scale;
    return [[a, b], [new InkPoint(b.X - x - y * 0.45, b.Y - y + x * 0.45), b,
      new InkPoint(b.X - x + y * 0.45, b.Y - y - x * 0.45)]];
  }
  const x = dx / length * extent;
  const y = dy / length * extent;
  return [[path.kind === 'ray' ? a : new InkPoint(a.X - x, a.Y - y), new InkPoint(a.X + x, a.Y + y)]];
}

export function constructionPaths(model: GeometryConstruction, state: ConstructionSolution): InkPoint[][] {
  const box = bounds(model, state);
  const extent = Math.max(4, Math.hypot(box.right - box.left, box.top - box.bottom)) * 1.2;
  const paths: InkPoint[][] = [];
  for (const shape of model.shapes) {
    const path = state.paths.get(shape.label);
    if (!shape.visible || !path) continue;
    for (const part of pathsForShape(path, extent)) paths.push(part);
  }
  for (const point of model.points) {
    const coordinate = state.points.get(point.label);
    if (point.visible && coordinate) paths.push([coordinate]);
  }
  return paths;
}

export function constructionStrokes(model: GeometryConstruction, placement: Matrix3x2,
  attributes: StrokeAttributes, group: string): InkStroke[] {
  const saved: GeometryConstruction = { points: model.points, shapes: model.shapes, skipped: model.skipped,
    placement: matrixToArray(placement) };
  const definition = JSON.stringify(saved);
  if (definition.length > 16000) throw new Error(t('app.construction.importFailed'));
  const source = { GroupId: group, Provider: GEOMETRY_PROVIDER, Definition: definition };
  const strokes: InkStroke[] = [];
  for (const path of constructionPaths(model, solveConstruction(model))) {
    const stroke = new InkStroke(attributes.clone());
    stroke.IsRecognizedShape = true;
    stroke.ShapeSource = source;
    stroke.restorePoints(path.map((point: InkPoint): InkPoint => {
      const position = transformPointByMatrix(placement, point.X, point.Y);
      return new InkPoint(position.X, position.Y, 0.5, attributes.BaseWidth);
    }));
    stroke.complete();
    strokes.push(stroke);
  }
  return strokes;
}
