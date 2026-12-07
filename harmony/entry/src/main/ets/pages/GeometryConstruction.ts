import { InkPoint, InkStroke, Matrix3x2, StrokeAttributes, matrixToArray, transformPointByMatrix } from '@inkcanvas/core';

export const GEOMETRY_PROVIDER = 'inkcanvas.harmony.geometry-construction';

export interface ConstructionPoint {
  label: string;
  x: number;
  y: number;
  inputs: string[];
  visible: boolean;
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

function geometryPoint(x: number, y: number): InkPoint {
  return new InkPoint(x, y);
}

function readPoints(model: GeometryConstruction): Map<string, InkPoint> {
  const result = new Map<string, InkPoint>();
  for (const point of model.points) {
    if (point.inputs.length === 0 && Number.isFinite(point.x) && Number.isFinite(point.y)) {
      result.set(point.label, geometryPoint(point.x, point.y));
    }
  }
  const unresolved = model.points.filter((point: ConstructionPoint): boolean => point.inputs.length === 2);
  for (let pass = 0; pass < unresolved.length; pass++) {
    let changed = false;
    for (const point of unresolved) {
      if (result.has(point.label)) continue;
      const a = result.get(point.inputs[0]);
      const b = result.get(point.inputs[1]);
      if (a === undefined || b === undefined) continue;
      result.set(point.label, geometryPoint((a.X + b.X) / 2, (a.Y + b.Y) / 2));
      changed = true;
    }
    if (!changed) break;
  }
  return result;
}

export function constructionPlacement(model: GeometryConstruction, width: number, height: number): Matrix3x2 {
  const points = Array.from(readPoints(model).values());
  let left = points[0]?.X ?? 0;
  let right = left;
  let top = points[0]?.Y ?? 0;
  let bottom = top;
  for (const point of points) {
    left = Math.min(left, point.X);
    right = Math.max(right, point.X);
    top = Math.max(top, point.Y);
    bottom = Math.min(bottom, point.Y);
  }
  const scale = Math.min(width * 0.50 / Math.max(4, right - left), height * 0.50 / Math.max(4, top - bottom));
  return new Matrix3x2(scale, 0, 0, -scale, width / 2 - (left + right) / 2 * scale,
    height / 2 + (top + bottom) / 2 * scale);
}

export function constructionStrokes(model: GeometryConstruction, placement: Matrix3x2,
  attributes: StrokeAttributes, group: string): InkStroke[] {
  const points = readPoints(model);
  const saved: GeometryConstruction = { points: model.points, shapes: model.shapes, skipped: model.skipped,
    placement: matrixToArray(placement) };
  const definition = JSON.stringify(saved);
  if (definition.length > 16000) throw new Error('构造对象超出文稿保存上限');
  const source = { GroupId: group, Provider: GEOMETRY_PROVIDER, Definition: definition };
  const strokes: InkStroke[] = [];
  const add = (path: InkPoint[]): void => {
    if (path.length === 0) return;
    const stroke = new InkStroke(attributes.clone());
    stroke.IsRecognizedShape = true;
    stroke.ShapeSource = source;
    stroke.restorePoints(path.map((point: InkPoint): InkPoint => {
      const position = transformPointByMatrix(placement, point.X, point.Y);
      return new InkPoint(position.X, position.Y, 0.5, attributes.BaseWidth);
    }));
    strokes.push(stroke);
  };
  const segments = new Map<string, InkPoint[]>();
  const extent = Math.max(8, ...Array.from(points.values()).map((point: InkPoint): number => Math.hypot(point.X, point.Y))) * 2;
  for (const shape of model.shapes) {
    const a = points.get(shape.inputs[0]);
    const b = points.get(shape.inputs[1]);
    if (a === undefined) continue;
    let path: InkPoint[] = [];
    if (shape.kind === 'parallel' || shape.kind === 'perpendicular') {
      const base = segments.get(shape.inputs[1]);
      if (base === undefined) continue;
      const dx = base[1].X - base[0].X;
      const dy = base[1].Y - base[0].Y;
      path = extendedLine(a, shape.kind === 'parallel' ? dx : -dy, shape.kind === 'parallel' ? dy : dx, extent, false);
    } else if (b !== undefined) {
      if (shape.kind === 'circle') {
        const radius = Math.hypot(b.X - a.X, b.Y - a.Y);
        for (let index = 0; index <= 96; index++) {
          const angle = Math.PI * 2 * index / 96;
          path.push(geometryPoint(a.X + radius * Math.cos(angle), a.Y + radius * Math.sin(angle)));
        }
      } else if (shape.kind === 'line' || shape.kind === 'ray') {
        path = extendedLine(a, b.X - a.X, b.Y - a.Y, extent, shape.kind === 'ray');
      } else {
        for (const label of shape.inputs) {
          const point = points.get(label);
          if (point !== undefined) path.push(point);
        }
        if (shape.kind === 'polygon' && path.length >= 3) path.push(path[0]);
      }
    } else if (shape.kind === 'circle') {
      const radius = Number(shape.inputs[1]);
      if (Number.isFinite(radius) && radius > 0) {
        for (let index = 0; index <= 96; index++) {
          const angle = Math.PI * 2 * index / 96;
          path.push(geometryPoint(a.X + radius * Math.cos(angle), a.Y + radius * Math.sin(angle)));
        }
      }
    }
    if (path.length >= 2) {
      segments.set(shape.label, path);
      if (shape.visible) add(path);
    }
  }
  for (const point of model.points) {
    const coordinate = points.get(point.label);
    if (point.visible && coordinate !== undefined) add([coordinate]);
  }
  return strokes;
}

function extendedLine(origin: InkPoint, dx: number, dy: number, extent: number, ray: boolean): InkPoint[] {
  const length = Math.hypot(dx, dy);
  if (length < 1e-8) return [];
  const x = dx / length * extent;
  const y = dy / length * extent;
  return [ray ? origin : geometryPoint(origin.X - x, origin.Y - y), geometryPoint(origin.X + x, origin.Y + y)];
}
