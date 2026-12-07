// @parity src/InkCanvas.Core/Ink/InkPrediction.cs
import { InkStroke } from './InkStroke';
import { TaperKind } from './StrokeAttributes';
import { Matrix3x2, Point2 } from '../math/Matrix3x2';

export function isUnconfirmedLiftHook(stroke: InkStroke, lift: Point2, view: Matrix3x2): boolean {
  if (stroke.Count < 4 || stroke.Attributes.IsHighlighter) return false;
  const last = stroke.Points[stroke.Count - 1];
  const recent = stroke.Points[stroke.Count - 2];
  const earlier = stroke.Points[stroke.Count - 4];
  const elapsed = last.TimeMs - earlier.TimeMs;
  if (elapsed < 5 || elapsed > 80) return false;
  const approach = transformDelta(last.X - earlier.X, last.Y - earlier.Y, view);
  const local = transformDelta(last.X - recent.X, last.Y - recent.Y, view);
  const tip = transformDelta(lift.X - last.X, lift.Y - last.Y, view);
  const distance = Math.hypot(approach.X, approach.Y);
  const localLength = Math.hypot(local.X, local.Y);
  const tipLength = Math.hypot(tip.X, tip.Y);
  return distance >= 10 && localLength >= 2 && tipLength >= 3 &&
    tipLength <= Math.min(18, distance * 0.65) &&
    approach.X * local.X + approach.Y * local.Y >= 0.95 * distance * localLength &&
    approach.X * tip.X + approach.Y * tip.Y < 0.35 * distance * tipLength;
}

function transformDelta(x: number, y: number, view: Matrix3x2): Point2 {
  return new Point2(x * view.M11 + y * view.M21, x * view.M12 + y * view.M22);
}

// Mirrors WinUI's conservative prediction. The returned point belongs to the live overlay only.
export function predictInkTail(stroke: InkStroke, scale: number): Point2 | null {
  if (stroke.IsCompleted || stroke.Count < 4 || stroke.Attributes.IsHighlighter ||
    stroke.Attributes.effectiveTaper() === TaperKind.InkWash || !Number.isFinite(scale) || scale <= 0) return null;

  const points = stroke.Points;
  const last = points[points.length - 1];
  const previous = points[points.length - 2];
  const first = points[points.length - 4];
  const elapsed = last.TimeMs - first.TimeMs;
  const recentElapsed = last.TimeMs - previous.TimeMs;
  if (elapsed < 5 || elapsed > 70 || recentElapsed < 1 || recentElapsed > 32) return null;

  const dx = (last.X - previous.X) / recentElapsed;
  const dy = (last.Y - previous.Y) / recentElapsed;
  const ax = (last.X - first.X) / elapsed;
  const ay = (last.Y - first.Y) / elapsed;
  const speed = Math.hypot(dx, dy);
  const average = Math.hypot(ax, ay);
  if (!Number.isFinite(speed) || !Number.isFinite(average) || speed * scale < 0.06 || average * scale < 0.06 ||
    speed < 0.45 * average || dx * ax + dy * ay < 0.94 * speed * average) return null;

  const distance = Math.min(8 / scale, Math.min(speed, average) * 9);
  return new Point2(last.X + dx * distance / speed, last.Y + dy * distance / speed);
}
