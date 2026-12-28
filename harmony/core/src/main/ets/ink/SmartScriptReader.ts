// @parity src/InkCanvas.Core/Ink/SmartScriptSession.cs
import { Point2 } from '../math/Matrix3x2';
import { InkPoint } from './InkPoint';
import { InkStroke } from './InkStroke';
import { isRawSmartScriptInk } from './SmartScriptEngine';
import { refineScriptGeometry, scriptInkSegmentsTouch } from './SmartScriptGeometry';

const MAX_READER_POINTS = 256;
const MAX_READER_MOVE = 0.8;
const READER_EDGE = 4;
const MAX_ANNOTATIONS = 4096;
const MAX_ANNOTATION_POINTS = 250000;
const MAX_CONTACT_CHECKS = 30000;

export interface ReaderInkOptions {
  enabled: boolean;
  strength: number;
  width: number;
  height: number;
  straightenStrokes: boolean;
  optimizeCjk: boolean;
}

function mayTouchReaderInk(stroke: InkStroke, existing: InkStroke[]): boolean {
  if (existing.length > MAX_ANNOTATIONS) return true;
  const search = stroke.bounds();
  const points = stroke.Points;
  let remainingPoints = MAX_ANNOTATION_POINTS;
  let remainingChecks = MAX_CONTACT_CHECKS;
  for (const other of existing) {
    if (other === stroke || other.Count === 0) continue;
    // Computing an uncached bounding box also walks the old stroke's points.
    remainingPoints -= other.Count;
    if (remainingPoints < 0) return true;
    const bounds = other.bounds();
    const pad = MAX_READER_MOVE + (stroke.Attributes.BaseWidth + other.Attributes.BaseWidth) * 0.5;
    if (!Number.isFinite(pad)) return true;
    if (search.Left - pad > bounds.Right || search.Right + pad < bounds.Left ||
      search.Top - pad > bounds.Bottom || search.Bottom + pad < bounds.Top) continue;
    const target = other.Points;
    for (let i = 1; i < points.length; i++) {
      const a = points[i - 1];
      const b = points[i];
      for (let j = 0; j < Math.max(1, target.length - 1); j++) {
        if (--remainingChecks < 0) return true;
        const c = target[j];
        const d = target[Math.min(j + 1, target.length - 1)];
        const clearance = (Math.max(a.Width, b.Width, stroke.Attributes.BaseWidth) +
          Math.max(c.Width, d.Width, other.Attributes.BaseWidth)) * 0.5 + MAX_READER_MOVE;
        if (!Number.isFinite(clearance) || scriptInkSegmentsTouch(a, b, c, d, clearance)) return true;
      }
    }
  }
  return false;
}

export function refineReaderPen(stroke: InkStroke, existing: InkStroke[], options: ReaderInkOptions): InkStroke {
  if (!options.enabled || !Number.isFinite(options.width) || !Number.isFinite(options.height) ||
    !Number.isFinite(options.strength) || options.strength <= 0 || !isRawSmartScriptInk(stroke) || stroke.InkWash !== null ||
    stroke.Count < 5 || stroke.Count > MAX_READER_POINTS) return stroke;
  const bounds = stroke.bounds();
  const edge = READER_EDGE + MAX_READER_MOVE;
  if (bounds.Left <= edge || bounds.Top <= edge || bounds.Right >= options.width - edge ||
    bounds.Bottom >= options.height - edge) return stroke;
  const points = stroke.Points;
  const last = points.length - 1;
  let length = 0;
  for (let i = 1; i <= last; i++) length += Math.hypot(points[i].X - points[i - 1].X, points[i].Y - points[i - 1].Y);
  const chord = Math.hypot(points[last].X - points[0].X, points[last].Y - points[0].Y);
  if (!Number.isFinite(length) || length < 8 || length > 220 || (chord > 90 && length <= chord * 1.06)) return stroke;
  if (mayTouchReaderInk(stroke, existing)) return stroke;
  const raw = points.map((point: InkPoint): Point2 => new Point2(point.X, point.Y));
  const proposal = refineScriptGeometry(raw, stroke.Attributes.BaseWidth, Math.min(1, options.strength),
    options.straightenStrokes, options.optimizeCjk);
  const adjusted: InkPoint[] = [];
  let centerX = 0;
  let centerY = 0;
  for (let i = 1; i < last; i++) {
    centerX += proposal[i].X - raw[i].X;
    centerY += proposal[i].Y - raw[i].Y;
  }
  centerX /= last - 1;
  centerY /= last - 1;
  let largest = 0;
  for (let i = 1; i < last; i++) largest = Math.max(largest,
    Math.hypot(proposal[i].X - raw[i].X - centerX, proposal[i].Y - raw[i].Y - centerY));
  if (!Number.isFinite(largest) || largest <= 1e-5) return stroke;
  const fraction = Math.min(1, MAX_READER_MOVE / largest);
  adjusted.push(points[0].clone());
  for (let i = 1; i < last; i++) {
    const point = points[i].clone();
    point.X += (proposal[i].X - raw[i].X - centerX) * fraction;
    point.Y += (proposal[i].Y - raw[i].Y - centerY) * fraction;
    adjusted.push(point);
  }
  adjusted.push(points[last].clone());
  const result = stroke.clone();
  result.restorePoints(adjusted);
  result.complete();
  return result;
}
