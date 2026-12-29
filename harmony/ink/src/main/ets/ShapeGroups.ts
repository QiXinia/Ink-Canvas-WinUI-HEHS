// @parity src/InkCanvas.Core/Shapes/ShapeDefinition.cs
// @parity src/InkCanvas.Core/Ink/ShapeSource.cs
import { util } from '@kit.ArkTS';
import { InkStroke, ShapeKind, isGridShape, matrixFromArray, matrixToArray, multiplyMatrix } from '@inkcanvas/core';
import type { ShapeSourceData, GridShapeOptions, Matrix3x2 } from '@inkcanvas/core';

const PROVIDER: string = 'inkcanvas.shape';
const MAX_DEFINITION: number = 65536;
export enum Construction { Bounds = 0, Solid = 1, Hyperbola = 2, Contours = 4 }

interface GridData {
  Spacing: number;
  Rows: number;
  Columns: number;
  Rings: number;
  Sectors: number;
}

interface Geometry {
  Kind: number;
  Construction: number;
  Parameters: number[];
  Transform: number[];
  Vertices: number[];
  GridOptions?: GridData;
  IsFill?: boolean;
  FillContourLengths?: number[];
}

export function fallbackGroupId(): string {
  return util.generateRandomUUID();
}

function sourceWithData(source: ShapeSourceData, groupId: string, definition: string): ShapeSourceData {
  return { GroupId: groupId, Provider: source.Provider, Definition: definition,
    FilledContourLengths: source.FilledContourLengths?.slice() };
}

function readGeometry(source: ShapeSourceData): Geometry | null {
  if (source.Provider !== PROVIDER || !source.Definition || source.Definition.length > MAX_DEFINITION) return null;
  try {
    const data = JSON.parse(source.Definition) as Geometry;
    if (data === null || !Number.isInteger(data.Kind) || !Number.isInteger(data.Construction)
      || !Array.isArray(data.Parameters) || data.Parameters.length < 4) return null;
    return data;
  } catch (_) {
    // A malformed or newer payload must not prevent display and selection of the original points.
    return null;
  }
}

export function transformGeometry(stroke: InkStroke, delta: Matrix3x2): void {
  const source = stroke.ShapeSource;
  if (!source) return;
  const data = readGeometry(source);
  if (!data || data.Construction === Construction.Contours) return;
  const matrix = data.Transform ?? [1, 0, 0, 1, 0, 0];
  if (!Array.isArray(matrix) || matrix.length !== 6 || !matrix.every((v: number) => Number.isFinite(v))) return;
  const next = matrixToArray(multiplyMatrix(matrixFromArray(matrix), delta));
  if (!next.every((v: number) => Number.isFinite(v)) || Math.abs(next[0] * next[3] - next[1] * next[2]) <= 1e-8) return;
  data.Transform = next;
  // Some third-party definitions contain nested extension metadata. Preserve the original if it
  // cannot be encoded safely. The transformed stroke points are still available to the reader.
  try {
    const definition = JSON.stringify(data);
    if (definition.length <= MAX_DEFINITION) stroke.ShapeSource = sourceWithData(source, source.GroupId, definition);
  } catch (_) {
    return;
  }
}

export function attachGeometry(strokes: InkStroke[], id: string, kind: ShapeKind, construction: Construction,
  parameters: number[], grid?: GridShapeOptions): void {
  if (!strokes.length || !parameters.every((v: number) => Number.isFinite(v))) return;
  const data: Geometry = { Kind: kind, Construction: construction, Parameters: parameters,
    Transform: [1, 0, 0, 1, 0, 0], Vertices: [] };
  if (construction === Construction.Bounds) {
    if (kind === ShapeKind.Polygon || kind === ShapeKind.Rectangle || kind === ShapeKind.RectangleFromCenter ||
      kind === ShapeKind.Square || kind === ShapeKind.Triangle || kind === ShapeKind.RightTriangle ||
      kind === ShapeKind.Diamond || kind === ShapeKind.Parallelogram || kind === ShapeKind.Trapezoid) {
      const points = strokes[0].Points;
      for (let i = 0; i + 1 < points.length; i++) data.Vertices.push(points[i].X, points[i].Y);
      if (kind === ShapeKind.Polygon && points.length >= 4) {
        data.Parameters = [points[0].X, points[0].Y, points[2].X, points[2].Y];
      }
    }
    if (grid && isGridShape(kind)) {
      data.GridOptions = { Spacing: grid.spacing, Rows: grid.rows, Columns: grid.columns, Rings: grid.rings, Sectors: grid.sectors };
    }
  }
  const source: ShapeSourceData = { GroupId: id, Provider: PROVIDER, Definition: JSON.stringify(data) };
  for (const stroke of strokes) stroke.ShapeSource = source;
}

