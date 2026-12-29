// @parity src/InkCanvas.Ink/Rendering/InkSceneRenderer.cs
// 纯逻辑场景构建：把文档/活动笔画/选区转换为渲染命令（轮廓由 core 生成）。
import {
  InkStroke,
  InkDocument,
  WASH_CHUNK, usesInkWash, washKey, extendWashArcs, buildWashChunk,
  Matrix3x2,
  matrixToArray,
  InkPoint,
  InkColor,
  PenNib,
  StrokeAttributes,
  buildUnionContours,
  invertMatrix,
  transformPointByMatrix
} from '@inkcanvas/core';
import type { InkWashChunk } from '@inkcanvas/core';
import { InkScene } from './Renderer';
import type { DrawCommand, HandlePoint, LiveInkChunk, LiveInkFrame, SelectionOverlay } from './Renderer';

const LIVE_CHUNK_SEGMENTS = 32;

export interface SceneStrokeInput {
  BaseWidth: number;
  ColorPacked: number;
  IsHighlighter: boolean;
  HighlighterAlpha: number;
  TaperKind: number;
  Points: ScenePointInput[];
}

export interface ScenePointInput {
  X: number;
  Y: number;
  Width: number;
}

export interface SceneSelectionInput {
  Left: number;
  Top: number;
  Right: number;
  Bottom: number;
  RotationRadians: number;
  ScreenHandles?: HandlePoint[];
}

function buildStroke(input: SceneStrokeInput): InkStroke {
  const attributes = new StrokeAttributes();
  attributes.BaseWidth = input.BaseWidth;
  attributes.Color = InkColor.fromPackedArgb(input.ColorPacked);
  attributes.IsHighlighter = input.IsHighlighter;
  attributes.HighlighterAlpha = input.HighlighterAlpha;
  attributes.TaperKind = input.TaperKind;
  const stroke = new InkStroke(attributes);
  const points: InkPoint[] = [];
  for (let i = 0; i < input.Points.length; i++) {
    const p = input.Points[i];
    points.push(new InkPoint(p.X, p.Y, 0.5, p.Width, 0));
  }
  stroke.restorePoints(points);
  return stroke;
}

function commandFor(stroke: InkStroke, smooth: boolean = false): DrawCommand {
  return {
    Contours: strokeContours(stroke, smooth ? smoothRenderPoints(stroke.Points) : stroke.Points),
    Color: stroke.Attributes.effectiveColor().packedArgb()
  };
}

function strokeContours(stroke: InkStroke, points: InkPoint[]): number[][] {
  const filled = stroke.ShapeSource?.FilledContourLengths;
  if (filled !== undefined && filled.length > 0) {
    const contours: number[][] = [];
    let index = 0;
    for (const count of filled) {
      if (!Number.isInteger(count) || count < 3 || count > points.length - index) break;
      const contour: number[] = [];
      for (let end = index + count; index < end; index++) contour.push(points[index].X, points[index].Y);
      contours.push(contour);
    }
    if (index === points.length && contours.length === filled.length) return contours;
  }
  if (stroke.Attributes.Nib === PenNib.Round) return buildUnionContours(points);
  const nib = stroke.Attributes.nibTransform();
  const inverse = invertMatrix(nib);
  const contours = buildUnionContours(points.map((point: InkPoint) => {
    const local = transformPointByMatrix(inverse, point.X, point.Y);
    return new InkPoint(local.X, local.Y, point.Pressure, point.Width);
  }));
  for (const contour of contours) {
    for (let k = 0; k + 1 < contour.length; k += 2) {
      const point = transformPointByMatrix(nib, contour[k], contour[k + 1]);
      contour[k] = point.X;
      contour[k + 1] = point.Y;
    }
  }
  return contours;
}

// Interpolation belongs to rendering. The controller keeps the sampled points and their original widths.
export function smoothRenderPoints(points: InkPoint[]): InkPoint[] {
  if (points.length < 3) return points;
  return smoothRange(points, 0, points.length - 1);
}

