// @parity src/InkCanvas.Core/Ink/InkDocument.cs
import { InkStroke, Rect } from './InkStroke';
import type { StrokePointInput } from './InkStroke';
import { StrokeAttributes } from './StrokeAttributes';
import { InkPoint } from './InkPoint';
import {
  Matrix3x2,
  identityMatrix,
  transformPointByMatrix,
  Point2
} from '../math/Matrix3x2';

export class InkDocument {
  private strokes: InkStroke[] = [];
  private version: number = 0;
  private layerCount: number = 1;

  get InkLayerCount(): number {
    return this.layerCount;
  }

  restoreInkLayers(count: number): void {
    this.layerCount = Math.min(64, Math.max(1, Math.trunc(count)));
    for (const stroke of this.strokes) {
      this.includeLayer(stroke);
    }
  }

  private includeLayer(stroke: InkStroke): void {
    this.layerCount = Math.max(this.layerCount, stroke.InkLayerIndex + 1);
  }

  get Strokes(): InkStroke[] {
    return this.strokes;
  }

  get Version(): number {
    return this.version;
  }

  private bump(): void {
    this.version += 1;
  }

  get Count(): number {
    return this.strokes.length;
  }

  add(stroke: InkStroke): void {
    if (stroke === null) {
      return;
    }
    this.strokes.push(stroke);
    this.includeLayer(stroke);
    this.bump();
  }

  addRange(strokes: InkStroke[]): void {
    let any = false;
    for (let i = 0; i < strokes.length; i++) {
      if (strokes[i] !== null) {
        this.strokes.push(strokes[i]);
        this.includeLayer(strokes[i]);
        any = true;
      }
    }
    if (any) {
      this.bump();
    }
  }

  remove(stroke: InkStroke): boolean {
    const index = this.strokes.indexOf(stroke);
    if (index < 0) {
      return false;
    }
    this.strokes.splice(index, 1);
    this.bump();
    return true;
  }

  removeAll(strokes: InkStroke[]): number {
    if (strokes.length === 0) return 0;
    if (strokes.length === 1) return this.remove(strokes[0]) ? 1 : 0;
    const counts = new Map<InkStroke, number>();
    for (const stroke of strokes) counts.set(stroke, (counts.get(stroke) ?? 0) + 1);
    let kept = 0;
    for (const stroke of this.strokes) {
      const copies = counts.get(stroke) ?? 0;
      if (copies > 0) counts.set(stroke, copies - 1);
      else this.strokes[kept++] = stroke;
    }
    const removed = this.strokes.length - kept;
    if (removed > 0) {
      this.strokes.length = kept;
      this.bump();
    }
    return removed;
  }

  insert(index: number, stroke: InkStroke): void {
    const at = Math.min(Math.max(index, 0), this.strokes.length);
    this.strokes.splice(at, 0, stroke);
    this.includeLayer(stroke);
    this.bump();
  }

  insertRange(entries: { Index: number; Stroke: InkStroke }[]): void {
    if (entries.length === 0) return;
    let previous = -1;
    for (let i = 0; i < entries.length; i++) {
      const index = entries[i].Index;
      if (!Number.isInteger(index) || index <= previous) {
        for (const entry of entries) this.insert(entry.Index, entry.Stroke);
        return;
      }
      previous = index;
    }
    const originalCount = this.strokes.length;
    let read = originalCount - 1;
    let write = originalCount + entries.length - 1;
    // History restores ascending original positions. Shift the surviving strokes only once.
    for (let i = entries.length - 1; i >= 0; i--) {
      const entry = entries[i];
      const position = Math.min(entry.Index, originalCount + i);
      while (write > position) this.strokes[write--] = this.strokes[read--];
      this.strokes[write--] = entry.Stroke;
      this.includeLayer(entry.Stroke);
    }
    this.version += entries.length;
  }

  replace(stroke: InkStroke, replacement: InkStroke[]): boolean {
    const index = this.strokes.indexOf(stroke);
    if (index < 0) {
      return false;
    }
    this.strokes.splice(index, 1);
    for (let i = 0; i < replacement.length; i++) {
      this.strokes.splice(index + i, 0, replacement[i]);
      this.includeLayer(replacement[i]);
    }
    this.bump();
    return true;
  }

  replaceStrokes(replacements: Map<InkStroke, InkStroke>): void {
    if (replacements.size === 0) return;
    let changed = false;
    for (let i = 0; i < this.strokes.length; i++) {
      const replacement = replacements.get(this.strokes[i]);
      if (replacement === undefined) continue;
      this.strokes[i] = replacement;
      this.includeLayer(replacement);
      changed = true;
    }
    if (changed) this.bump();
  }

  clear(): void {
    if (this.strokes.length === 0) {
      return;
    }
    this.strokes = [];
    this.bump();
  }

  bounds(): Rect {
    let result = Rect.empty();
    for (let i = 0; i < this.strokes.length; i++) {
      result = result.union(this.strokes[i].bounds());
    }
    return result;
  }

  hitTestPoint(x: number, y: number, radius: number, layer: number = -1): InkStroke[] {
    const hits: InkStroke[] = [];
    for (let i = 0; i < this.strokes.length; i++) {
      const stroke = this.strokes[i];
      if ((layer >= 0 && stroke.InkLayerIndex !== layer) || !stroke.bounds().inflate(radius).contains(x, y)) {
        continue;
      }
      if (stroke.distanceTo(x, y) <= radius + stroke.Attributes.BaseWidth * 0.5) {
        hits.push(stroke);
      }
    }
    return hits;
  }

