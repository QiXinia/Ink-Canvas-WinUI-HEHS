// @parity src/InkCanvas.Controls/Controls/ShapePreview.cs
import { ShapeKind } from '@inkcanvas/core';

export interface ShapeMenuEntry {
  Kind: number;
  LabelKey: string;
  Id: string;
  Tab: number;
  Row: number;
  Margin: number[];
  SlotWidth: number;
  Rotation: number;
  LongPress: boolean;
}

function item(kind: ShapeKind, labelKey: string, id: string, tab: number, row: number, rotation: number = 0): ShapeMenuEntry {
  return { Kind: kind, LabelKey: labelKey, Id: id, Tab: tab, Row: row, Rotation: rotation, LongPress: true,
    Margin: [8, 10, 8, 10], SlotWidth: 30 };
}

// Keep the Windows grouping and reading order. Place the basic extensions in one extra tab.
export const SHAPE_TAB_KEYS: string[] = ['controls.shapeMenu.category.linesAndCoordinates',
  'controls.shapeMenu.category.plane', 'controls.shapeMenu.category.curves', 'controls.shapeMenu.category.solids',
  'controls.shapeMenu.extensions'];

export const SHAPE_MENU_ROWS: ShapeMenuEntry[][] = [
  [
    item(ShapeKind.Line, 'controls.shape.line', 'Line', 0, 0),
    item(ShapeKind.DashedLine, 'controls.shape.dashedLine', 'DashedLine', 0, 0),
    item(ShapeKind.DotLine, 'controls.shape.dottedLine', 'DotLine', 0, 0),
    item(ShapeKind.Arrow, 'controls.shape.arrow', 'Arrow', 0, 0),
    item(ShapeKind.ParallelLine, 'controls.shape.parallelLine', 'ParallelLine', 0, 0)
  ],
  [
    item(ShapeKind.CoordinateBoth, 'controls.shape.coordinateBoth', 'CoordinateBoth', 0, 1),
    item(ShapeKind.CoordinateXOneWay, 'controls.shape.coordinateXOneWay', 'CoordinateXOneWay', 0, 1),
    item(ShapeKind.CoordinateYOneWay, 'controls.shape.coordinateYOneWay', 'CoordinateYOneWay', 0, 1)
  ],
  [
    item(ShapeKind.CoordinateFirstQuadrant, 'controls.shape.coordinateFirstQuadrant', 'CoordinateFirstQuadrant', 0, 2),
    item(ShapeKind.Coordinate3D, 'controls.shape.coordinate3D', 'Coordinate3D', 0, 2),
    item(ShapeKind.CoordinateTwoPoint, 'controls.shape.coordinateTwoPoint', 'CoordinateTwoPoint', 0, 2)
  ],
  [
    item(ShapeKind.Rectangle, 'controls.shape.rectangle', 'Rectangle', 1, 3),
    item(ShapeKind.Square, 'controls.shape.square', 'Square', 1, 3),
    item(ShapeKind.Circle, 'controls.shape.circle', 'Circle', 1, 3),
    item(ShapeKind.Ellipse, 'controls.shape.ellipse', 'Ellipse', 1, 3),
    item(ShapeKind.Triangle, 'controls.shape.triangle', 'Triangle', 1, 3)
  ],
  [
    item(ShapeKind.RectangleFromCenter, 'controls.shape.centerRectangle', 'RectangleFromCenter', 1, 4),
    item(ShapeKind.CircleFromCenter, 'controls.shape.centerCircle', 'CircleFromCenter', 1, 4),
    item(ShapeKind.EllipseFromCenter, 'controls.shape.centerEllipse', 'EllipseFromCenter', 1, 4),
    item(ShapeKind.EllipseWithFoci, 'controls.shape.ellipseWithFoci', 'EllipseWithFoci', 1, 4),
    item(ShapeKind.EllipseWithFociFromCenter, 'controls.shape.centerEllipseWithFoci', 'EllipseWithFociFromCenter', 1, 4)
  ],
  [
    item(ShapeKind.DashedCircle, 'controls.shape.dashedCircle', 'DashedCircle', 1, 5),
    item(ShapeKind.DashedCircleFromCenter, 'controls.shape.centerDashedCircle', 'DashedCircleFromCenter', 1, 5),
    item(ShapeKind.RightTriangle, 'controls.shape.rightTriangle', 'RightTriangle', 1, 5),
    item(ShapeKind.Diamond, 'controls.shape.diamond', 'Diamond', 1, 5),
    item(ShapeKind.Parallelogram, 'controls.shape.parallelogram', 'Parallelogram', 1, 5)
  ],
  [
    item(ShapeKind.Trapezoid, 'controls.shape.trapezoid', 'Trapezoid', 1, 6),
    item(ShapeKind.Sector, 'controls.shape.sector', 'Sector', 1, 6)
  ],
  [
    item(ShapeKind.Hyperbola, 'controls.shape.hyperbola', 'Hyperbola', 2, 7),
    item(ShapeKind.HyperbolaWithFoci, 'controls.shape.hyperbolaWithFoci', 'HyperbolaWithFoci', 2, 7),
    item(ShapeKind.HyperbolaWithAsymptotes, 'controls.shape.hyperbolaWithAsymptotes', 'HyperbolaWithAsymptotes', 2, 7),
    item(ShapeKind.HyperbolaWithFociAndAsymptotes, 'controls.shape.hyperbolaWithFociAndAsymptotes', 'HyperbolaWithFociAndAsymptotes', 2, 7)
  ],
  [
    item(ShapeKind.ParabolaUp, 'controls.shape.parabolaVertical', 'ParabolaUp', 2, 8),
    item(ShapeKind.ParabolaRight, 'controls.shape.parabolaHorizontal', 'ParabolaRight', 2, 8, 90),
    item(ShapeKind.ParabolaUpWithFoci, 'controls.shape.parabolaVerticalWithFocus', 'ParabolaUpWithFoci', 2, 8),
    item(ShapeKind.ParabolaWithFoci, 'controls.shape.parabolaHorizontalWithFocus', 'ParabolaWithFoci', 2, 8, 90)
  ],
  [
    item(ShapeKind.Cylinder, 'controls.shape.cylinder', 'Cylinder', 3, 9),
    item(ShapeKind.Cone, 'controls.shape.cone', 'Cone', 3, 9),
    item(ShapeKind.ConeFrustum, 'controls.shape.coneFrustum', 'ConeFrustum', 3, 9),
    item(ShapeKind.Sphere, 'controls.shape.sphere', 'Sphere', 3, 9),
    item(ShapeKind.Hemisphere, 'controls.shape.hemisphere', 'Hemisphere', 3, 9)
  ],
  [
    item(ShapeKind.Cuboid, 'controls.shape.cuboid', 'Cuboid', 3, 10),
    item(ShapeKind.Cube, 'controls.shape.cube', 'Cube', 3, 10),
    item(ShapeKind.TriangularPrism, 'controls.shape.triangularPrism', 'TriangularPrism', 3, 10),
    item(ShapeKind.PentagonalPrism, 'controls.shape.pentagonalPrism', 'PentagonalPrism', 3, 10),
    item(ShapeKind.HexagonalPrism, 'controls.shape.hexagonalPrism', 'HexagonalPrism', 3, 10)
  ],
  [
    item(ShapeKind.Tetrahedron, 'controls.shape.tetrahedron', 'Tetrahedron', 3, 11),
    item(ShapeKind.SquarePyramid, 'controls.shape.squarePyramid', 'SquarePyramid', 3, 11)
  ],
  [
    item(ShapeKind.TriangularFrustum, 'controls.shape.triangularFrustum', 'TriangularFrustum', 3, 12),
    item(ShapeKind.SquareFrustum, 'controls.shape.squareFrustum', 'SquareFrustum', 3, 12),
    item(ShapeKind.PentagonalFrustum, 'controls.shape.pentagonalFrustum', 'PentagonalFrustum', 3, 12),
    item(ShapeKind.HexagonalFrustum, 'controls.shape.hexagonalFrustum', 'HexagonalFrustum', 3, 12)
  ],
  [
    item(ShapeKind.RoundedRectangle, 'controls.shape.roundedRectangle', 'RoundedRectangle', 4, 13),
    item(ShapeKind.SuperRoundedRectangle, 'controls.shape.superRoundedRectangle', 'SuperRoundedRectangle', 4, 13),
    item(ShapeKind.RoundedRectangleRing, 'controls.shape.roundedRectangleRing', 'RoundedRectangleRing', 4, 13)
  ],
  [
    item(ShapeKind.SquareGrid, 'controls.shape.grid', 'SquareGrid', 4, 14),
    item(ShapeKind.RuledLines, 'controls.shape.ruledLines', 'RuledLines', 4, 14),
    item(ShapeKind.TableGrid, 'controls.shape.table', 'TableGrid', 4, 14),
    item(ShapeKind.PolarGrid, 'controls.shape.polarGrid', 'PolarGrid', 4, 14)
  ],
  [
    item(ShapeKind.NumberLine, 'controls.shape.numberLine', 'NumberLine', 4, 15),
    item(ShapeKind.IsoscelesTriangle, 'controls.shape.isoscelesTriangle', 'IsoscelesTriangle', 4, 15),
    item(ShapeKind.EquilateralTriangle, 'controls.shape.equilateralTriangle', 'EquilateralTriangle', 4, 15),
    item(ShapeKind.RightTrapezoid, 'controls.shape.rightTrapezoid', 'RightTrapezoid', 4, 15)
  ],
  [
    item(ShapeKind.CircularArc, 'controls.shape.circularArc', 'CircularArc', 4, 16),
    item(ShapeKind.CircularSegment, 'controls.shape.circularSegment', 'CircularSegment', 4, 16),
    item(ShapeKind.Polygon, 'controls.shapeMenu.polygons', 'Polygon', 4, 16)
  ]
];

