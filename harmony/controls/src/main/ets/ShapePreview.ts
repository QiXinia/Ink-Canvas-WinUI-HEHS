import { generate, generateSolid, isTwoStepSolid, isGridShape, GridShapeOptions,
  generateHyperbolaBranches, isHyperbola, hasHyperbolaFoci,
  hasHyperbolaAsymptotes, ShapeKind } from '@inkcanvas/core';
import type { PointLike, StrokeSummary, StrokeAttributesInput } from '@inkcanvas/core';

// Previews use a complete example gesture. Some tools extend far outside the
// two input points or require a second gesture to finish the figure.
function example(kind: number, sides: number): StrokeSummary[] {
  const pen: StrokeAttributesInput = {
    ColorPacked: 0xFF000000, BaseWidth: 2, IsHighlighter: false, HighlighterAlpha: 96, TaperKind: 0
  };
  if (isTwoStepSolid(kind)) {
    if (kind === ShapeKind.SquarePyramid) return generateSolid(kind, 0, 0, 90, 32, 0, -60, pen);
    if (kind === ShapeKind.Cuboid || kind === ShapeKind.Cube) {
      return generateSolid(kind, 0, 0, 72, kind === ShapeKind.Cube ? 72 : 52, 24, -21, pen);
    }
    return generateSolid(kind, 0, 0, 96, 48, 6, -53, pen);
  }
  if (isGridShape(kind)) {
    const grid = new GridShapeOptions();
    grid.spacing = 76;
    grid.rows = 2;
    grid.columns = 3;
    grid.rings = 3;
    grid.sectors = 8;
    return generate(kind, 0, 0, 230, kind === ShapeKind.TableGrid ? 166 : 230, pen, sides, grid);
  }
  if (kind === ShapeKind.Polygon) return generate(kind, 0, 0, 100, 100, pen, sides);
  if (kind === ShapeKind.CircularSegment || kind === ShapeKind.CircularArc) return generate(kind, 0, 0, -66, -74, pen);
  if (kind === ShapeKind.Sector) return generate(kind, 0, 0, 0, -80, pen);
  if (kind === ShapeKind.NumberLine) return generate(kind, 0, 0, 150, 0, pen);
  if (kind === ShapeKind.CoordinateTwoPoint) return generate(kind, 0, 0, 92, -72, pen);
  if (kind === ShapeKind.ConeFrustum) return generate(kind, 0, 0, 75, 89, pen);
  if (isHyperbola(kind)) {
    const branches = generateHyperbolaBranches(0, 0, 0.84, 60, 44, hasHyperbolaFoci(kind), pen);
    return hasHyperbolaAsymptotes(kind) ? generate(kind, 0, 0, 68, 57, pen).concat(branches) : branches;
  }
  if (kind === ShapeKind.ParallelLine) return generate(kind, 0, 80, 170, 0, pen);
  if (kind >= ShapeKind.CoordinateBoth && kind <= ShapeKind.Coordinate3D) return generate(kind, 0, 0, 82, -72, pen);
  if (kind === ShapeKind.ParabolaRight || kind === ShapeKind.ParabolaWithFoci) return generate(kind, 0, 0, 84, 38, pen);
  if (kind === ShapeKind.ParabolaUp || kind === ShapeKind.ParabolaUpWithFoci) return generate(kind, 0, 0, 52, -70, pen);
  if (kind === ShapeKind.Cone || kind === ShapeKind.Cylinder) return generate(kind, 0, 0, 58, 78, pen);
  if (kind <= ShapeKind.Arrow) return generate(kind, 0, 52, 78, 0, pen);
  return generate(kind, 0, 0, 92, 62, pen);
}

export function shapePreview(kind: number, width: number, height: number, sides: number = 5): PointLike[][] {
  // Render a fixed count of dashes so they remain distinct at toolbar size.
  const center = kind === ShapeKind.CircleFromCenter || kind === ShapeKind.DashedCircleFromCenter ||
    kind === ShapeKind.RectangleFromCenter || kind === ShapeKind.EllipseFromCenter ||
    kind === ShapeKind.EllipseWithFociFromCenter;
  if (kind === ShapeKind.DashedCircle || kind === ShapeKind.DashedCircleFromCenter) {
    const radius = (Math.min(width, height) - 5) / 2;
    const ring: PointLike[][] = [];
    for (let i = 0; i < 10; i++) {
      const dash: PointLike[] = [];
      for (let j = 0; j <= 4; j++) {
        const angle = (i + j * 0.14) * Math.PI / 5;
        dash.push({ X: width / 2 + Math.cos(angle) * radius, Y: height / 2 + Math.sin(angle) * radius });
      }
      ring.push(dash);
    }
    if (center) ring.push([{ X: width / 2, Y: height / 2 }]);
    return ring;
  }
  const strokes = example(kind, sides);
  let left = Infinity;
  let top = Infinity;
  let right = -Infinity;
  let bottom = -Infinity;
  for (const stroke of strokes) {
    for (const point of stroke.Points) {
      left = Math.min(left, point.X);
      top = Math.min(top, point.Y);
      right = Math.max(right, point.X);
      bottom = Math.max(bottom, point.Y);
    }
  }
  const factor = Math.min((width - 5) / Math.max(1, right - left), (height - 5) / Math.max(1, bottom - top));
  const paths: PointLike[][] = [];
  for (const stroke of strokes) {
    const path: PointLike[] = [];
    for (const point of stroke.Points) {
      path.push({ X: width / 2 + (point.X - (right + left) / 2) * factor,
        Y: height / 2 + (point.Y - (bottom + top) / 2) * factor });
    }
    if (path.length) paths.push(path);
  }
  if (center) paths.push([{ X: width / 2, Y: height / 2 }]);
  return paths;
}