function smoothRange(points: InkPoint[], first: number, end: number): InkPoint[] {
  const result: InkPoint[] = [points[first]];
  for (let i = first; i < end; i++) {
    const a = points[i];
    const b = points[i + 1];
    const before = points[Math.max(0, i - 1)];
    const after = points[Math.min(points.length - 1, i + 2)];
    const length = Math.hypot(b.X - a.X, b.Y - a.Y);
    if (length > 1.5) {
      // Bound the tangents by the segment length so irregular spacing cannot create large excursions.
      const startLimit = Math.min(0.5, length / Math.max(length, Math.hypot(b.X - before.X, b.Y - before.Y)));
      const endLimit = Math.min(0.5, length / Math.max(length, Math.hypot(after.X - a.X, after.Y - a.Y)));
      for (let step = 1; step < 3; step++) {
        const t = step / 3;
        const t2 = t * t;
        const t3 = t2 * t;
        const start = t3 - 2 * t2 + t;
        const end = t3 - t2;
        const mix = 3 * t2 - 2 * t3;
        result.push(new InkPoint(
          a.X + (b.X - a.X) * mix + start * (b.X - before.X) * startLimit + end * (after.X - a.X) * endLimit,
          a.Y + (b.Y - a.Y) * mix + start * (b.Y - before.Y) * startLimit + end * (after.Y - a.Y) * endLimit,
          0.5, a.Width + (b.Width - a.Width) * t
        ));
      }
    }
    result.push(b);
  }
  return result;
}

// Limit the additional paper-grain geometry for unusually large imported strokes.
// The standard pressure outline remains available when the detail budget is exceeded.
function washFits(arcs: number[]): boolean {
  return arcs.length > 1 && arcs[arcs.length - 1] > 0.0001 &&
    arcs.length + arcs[arcs.length - 1] / 3 <= 18000;
}

function washCommand(stroke: InkStroke, preview: Matrix3x2 | null): DrawCommand | null {
  const arcs: number[] = [];
  extendWashArcs(stroke.Points, arcs);
  if (!washFits(arcs)) return null;
  const parts: InkWashChunk[] = [];
  const contours: number[][] = [];
  const bounds: number[] = [Infinity, Infinity, -Infinity, -Infinity];
  for (let first = 0; first < stroke.Count - 1; first += WASH_CHUNK) {
    const chunk = buildWashChunk(stroke, stroke.Points, arcs, first, Math.min(stroke.Count - 1, first + WASH_CHUNK));
    if (preview !== null) {
      chunk.bounds = [Infinity, Infinity, -Infinity, -Infinity];
      for (const layer of chunk.layers.concat([chunk.cutouts])) {
        for (const path of layer) {
          for (let i = 0; i < path.length; i += 2) {
            const p = transformPointByMatrix(preview, path[i], path[i + 1]);
            path[i] = p.X;
            path[i + 1] = p.Y;
            chunk.bounds[0] = Math.min(chunk.bounds[0], p.X);
            chunk.bounds[1] = Math.min(chunk.bounds[1], p.Y);
            chunk.bounds[2] = Math.max(chunk.bounds[2], p.X);
            chunk.bounds[3] = Math.max(chunk.bounds[3], p.Y);
          }
        }
      }
    }
    parts.push(chunk);
    bounds[0] = Math.min(bounds[0], chunk.bounds[0]);
    bounds[1] = Math.min(bounds[1], chunk.bounds[1]);
    bounds[2] = Math.max(bounds[2], chunk.bounds[2]);
    bounds[3] = Math.max(bounds[3], chunk.bounds[3]);
    for (const layer of chunk.layers) {
      for (const contour of layer) contours.push(contour);
    }
  }
  return { Contours: contours, Color: stroke.Attributes.effectiveColor().packedArgb(), Wash: parts, Bounds: bounds };
}