  hitTestRect(left: number, top: number, right: number, bottom: number, worldToView: Matrix3x2, layer: number = -1): InkStroke[] {
    const rect = new Rect(left, top, right, bottom);
    const hits: InkStroke[] = [];
    for (let i = 0; i < this.strokes.length; i++) {
      const stroke = this.strokes[i];
      if (layer >= 0 && stroke.InkLayerIndex !== layer) {
        continue;
      }
      const b = stroke.bounds();
      const corners: Point2[] = [
        transformPointByMatrix(worldToView, b.Left, b.Top),
        transformPointByMatrix(worldToView, b.Right, b.Top),
        transformPointByMatrix(worldToView, b.Right, b.Bottom),
        transformPointByMatrix(worldToView, b.Left, b.Bottom)
      ];
      let minX = corners[0].X;
      let minY = corners[0].Y;
      let maxX = minX;
      let maxY = minY;
      for (let c = 1; c < corners.length; c++) {
        minX = Math.min(minX, corners[c].X);
        minY = Math.min(minY, corners[c].Y);
        maxX = Math.max(maxX, corners[c].X);
        maxY = Math.max(maxY, corners[c].Y);
      }
      if (!new Rect(minX, minY, maxX, maxY).intersects(rect)) {
        continue;
      }
      if (stroke.Count === 0) {
        continue;
      }
      let previous = transformPointByMatrix(worldToView, stroke.Points[0].X, stroke.Points[0].Y);
      let hit = rect.contains(previous.X, previous.Y);
      for (let p = 1; !hit && p < stroke.Count; p++) {
        const point = stroke.Points[p];
        const current = transformPointByMatrix(worldToView, point.X, point.Y);
        hit = InkDocument.segmentIntersectsRect(previous.X, previous.Y, current.X, current.Y, rect);
        previous = current;
      }
      if (hit) {
        hits.push(stroke);
      }
    }
    return hits;
  }

  static segmentIntersectsRect(ax: number, ay: number, bx: number, by: number, rect: Rect): boolean {
    let low = 0;
    let high = 1;
    const dx = bx - ax;
    const dy = by - ay;
    const clip = (direction: number, distance: number): boolean => {
      if (Math.abs(direction) < 1e-6) {
        return distance >= 0;
      }
      const t = distance / direction;
      if (direction < 0) {
        low = Math.max(low, t);
      } else {
        high = Math.min(high, t);
      }
      return low <= high;
    };
    return clip(-dx, ax - rect.Left)
      && clip(dx, rect.Right - ax)
      && clip(-dy, ay - rect.Top)
      && clip(dy, rect.Bottom - ay);
  }

  eraseAt(x: number, y: number, radius: number, layer: number = -1): InkStroke[] {
    const hits = this.hitTestPoint(x, y, radius, layer);
    if (hits.length > 0) {
      this.removeAll(hits);
    }
    return hits;
  }

  touch(): void {
    this.bump();
  }

  clone(): InkDocument {
    const copy = new InkDocument();
    copy.restoreInkLayers(this.layerCount);
    for (let i = 0; i < this.strokes.length; i++) {
      copy.add(this.strokes[i].clone());
    }
    return copy;
  }
}

export interface DocumentStrokeInput {
  BaseWidth: number;
  Points: StrokePointInput[];
}

function buildDocument(strokes: DocumentStrokeInput[]): InkDocument {
  const doc = new InkDocument();
  for (let i = 0; i < strokes.length; i++) {
    const input = strokes[i];
    const stroke = new InkStroke(new StrokeAttributes());
    stroke.Attributes.BaseWidth = input.BaseWidth;
    const points: InkPoint[] = [];
    for (let j = 0; j < input.Points.length; j++) {
      const p = input.Points[j];
      points.push(new InkPoint(p.X, p.Y, 0.5, p.Width, 0));
    }
    stroke.restorePoints(points);
    doc.add(stroke);
  }
  return doc;
}

export function documentHitTestPoint(
  strokes: DocumentStrokeInput[],
  x: number,
  y: number,
  radius: number
): number[] {
  const doc = buildDocument(strokes);
  return indexOf(doc.Strokes, doc.hitTestPoint(x, y, radius));
}

export function documentHitTestRect(
  strokes: DocumentStrokeInput[],
  left: number,
  top: number,
  right: number,
  bottom: number
): number[] {
  const doc = buildDocument(strokes);
  return indexOf(doc.Strokes, doc.hitTestRect(left, top, right, bottom, identityMatrix()));
}

export function documentEraseAt(
  strokes: DocumentStrokeInput[],
  x: number,
  y: number,
  radius: number
): DocumentEraseResult {
  const doc = buildDocument(strokes);
  const all = doc.Strokes.slice();
  const hits = doc.eraseAt(x, y, radius);
  return { hits: indexOf(all, hits), remaining: doc.Count };
}

export function documentBounds(strokes: DocumentStrokeInput[]): number[] {
  const b = buildDocument(strokes).bounds();
  return [b.Left, b.Top, b.Right, b.Bottom];
}

export interface DocumentEraseResult {
  hits: number[];
  remaining: number;
}

function indexOf(all: InkStroke[], subset: InkStroke[]): number[] {
  const result: number[] = [];
  for (let i = 0; i < subset.length; i++) {
    const index = all.indexOf(subset[i]);
    if (index >= 0) {
      result.push(index);
    }
  }
  return result;
}