export interface ShapeCatalogSummary {
  Count: number;
  Kinds: number[];
  RowCounts: number[];
}

export function shapeCatalogSummary(): ShapeCatalogSummary {
  const kinds: number[] = [];
  const rowCounts: number[] = [];
  for (let r = 0; r < SHAPE_MENU_ROWS.length; r++) {
    rowCounts.push(SHAPE_MENU_ROWS[r].length);
    for (let i = 0; i < SHAPE_MENU_ROWS[r].length; i++) {
      kinds.push(SHAPE_MENU_ROWS[r][i].Kind);
    }
  }
  return { Count: kinds.length, Kinds: kinds, RowCounts: rowCounts };
}

export function shapeTab(kind: number): number {
  for (const row of SHAPE_MENU_ROWS) {
    for (const entry of row) if (entry.Kind === kind) return entry.Tab;
  }
  return 0;
}

export function shapeTabRows(tab: number): ShapeMenuEntry[][] {
  return SHAPE_MENU_ROWS.filter((row: ShapeMenuEntry[]) => row[0].Tab === tab);
}

export function shapeNameKey(kind: number): string {
  for (const row of SHAPE_MENU_ROWS) {
    for (const entry of row) if (entry.Kind === kind) return entry.LabelKey;
  }
  return 'controls.shapeMenu.header';
}