function pointEnvelope(points: InkPoint[]): number[] | undefined {
  if (points.length === 0) return undefined;
  let left = Infinity;
  let top = Infinity;
  let right = -Infinity;
  let bottom = -Infinity;
  let radius = 0.25;
  for (const point of points) {
    left = Math.min(left, point.X);
    top = Math.min(top, point.Y);
    right = Math.max(right, point.X);
    bottom = Math.max(bottom, point.Y);
    radius = Math.max(radius, point.Width * 0.5);
  }
  // Each segment stays inside its endpoint caps. The ellipse nib compresses one axis before rotation.
  return [left - radius, top - radius, right + radius, bottom + radius];
}

export function sceneCommandForStroke(stroke: InkStroke, smooth: boolean = false,
  preview: Matrix3x2 | null = null): DrawCommand {
  if (usesInkWash(stroke)) {
    const wash = washCommand(stroke, preview);
    if (wash !== null) return wash;
  }
  let points = stroke.Points;
  if (preview !== null) {
    points = points.map((point: InkPoint) => {
      const position = transformPointByMatrix(preview, point.X, point.Y);
      return new InkPoint(position.X, position.Y, point.Pressure, point.Width);
    });
  }
  if (smooth && !stroke.IsRecognizedShape && stroke.ShapeSource === null) points = smoothRenderPoints(points);
  return { Contours: strokeContours(stroke, points), Color: stroke.Attributes.effectiveColor().packedArgb(), Bounds: pointEnvelope(points) };
}

export class LiveStrokeCommands {
  private stroke: InkStroke | null = null;
  private version: number = -1;
  private count: number = 0;
  private points: InkPoint[] | null = null;
  private brush: string = '';
  private stable: LiveInkChunk[] = [];
  private arcs: number[] = [];
  private frame: LiveInkFrame | null = null;

  get(stroke: InkStroke | null, smooth: boolean): LiveInkFrame | null {
    if (stroke === null || stroke.Count === 0) {
      this.stroke = null;
      this.points = null;
      this.arcs = [];
      this.stable = [];
      this.frame = null;
      return null;
    }
    smooth = smooth && !stroke.IsRecognizedShape && stroke.ShapeSource === null;
    const attributes = stroke.Attributes;
    const brush = attributes.Nib + '|' + attributes.NibRotation + '|' + attributes.BaseWidth + '|' +
      stroke.TaperKind + '|' + smooth + '|' + stroke.IsCompleted + '|' + washKey(stroke);
    const color = attributes.effectiveColor().packedArgb();
    if (this.stroke !== stroke || this.points !== stroke.Points || this.brush !== brush ||
      stroke.GeometryVersion - this.version !== stroke.Count - this.count || stroke.Count < this.count) {
      this.stable = [];
      this.arcs = [];
      this.frame = null;
    }
    if (this.frame !== null && this.version === stroke.GeometryVersion && this.frame.Color === color) {
      return this.frame;
    }
    const last = stroke.Count - 1;
    if (usesInkWash(stroke)) extendWashArcs(stroke.Points, this.arcs);
    const wash = usesInkWash(stroke) && washFits(this.arcs);
    if (this.stable.length && (this.stable[0].Wash !== undefined) !== wash) this.stable = [];
    // Leave both the variable exit taper and the spline's final tangent in the moving tail.
    const stableEnd = Math.min(stroke.StablePointCount - 1, last - (wash ? 2 : (smooth ? 1 : 0)));
    const stableArc = wash ? this.arcs[last] - Math.max(24, attributes.BaseWidth * 1.6) : 0;
    const step = wash ? WASH_CHUNK : LIVE_CHUNK_SEGMENTS;
    let start = this.stable.length * step;
    while (start + step <= stableEnd && (!wash || this.arcs[start + step] <= stableArc)) {
      this.stable.push(this.chunk(stroke, smooth, start, start + step, wash));
      start += step;
    }
    const chunks = this.stable.slice();
    if (last === 0) chunks.push(this.chunk(stroke, smooth, 0, 0, false));
    while (start < last) {
      const end = wash ? Math.min(last, start + step) : last;
      chunks.push(this.chunk(stroke, smooth, start, end, wash));
      start = end;
    }
    this.stroke = stroke;
    this.points = stroke.Points;
    this.version = stroke.GeometryVersion;
    this.count = stroke.Count;
    this.brush = brush;
    this.frame = { Chunks: chunks, Color: color };
    return this.frame;
  }