function shapeKey(stroke: InkStroke, geometryOnly: boolean = false): string {
  const source = stroke.ShapeSource;
  if (!source || !source.GroupId || source.GroupId.length > 128 || !source.Provider || source.Provider.length > 256
    || (geometryOnly && source.Provider !== PROVIDER)) return '';
  return stroke.InkLayerIndex + ':' + source.Provider.length + ':' + source.Provider + ':' + source.GroupId;
}

export function oneLogicalStroke(strokes: InkStroke[]): boolean {
  if (strokes.length <= 1) return strokes.length === 1;
  const first = shapeKey(strokes[0]);
  return first !== '' && strokes.every((stroke: InkStroke) => shapeKey(stroke) === first);
}

// Keep document order, including fills and partially erased fragments. Never cross layers or providers.
export function expandGroups(all: InkStroke[], hits: InkStroke[], geometryOnly: boolean = false,
  requireAll: boolean = false): InkStroke[] {
  const groups = new Set<string>();
  for (const stroke of hits) {
    const key = shapeKey(stroke, geometryOnly);
    if (key) groups.add(key);
  }
  if (!groups.size) return hits;
  const direct = new Set<InkStroke>(hits);
  if (requireAll) {
    for (const stroke of all) {
      if (!direct.has(stroke)) groups.delete(shapeKey(stroke, geometryOnly));
    }
    return hits.filter((stroke: InkStroke) => {
      const key = shapeKey(stroke, geometryOnly);
      return !key || groups.has(key);
    });
  }
  return all.filter((stroke: InkStroke) => direct.has(stroke) || groups.has(shapeKey(stroke, geometryOnly)));
}

export function rekeyClones(clones: InkStroke[], nextId: () => string): void {
  const ids = new Map<string, string>();
  for (const clone of clones) {
    const key = shapeKey(clone);
    const source = clone.ShapeSource;
    if (!key || !source) continue;
    let id = ids.get(key);
    if (!id) {
      id = nextId();
      ids.set(key, id);
    }
    clone.ShapeSource = sourceWithData(source, id, source.Definition);
  }
}

// A cut changes the construction of the whole figure. Make copies for untouched siblings so that
// undo restores both their original identity and the editable Windows definition.
export function detachCutGeometry(before: InkStroke[], after: InkStroke[]): boolean {
  const remaining = new Set<InkStroke>(after);
  const cut = new Set<string>();
  for (const stroke of before) {
    if (remaining.has(stroke)) continue;
    const key = shapeKey(stroke, true);
    if (key) cut.add(key);
  }
  if (!cut.size) return false;
  let changed = false;
  for (let i = 0; i < after.length; i++) {
    const stroke = after[i];
    const source = stroke.ShapeSource;
    if (!source || !cut.has(shapeKey(stroke, true))) continue;
    const data = readGeometry(source);
    if (!data || data.Construction === Construction.Contours) continue;
    const contours: Geometry = { Kind: data.Kind, Construction: Construction.Contours,
      Parameters: [0, 0, 0, 0], Transform: [1, 0, 0, 1, 0, 0], Vertices: [],
      IsFill: data.IsFill, FillContourLengths: data.FillContourLengths };
    const replacement = stroke.clone();
    replacement.ShapeSource = sourceWithData(source, source.GroupId, JSON.stringify(contours));
    after[i] = replacement;
    changed = true;
  }
  return changed;
}