// Keep the popover small without shrinking pen/touch targets in a narrow split view.
// The library has space for full names and reflows independently of the compact grid.
export class ShapePickerLayout {
  width: number;
  columns: number;
  itemWidth: number;
  maxBodyHeight: number;
  libraryHeight: number;
  swatchCount: number;
  inlineStyles: boolean;
  widthSlider: number;
  extraWidthRow: boolean;

  constructor(windowWidth: number, height: number, scale: number, library: boolean, polygons: boolean, common: boolean = false) {
    const preferred = library ? 656 : 326 * Math.min(1.12, Math.max(0.94, scale));
    this.width = Math.max(140, Math.min(windowWidth - (library ? 24 : 12), preferred));
    this.columns = library ? Math.min(5, Math.max(2, Math.floor(this.width / 96))) :
      Math.min(common ? 6 : 5, Math.max(2, Math.floor(this.width / 48)));
    const inset = library ? 12 : 6;
    const gap = library ? 6 : 2;
    this.itemWidth = (this.width - 2 - 2 * inset - (this.columns - 1) * gap) / this.columns;
    this.swatchCount = Math.max(3, Math.min(7, Math.floor((this.width - 19) / 44) - 3));
    this.inlineStyles = height >= 294;
    // Keep the slider out of the horizontal swatch scroller so both gestures can be used.
    this.extraWidthRow = library && this.width < 588 && height >= 440;
    this.widthSlider = !library ? 0 : this.extraWidthRow ? this.width - 28 :
      this.width >= 588 && this.inlineStyles ? this.width - 472 : 0;
    const actions = library ? 54 + (polygons ? 0 : 50) + (this.extraWidthRow ? 100 : this.inlineStyles ? 56 : 0) : 54;
    this.maxBodyHeight = Math.max(48, height - actions - 3);
    // Keep the category strip in place when switching between two- and four-row sections.
    this.libraryHeight = Math.min(this.maxBodyHeight, 18 + Math.ceil((polygons ? 14 : 17) / this.columns) * 92);
  }
}

export const SHAPE_TAB_ICONS: ShapeKind[] = [ShapeKind.Line, ShapeKind.Rectangle, ShapeKind.ParabolaUp,
  ShapeKind.Cuboid, ShapeKind.SquareGrid];

export const QUICK_SHAPES: ShapeKind[] = [ShapeKind.Line, ShapeKind.Arrow, ShapeKind.DashedLine, ShapeKind.Rectangle,
  ShapeKind.Circle, ShapeKind.Triangle, ShapeKind.Ellipse, ShapeKind.Square, ShapeKind.RoundedRectangle,
  ShapeKind.CoordinateBoth, ShapeKind.ParabolaUp, ShapeKind.Cuboid];

function commonShapes(): ShapeMenuEntry[] {
  const items: ShapeMenuEntry[] = [];
  for (const kind of QUICK_SHAPES) {
    for (const row of SHAPE_MENU_ROWS) {
      for (const entry of row) if (entry.Kind === kind) items.push(entry);
    }
  }
  return items;
}

const COMMON_ENTRIES: ShapeMenuEntry[] = commonShapes();

export function shapeGridRows(tab: number, columns: number): ShapeMenuEntry[][] {
  const result: ShapeMenuEntry[][] = [];
  const count = Math.max(1, Math.min(6, Math.floor(columns)));
  const rows = tab < 0 ? [COMMON_ENTRIES] : shapeTabRows(tab);
  for (const row of rows) {
    for (const entry of row) {
      if (!result.length || result[result.length - 1].length >= count) result.push([]);
      result[result.length - 1].push(entry);
    }
  }
  return result;
}

export function polygonGridRows(columns: number): number[][] {
  const result: number[][] = [];
  const count = Math.max(1, Math.min(5, Math.floor(columns)));
  for (let n = 3; n <= 16; n++) {
    if ((n - 3) % count === 0) result.push([]);
    result[result.length - 1].push(n);
  }
  return result;
}
