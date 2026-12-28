import { InkColor, InkPoint, InkStroke, Matrix3x2, StrokeAttributes, TaperKind, matrixFromArray, matrixToArray,
  multiplyMatrix, t, transformPointByMatrix } from '@inkcanvas/core';
import type { ShapeSourceData } from '@inkcanvas/core';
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
  if (model.labelScale !== undefined && (!Number.isFinite(model.labelScale) ||
    model.labelScale < 0.01 || model.labelScale > 100)) throw invalid;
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

export function constructionShapePaths(path: ConstructionPath, extent: number): InkPoint[][] {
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
    for (const part of constructionShapePaths(path, extent)) paths.push(part);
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
    placement: matrixToArray(placement), labelScale: model.labelScale };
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

type ConstructionLabel = (text: string, left: number, top: number, scale: number) => InkPoint[][];

function fillConstructionContours(contours: InkPoint[][], color: InkColor, source: ShapeSourceData): InkStroke {
  const attributes = new StrokeAttributes();
  attributes.Color = color;
  attributes.TaperKind = TaperKind.None;
  attributes.BaseWidth = 1;
  const stroke = new InkStroke(attributes);
  stroke.IsRecognizedShape = true;
  stroke.ShapeSource = { GroupId: source.GroupId, Provider: source.Provider, Definition: source.Definition,
    FilledContourLengths: contours.map((contour: InkPoint[]) => contour.length) };
  const points: InkPoint[] = [];
  for (const contour of contours) for (const point of contour) points.push(point);
  stroke.restorePoints(points);
  stroke.complete();
  return stroke;
}

export function constructionBoardStrokes(model: GeometryConstruction, placement: Matrix3x2, group: string,
  paper: string, scale: number, labelContours: ConstructionLabel): InkStroke[] {
  const rgb = Number.parseInt(paper.slice(-6), 16);
  const dark = (((rgb >> 16) & 255) * 0.2126 + ((rgb >> 8) & 255) * 0.7152 + (rgb & 255) * 0.0722) < 135;
  const labelScale = model.labelScale ?? Math.max(0.01, Math.min(100, scale));
  const styled: GeometryConstruction = { points: model.points, shapes: model.shapes, skipped: model.skipped,
    placement: model.placement, labelScale };
  const line = new StrokeAttributes();
  line.Color = InkColor.fromPackedArgb(dark ? 0xFFE1EEFF : 0xFF20354F);
  line.TaperKind = TaperKind.None;
  line.BaseWidth = Math.max(0.2, 2.2 * labelScale);
  const outlines = constructionStrokes(styled, placement, line, group);
  const source = outlines[0]?.ShapeSource;
  if (!source) return outlines;
  const solution = solveConstruction(styled);
  const fills: InkStroke[] = [];
  const labels: InkStroke[] = [];
  const fillColor = InkColor.fromPackedArgb(dark ? 0x4456ACFF : 0x230067C0);
  for (const shape of styled.shapes) {
    const path = solution.paths.get(shape.label);
    if (!shape.visible || path?.kind !== 'polygon') continue;
    const contour = path.vertices.map((point: InkPoint) => {
      const p = transformPointByMatrix(placement, point.X, point.Y);
      return new InkPoint(p.X, p.Y, 0.5, 1);
    });
    fills.push(fillConstructionContours([contour], fillColor, source));
  }
  const points = styled.points.filter(point => point.visible && solution.points.has(point.label));
  let index = outlines.length - points.length;
  let labelVertices = 0;
  for (const point of points) {
    const marker = outlines[index++];
    const accent = InkColor.fromPackedArgb(point.inputs.length === 0 ? (dark ? 0xFF86CAFF : 0xFF0067C0) :
      (dark ? 0xFF70ECD7 : 0xFF08786F));
    marker.Attributes.Color = accent;
    marker.setBaseWidth(Math.max(0.4, 7 * labelScale));
    const origin = marker.Points[0];
    const contours = labelContours(point.label, origin.X + 7 * labelScale, origin.Y - 18 * labelScale, labelScale);
    for (const contour of contours) labelVertices += contour.length;
    if (labelVertices > 100000) throw new Error(t('modules.geometry.constructionShapes.tooManyVertices'));
    if (contours.length) labels.push(fillConstructionContours(contours, accent, source));
  }
  return fills.concat(outlines, labels);
}