  private chunk(stroke: InkStroke, smooth: boolean, first: number, end: number, wash: boolean): LiveInkChunk {
    if (wash) {
      const part = buildWashChunk(stroke, stroke.Points, this.arcs, first, end);
      return { Contours: part.layers[0], Bounds: part.bounds, Wash: part };
    }
    const points = smooth && stroke.Count >= 3
      ? smoothRange(stroke.Points, first, end) : stroke.Points.slice(first, end + 1);
    const contours = strokeContours(stroke, points);
    const bounds = [Infinity, Infinity, -Infinity, -Infinity];
    for (const contour of contours) {
      for (let i = 0; i + 1 < contour.length; i += 2) {
        bounds[0] = Math.min(bounds[0], contour[i]);
        bounds[1] = Math.min(bounds[1], contour[i + 1]);
        bounds[2] = Math.max(bounds[2], contour[i]);
        bounds[3] = Math.max(bounds[3], contour[i + 1]);
      }
    }
    return { Contours: contours, Bounds: bounds };
  }
}

interface CachedStrokeCommand {
  key: string;
  command: DrawCommand;
}

export class CommittedStrokeCommands {
  private entries: Map<InkStroke, CachedStrokeCommand> = new Map<InkStroke, CachedStrokeCommand>();
  private document: InkDocument | null = null;
  private version: number = -1;
  private layerVersion: number = -1;
  private orderedLayerCount: number = 0;
  private orderedSmooth: boolean = false;
  private orderedOffset: string = '';
  private ordered: DrawCommand[] | null = null;

  forDocument(document: InkDocument, smooth: boolean, layerVersion: number, offset: Matrix3x2 | null = null): DrawCommand[] {
    this.updateDocument(document);
    const offsetKey = offset === null ? '' : matrixToArray(offset).join(',');
    if (this.ordered !== null && this.orderedSmooth === smooth && this.layerVersion === layerVersion &&
      this.orderedLayerCount === document.InkLayerCount && this.orderedOffset === offsetKey) return this.ordered;
    let strokes = document.Strokes;
    if (document.InkLayerCount > 1) {
      strokes = strokes.slice().sort((a: InkStroke, b: InkStroke) =>
        a.InkLayerIndex - b.InkLayerIndex || (a.LayerOrder ?? Number.MAX_SAFE_INTEGER) -
        (b.LayerOrder ?? Number.MAX_SAFE_INTEGER));
    }
    this.ordered = strokes.map((stroke: InkStroke) => this.get(stroke, smooth, offset));
    this.orderedLayerCount = document.InkLayerCount;
    this.orderedSmooth = smooth;
    this.orderedOffset = offsetKey;
    this.layerVersion = layerVersion;
    return this.ordered;
  }

  updateDocument(document: InkDocument): void {
    if (document !== this.document) {
      this.entries.clear();
      this.document = document;
    } else if (document.Version === this.version) {
      return;
    } else {
      const present = new Set<InkStroke>(document.Strokes);
      this.entries.forEach((entry: CachedStrokeCommand, stroke: InkStroke) => {
        if (!present.has(stroke)) {
          this.entries.delete(stroke);
        }
      });
    }
    this.ordered = null;
    this.version = document.Version;
  }

