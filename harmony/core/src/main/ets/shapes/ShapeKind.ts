// @parity src/InkCanvas.Core/Shapes/ShapeGenerator.cs
// Keep the Windows numeric values: the last selected tool is persisted in canvas.shapeKind.
export enum ShapeKind {
  Line = 0,
  DashedLine = 1,
  DotLine = 2,
  Arrow = 3,
  ParallelLine = 4,
  CoordinateBoth = 5,
  CoordinateXOneWay = 6,
  CoordinateYOneWay = 7,
  CoordinateFirstQuadrant = 8,
  Coordinate3D = 9,
  Rectangle = 10,
  RectangleFromCenter = 11,
  Ellipse = 12,
  Circle = 13,
  EllipseFromCenter = 14,
  EllipseWithFoci = 15,
  DashedCircle = 16,
  Hyperbola = 17,
  HyperbolaWithFoci = 18,
  ParabolaRight = 19,
  ParabolaWithFoci = 20,
  ParabolaUp = 21,
  Cylinder = 22,
  Cone = 23,
  Cuboid = 24,
  CircleFromCenter = 25,
  DashedCircleFromCenter = 26,
  HyperbolaWithAsymptotes = 27,
  HyperbolaWithFociAndAsymptotes = 28,
  EllipseWithFociFromCenter = 29,
  ParabolaUpWithFoci = 30,
  Tetrahedron = 31,
  Square = 32,
  Triangle = 33,
  RightTriangle = 34,
  Diamond = 35,
  Parallelogram = 36,
  Trapezoid = 37,
  Cube = 38,
  Sphere = 39,
  Hemisphere = 40,
  TriangularPrism = 41,
  PentagonalPrism = 42,
  HexagonalPrism = 43,
  SquarePyramid = 44,
  ConeFrustum = 45,
  CoordinateTwoPoint = 46,
  Polygon = 47,
  Sector = 48,
  SquareFrustum = 49,
  RoundedRectangle = 50,
  SuperRoundedRectangle = 51,
  RoundedRectangleRing = 52,
  TriangularFrustum = 53,
  PentagonalFrustum = 54,
  HexagonalFrustum = 55,
  SquareGrid = 56,
  RuledLines = 57,
  TableGrid = 58,
  PolarGrid = 59,
  NumberLine = 60,
  IsoscelesTriangle = 61,
  EquilateralTriangle = 62,
  RightTrapezoid = 63,
  CircularArc = 64,
  CircularSegment = 65
}

export interface PointLike {
  X: number;
  Y: number;
}

export function point(x: number, y: number): PointLike {
  return { X: x, Y: y };
}

export function ellipseArc(center: PointLike, rx: number, ry: number, start: number, end: number,
  count: number): PointLike[] {
  const path: PointLike[] = [];
  for (let i = 0; i <= count; i++) {
    const angle = start + (end - start) * i / count;
    path.push(point(center.X + rx * Math.cos(angle), center.Y + ry * Math.sin(angle)));
  }
  return path;
}
