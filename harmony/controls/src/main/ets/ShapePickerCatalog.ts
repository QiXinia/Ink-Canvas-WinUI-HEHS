// @parity src/InkCanvas.Controls/Controls/ShapePreview.cs（ShapeMenuCatalog 当前 8 行 38 项）
export interface ShapeMenuEntry {
  Kind: number;
  LabelKey: string;
  Id: string;
  Row: number;
  Margin: number[];
  SlotWidth: number;
  Rotation: number;
  LongPress: boolean;
}

function item(kind: number, labelKey: string, id: string, row: number, rotation: number = 0, longPress: boolean = false): ShapeMenuEntry {
  return { Kind: kind, LabelKey: labelKey, Id: id, Row: row, Margin: [0, 10, 0, 10], SlotWidth: 0, Rotation: rotation, LongPress: longPress };
}

export const SHAPE_MENU_ROWS: ShapeMenuEntry[][] = [
  [
    item(0, 'controls.shape.line', 'Line', 0, 0, true),
    item(1, 'controls.shape.dashedLine', 'DashedLine', 0, 0, true),
    item(2, 'controls.shape.dottedLine', 'DotLine', 0, 0, true),
    item(3, 'controls.shape.arrow', 'Arrow', 0, 0, true),
    item(4, 'controls.shape.parallelLine', 'ParallelLine', 0, 0, true)
  ],
  [
    item(5, 'controls.shape.coordinateBoth', 'CoordinateBoth', 1),
    item(6, 'controls.shape.coordinateXOneWay', 'CoordinateXOneWay', 1),
    item(7, 'controls.shape.coordinateYOneWay', 'CoordinateYOneWay', 1),
    item(8, 'controls.shape.coordinateFirstQuadrant', 'CoordinateFirstQuadrant', 1),
    item(9, 'controls.shape.coordinate3D', 'Coordinate3D', 1)
  ],
  [
    item(10, 'controls.shape.rectangle', 'Rectangle', 2),
    item(32, 'controls.shape.square', 'Square', 2),
    item(13, 'controls.shape.circle', 'Circle', 2),
    item(12, 'controls.shape.ellipse', 'Ellipse', 2),
    item(33, 'controls.shape.triangle', 'Triangle', 2)
  ],
  [
    item(11, 'controls.shape.centerRectangle', 'RectangleFromCenter', 3),
    item(25, 'controls.shape.centerCircle', 'CircleFromCenter', 3),
    item(14, 'controls.shape.centerEllipse', 'EllipseFromCenter', 3),
    item(15, 'controls.shape.ellipseWithFoci', 'EllipseWithFoci', 3),
    item(29, 'controls.shape.centerEllipseWithFoci', 'EllipseWithFociFromCenter', 3)
  ],
  [
    item(16, 'controls.shape.dashedCircle', 'DashedCircle', 4),
    item(26, 'controls.shape.centerDashedCircle', 'DashedCircleFromCenter', 4),
    item(34, 'controls.shape.rightTriangle', 'RightTriangle', 4),
    item(35, 'controls.shape.diamond', 'Diamond', 4),
    item(36, 'controls.shape.parallelogram', 'Parallelogram', 4)
  ],
  [
    item(17, 'controls.shape.hyperbola', 'Hyperbola', 5),
    item(18, 'controls.shape.hyperbolaWithFoci', 'HyperbolaWithFoci', 5),
    item(27, 'controls.shape.hyperbolaWithAsymptotes', 'HyperbolaWithAsymptotes', 5),
    item(28, 'controls.shape.hyperbolaWithFociAndAsymptotes', 'HyperbolaWithFociAndAsymptotes', 5)
  ],
  [
    item(21, 'controls.shape.parabolaVertical', 'ParabolaUp', 6),
    item(19, 'controls.shape.parabolaHorizontal', 'ParabolaRight', 6, 90),
    item(30, 'controls.shape.parabolaVerticalWithFocus', 'ParabolaUpWithFoci', 6),
    item(20, 'controls.shape.parabolaHorizontalWithFocus', 'ParabolaWithFoci', 6, 90),
    item(37, 'controls.shape.trapezoid', 'Trapezoid', 6)
  ],
  [
    item(22, 'controls.shape.cylinder', 'Cylinder', 7),
    item(23, 'controls.shape.cone', 'Cone', 7),
    item(24, 'controls.shape.cuboid', 'Cuboid', 7),
    item(31, 'controls.shape.tetrahedron', 'Tetrahedron', 7)
  ],
  [
    item(50, 'controls.shape.roundedRectangle', 'Rectangle', 8),
    item(51, 'controls.shape.superRoundedRectangle', 'Rectangle', 8),
    item(52, 'controls.shape.roundedRectangleRing', 'Rectangle', 8)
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