  get(stroke: InkStroke, smooth: boolean, preview: Matrix3x2 | null = null): DrawCommand {
    const attr = stroke.Attributes;
    const key = stroke.GeometryVersion + '|' + attr.BaseWidth + '|' + attr.Color.packedArgb() + '|'
      + attr.IsHighlighter + '|' + attr.HighlighterAlpha + '|' + attr.TaperKind + '|' + attr.Nib + '|' + attr.NibRotation + '|'
      + washKey(stroke) + '|' + smooth + '|' + stroke.IsRecognizedShape + '|' + (stroke.ShapeSource !== null) + '|'
      + (preview === null ? '' : matrixToArray(preview).join(','));
    const existing = this.entries.get(stroke);
    if (existing !== undefined && existing.key === key) {
      return existing.command;
    }
    const command = sceneCommandForStroke(stroke, smooth, preview);
    this.entries.set(stroke, { key: key, command: command });
    return command;
  }
}

export function buildScene(
  committed: SceneStrokeInput[],
  active: SceneStrokeInput | null,
  selection: SceneSelectionInput | null,
  view?: number[],
  preview?: SceneStrokeInput[],
  marquee?: number[] | null
): InkScene {
  const commands = committed.map((input: SceneStrokeInput) => commandFor(buildStroke(input)));
  const live = active === null ? null : commandFor(buildStroke(active));
  const previewCommands = preview?.map((input: SceneStrokeInput) => commandFor(buildStroke(input)));
  return buildSceneFromCommands(commands, live, selection, view, previewCommands, marquee);
}

export function buildSceneFromCommands(
  committed: DrawCommand[],
  active: DrawCommand | null,
  selection: SceneSelectionInput | null,
  view?: number[],
  preview?: DrawCommand[],
  marquee?: number[] | null
): InkScene {
  const scene = new InkScene();
  if (view !== undefined && view.length === 6) {
    scene.View = view;
  }
  scene.Committed = committed;
  scene.Active = active;
  if (preview !== undefined) {
    scene.Preview = preview;
  }
  if (marquee !== null && marquee !== undefined && marquee.length === 4) {
    scene.Marquee = marquee.slice();
  }
  if (selection !== null) {
    const handles: HandlePoint[] = [
      { X: selection.Left, Y: selection.Top },
      { X: selection.Right, Y: selection.Top },
      { X: selection.Right, Y: selection.Bottom },
      { X: selection.Left, Y: selection.Bottom },
      { X: (selection.Left + selection.Right) / 2, Y: selection.Top - 28 }
    ];
    scene.Selection = {
      Bounds: [selection.Left, selection.Top, selection.Right, selection.Bottom],
      RotationRadians: selection.RotationRadians,
      Handles: selection.ScreenHandles ?? handles,
      ScreenSpace: selection.ScreenHandles !== undefined
    };
  }
  return scene;
}

export interface SceneSummaryResult {
  Committed: { Contours: number; Color: number }[];
  Active: { Contours: number; Color: number } | null;
  Selection: { HandleCount: number; Bounds: number[] } | null;
}

export function sceneSummary(
  committed: SceneStrokeInput[],
  active: SceneStrokeInput | null,
  selection: SceneSelectionInput | null
): SceneSummaryResult {
  const scene = buildScene(committed, active, selection);
  const result: SceneSummaryResult = {
    Committed: [],
    Active: null,
    Selection: null
  };
  for (let i = 0; i < scene.Committed.length; i++) {
    result.Committed.push({ Contours: scene.Committed[i].Contours.length, Color: scene.Committed[i].Color });
  }
  if (scene.Active !== null) {
    result.Active = { Contours: scene.Active.Contours.length, Color: scene.Active.Color };
  }
  if (scene.Selection !== null) {
    result.Selection = { HandleCount: scene.Selection.Handles.length, Bounds: scene.Selection.Bounds };
  }
  return result;
}
