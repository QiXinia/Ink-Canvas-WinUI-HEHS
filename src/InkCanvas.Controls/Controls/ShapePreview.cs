using InkCanvas.Controls.Theming;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Shapes;
using InkCanvas.Ink;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace InkCanvas.Controls.Controls;

/// <summary>One cell of the WPF shape popup: kind, label, resource key, slot metrics.</summary>
public sealed record ShapeMenuItem(
    ShapeKind Kind,
    string LabelKey,
    string LiteralLabel,
    string IconKey,
    Thickness Margin,
    double SlotWidth = 0,
    bool LongPress = false,
    double Rotation = 0)
{
    /// <summary>Localized caption, resolved on access so the catalog can be built before startup.</summary>
    public string Label => LabelKey is null ? LiteralLabel : Loc.T(LabelKey);
}

public sealed record ShapeMenuCategory(string NameKey, ShapeMenuItem[][] Rows)
{
    /// <summary>Localized category name, resolved on access.</summary>
    public string Name => Loc.T(NameKey);
}

/// <summary>Shape choices shared by the desktop and board menus.</summary>
public static class ShapeMenuCatalog
{
    public static string Title => Loc.T("controls.shapeMenu.header");
    private static ShapeMenuItem Item(ShapeKind kind, string labelKey, bool sticky = true, double rotation = 0)
        => new(kind, labelKey, null, kind.ToString(), new Thickness(8, 10, 8, 10), SlotWidth: 30, LongPress: sticky, Rotation: rotation);
    private static ShapeMenuItem LiteralItem(ShapeKind kind, string label, bool sticky = true, double rotation = 0)
        => new(kind, null, label, kind.ToString(), new Thickness(8, 10, 8, 10), SlotWidth: 30, LongPress: sticky, Rotation: rotation);
    public static readonly ShapeMenuCategory[] Categories =
    {
        new ShapeMenuCategory("controls.shapeMenu.category.linesAndCoordinates", new[]
        {
            new[] { Item(ShapeKind.Line, "controls.shape.line"), Item(ShapeKind.DashedLine, "controls.shape.dashedLine"),
                Item(ShapeKind.DotLine, "controls.shape.dottedLine"), Item(ShapeKind.Arrow, "controls.shape.arrow"), Item(ShapeKind.ParallelLine, "controls.shape.parallelLine") },
            new[] { Item(ShapeKind.CoordinateBoth, "controls.shape.coordinateBoth"),
                Item(ShapeKind.CoordinateXOneWay, "controls.shape.coordinateXOneWay"), Item(ShapeKind.CoordinateYOneWay, "controls.shape.coordinateYOneWay") },
            new[] { Item(ShapeKind.CoordinateFirstQuadrant, "controls.shape.coordinateFirstQuadrant"), Item(ShapeKind.Coordinate3D, "controls.shape.coordinate3D"),
                Item(ShapeKind.CoordinateTwoPoint, "controls.shape.coordinateTwoPoint") },
        }),
        new ShapeMenuCategory("controls.shapeMenu.category.plane", new[]
        {
            new[] { Item(ShapeKind.Rectangle, "controls.shape.rectangle"), Item(ShapeKind.Square, "controls.shape.square"), Item(ShapeKind.Circle, "controls.shape.circle"),
                Item(ShapeKind.Ellipse, "controls.shape.ellipse"), Item(ShapeKind.Triangle, "controls.shape.triangle") },
            new[] { Item(ShapeKind.RectangleFromCenter, "controls.shape.centerRectangle"), Item(ShapeKind.CircleFromCenter, "controls.shape.centerCircle"),
                Item(ShapeKind.EllipseFromCenter, "controls.shape.centerEllipse"), Item(ShapeKind.EllipseWithFoci, "controls.shape.ellipseWithFoci"), Item(ShapeKind.EllipseWithFociFromCenter, "controls.shape.centerEllipseWithFoci") },
            new[] { Item(ShapeKind.DashedCircle, "controls.shape.dashedCircle"), Item(ShapeKind.DashedCircleFromCenter, "controls.shape.centerDashedCircle"),
                Item(ShapeKind.RightTriangle, "controls.shape.rightTriangle"), Item(ShapeKind.Diamond, "controls.shape.diamond"), Item(ShapeKind.Parallelogram, "controls.shape.parallelogram") },
            new[] { Item(ShapeKind.Trapezoid, "controls.shape.trapezoid"), Item(ShapeKind.Sector, "controls.shape.sector") },
        }),
        new ShapeMenuCategory("controls.shapeMenu.category.curves", new[]
        {
            new[] { Item(ShapeKind.Hyperbola, "controls.shape.hyperbola"), Item(ShapeKind.HyperbolaWithFoci, "controls.shape.hyperbolaWithFoci"),
                Item(ShapeKind.HyperbolaWithAsymptotes, "controls.shape.hyperbolaWithAsymptotes"), Item(ShapeKind.HyperbolaWithFociAndAsymptotes, "controls.shape.hyperbolaWithFociAndAsymptotes") },
            new[] { Item(ShapeKind.ParabolaUp, "controls.shape.parabolaVertical"), Item(ShapeKind.ParabolaRight, "controls.shape.parabolaHorizontal", rotation: 90),
                Item(ShapeKind.ParabolaUpWithFoci, "controls.shape.parabolaVerticalWithFocus"), Item(ShapeKind.ParabolaWithFoci, "controls.shape.parabolaHorizontalWithFocus", rotation: 90) },
        }),
        new ShapeMenuCategory("controls.shapeMenu.category.solids", new[]
        {
            new[] { Item(ShapeKind.Cylinder, "controls.shape.cylinder"), Item(ShapeKind.Cone, "controls.shape.cone"), Item(ShapeKind.ConeFrustum, "controls.shape.coneFrustum"),
                Item(ShapeKind.Sphere, "controls.shape.sphere"), Item(ShapeKind.Hemisphere, "controls.shape.hemisphere") },
            new[] { Item(ShapeKind.Cuboid, "controls.shape.cuboid"), Item(ShapeKind.Cube, "controls.shape.cube"),
                Item(ShapeKind.TriangularPrism, "controls.shape.triangularPrism"), Item(ShapeKind.PentagonalPrism, "controls.shape.pentagonalPrism"), Item(ShapeKind.HexagonalPrism, "controls.shape.hexagonalPrism") },
            new[] { Item(ShapeKind.Tetrahedron, "controls.shape.tetrahedron"), Item(ShapeKind.SquarePyramid, "controls.shape.squarePyramid") },
            new[] { Item(ShapeKind.TriangularFrustum, "controls.shape.triangularFrustum"), Item(ShapeKind.SquareFrustum, "controls.shape.squareFrustum"),
                Item(ShapeKind.PentagonalFrustum, "controls.shape.pentagonalFrustum"), Item(ShapeKind.HexagonalFrustum, "controls.shape.hexagonalFrustum") },
        }),
    };
    public static readonly ShapeMenuItem[][] Rows = Categories.SelectMany(category => category.Rows).ToArray();
    public static readonly double[] RowSpacings = new double[Rows.Length];
    internal static readonly ShapeMenuItem[] BasicExpansionItems =
    [
        Item(ShapeKind.RoundedRectangle, "controls.shape.roundedRectangle"), Item(ShapeKind.SuperRoundedRectangle, "controls.shape.superRoundedRectangle"),
        Item(ShapeKind.RoundedRectangleRing, "controls.shape.roundedRectangleRing"),
        Item(ShapeKind.SquareGrid, "controls.shape.grid"), Item(ShapeKind.RuledLines, "controls.shape.ruledLines"),
        Item(ShapeKind.TableGrid, "controls.shape.table"), Item(ShapeKind.PolarGrid, "controls.shape.polarGrid"),
        Item(ShapeKind.NumberLine, "controls.shape.numberLine"), Item(ShapeKind.IsoscelesTriangle, "controls.shape.isoscelesTriangle"),
        Item(ShapeKind.EquilateralTriangle, "controls.shape.equilateralTriangle"), Item(ShapeKind.RightTrapezoid, "controls.shape.rightTrapezoid"),
        Item(ShapeKind.CircularArc, "controls.shape.circularArc"), Item(ShapeKind.CircularSegment, "controls.shape.circularSegment"),
    ];

    internal static readonly ShapeMenuCategory[] TeachingCategories = Enum.GetValues<TeachingDiagramSubject>()
        .Select(subject => new ShapeMenuCategory(subject switch
        {
            TeachingDiagramSubject.Geometry => "controls.shapeMenu.subject.math",
            TeachingDiagramSubject.Statistics => "controls.shapeMenu.subject.statistics",
            TeachingDiagramSubject.Mechanics => "controls.shapeMenu.subject.mechanics",
            TeachingDiagramSubject.Circuits => "controls.shapeMenu.subject.circuits",
            TeachingDiagramSubject.Optics => "controls.shapeMenu.subject.optics",
            TeachingDiagramSubject.FieldsAndFluids => "controls.shapeMenu.subject.fieldsAndFluids",
            TeachingDiagramSubject.Functions => "controls.shapeMenu.subject.functions",
            TeachingDiagramSubject.Chemistry => "controls.shapeMenu.subject.chemistryApparatus",
            TeachingDiagramSubject.MolecularStructure => "controls.shapeMenu.subject.moleculesAndCrystals",
            TeachingDiagramSubject.ChemistryCharts => "controls.shapeMenu.subject.chemistryCurves",
            TeachingDiagramSubject.Biology => "controls.shapeMenu.subject.biology",
            TeachingDiagramSubject.Engineering => "controls.shapeMenu.subject.universityStem",
            _ => subject.ToString(),
        }, TeachingDiagrams.Kinds.Where(kind => TeachingDiagrams.Subject(kind) == subject)
            .Select(kind => LiteralItem(kind, TeachingDiagrams.Name(kind))).Chunk(3).ToArray())).ToArray();

    public static readonly ShapeMenuItem[] ExpansionItems = BasicExpansionItems
        .Concat(TeachingCategories.SelectMany(category => category.Rows).SelectMany(row => row)).ToArray();
}

/// <summary>
/// Vector previews ported 1:1 from upstream Resources/DrawShapeImageDictionary.xaml
/// (the board dictionary is byte-identical after brush substitution). Each icon keeps its
/// original ~600-870-unit canvas; pens use round caps and thickness-multiple dashes, which
/// WinUI StrokeDashArray shares, so dash values port verbatim. All strokes reference one
/// shared foreground brush (WPF DynamicResource FloatBarForeground/BoardBarForeground).
/// </summary>
internal static class ShapeIcons
{
    public static Canvas Create(ShapeKind kind, Brush foreground)
    {
        if (kind is >= ShapeKind.Cube and <= ShapeKind.ConeFrustum or ShapeKind.Sector
            || ShapeGenerator.IsRoundedRectangle(kind) || ShapeGenerator.IsPolygonalFrustum(kind) || ShapeGenerator.IsGridShape(kind)
            || TeachingDiagrams.Contains(kind))
        {
            var strokes = ShapeGenerator.IsTwoStepSolid(kind)
                ? ShapeGenerator.GenerateSolid(kind, new(35, 100), new(205, 245), kind == ShapeKind.SquarePyramid ? new(-20, -135) : new(65, -65), new() { TaperKind = InkCanvas.Core.Ink.TaperKind.None })
                : kind == ShapeKind.Sector
                    ? ShapeGenerator.Generate(kind, new(70, 70), new(245, 70), new())
                    : ShapeGenerator.IsGridShape(kind)
                        ? GridIconContours(kind)
                        : TeachingDiagrams.HasTerminals(kind) ? ShapeGenerator.Generate(kind, new(25, 150), new(275, 150), new())
                        : ShapeGenerator.Generate(kind, new(35, 35), new(265, 265), new() { TaperKind = InkCanvas.Core.Ink.TaperKind.None });
            var canvas = New(300, 300);
            foreach (var stroke in strokes)
            {
                var points = new PointCollection();
                foreach (var point in stroke.Points) points.Add(new Point(point.X, point.Y));
                // The legacy 800-DIP icon canvases use a 50-DIP line and scale to a
                // 30-DIP cell. Match that ~1.9-DIP rendered weight on this 300-DIP canvas.
                canvas.Children.Add(new Polyline { Points = points, Stroke = foreground,
                    StrokeThickness = TeachingDiagrams.Contains(kind) ? 11 : 18.75,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Miter });
            }
            return canvas;
        }
        if (kind is ShapeKind.Square or ShapeKind.Triangle or ShapeKind.RightTriangle or ShapeKind.Diamond
            or ShapeKind.Parallelogram or ShapeKind.Trapezoid or ShapeKind.Tetrahedron)
        {
            var canvas = New(800, 800);
            var strokes = ShapeGenerator.Generate(kind, new System.Numerics.Vector2(70, 70), new System.Numerics.Vector2(730, 730),
                new InkCanvas.Core.Ink.StrokeAttributes { TaperKind = InkCanvas.Core.Ink.TaperKind.None });
            foreach (var stroke in strokes)
                for (int i = 1; i < stroke.Count; i++)
                    L(canvas, foreground, stroke.Points[i - 1].X, stroke.Points[i - 1].Y, stroke.Points[i].X, stroke.Points[i].Y, pen: 40);
            return canvas;
        }
        switch (kind)
        {
            case ShapeKind.Line:
                {
                    var c = New(750.75, 750.75);
                    L(c, foreground, 25, 725.75, 725.75, 25);
                    return c;
                }
            case ShapeKind.DashedLine:
                {
                    var c = New(750.75, 750.75);
                    L(c, foreground, 25, 725.75, 60.36, 690.39);
                    L(c, foreground, 130.36, 620.39, 655.39, 95.36, dash: new[] { 1.98, 1.98 });
                    L(c, foreground, 690.39, 60.36, 725.75, 25);
                    return c;
                }
            case ShapeKind.DotLine:
                {
                    var c = New(749.84, 749.84);
                    L(c, foreground, 30, 719.84, 719.84, 30, pen: 60, dash: new[] { 0.0166666666666667, 2 });
                    return c;
                }
            case ShapeKind.Arrow:
                {
                    var c = New(753.64, 751.14);
                    L(c, foreground, 25, 726.14, 725.75, 25.39);
                    L(c, foreground, 725.62, 25, 375.38, 132.77);
                    L(c, foreground, 615.38, 375.77, 728.64, 25.47);
                    return c;
                }
            case ShapeKind.ParallelLine:
                {
                    var c = New(755.38, 698.08);
                    L(c, foreground, 25.42, 25, 726.79, 25);
                    L(c, foreground, 25, 241.08, 726.38, 241.08);
                    L(c, foreground, 29, 673.08, 730.38, 673.08);
                    L(c, foreground, 25, 457.08, 726.38, 457.08);
                    return c;
                }
            case ShapeKind.CoordinateBoth:
                {
                    var c = New(813.58, 813.58);
                    CoordX(c, foreground, 457.61);
                    CoordY(c, foreground, 357.61);
                    return c;
                }
            case ShapeKind.CoordinateXOneWay:
                {
                    var c = New(813.58, 813.58);
                    CoordX(c, foreground, 457.61);
                    CoordY(c, foreground, 157.61);
                    return c;
                }
            case ShapeKind.CoordinateYOneWay:
                {
                    var c = New(813.58, 813.58);
                    CoordX(c, foreground, 657.61);
                    CoordY(c, foreground, 357.61);
                    return c;
                }
            case ShapeKind.CoordinateFirstQuadrant:
                {
                    var c = New(813.58, 813.58);
                    CoordX(c, foreground, 657.61);
                    CoordY(c, foreground, 157.61);
                    return c;
                }
            case ShapeKind.Coordinate3D:
                {
                    var c = New(796.54, 798.42);
                    L(c, foreground, 290.48, 508.88, 770.01, 508.88);
                    L(c, foreground, 770.6, 508.42, 601.29, 418.79);
                    L(c, foreground, 600.18, 597.33, 771.54, 509.71);
                    L(c, foreground, 290.3, 509.06, 290.3, 26.53);
                    L(c, foreground, 289.84, 25.94, 200.21, 195.25);
                    L(c, foreground, 378.75, 196.36, 291.13, 25);
                    L(c, foreground, 290.39, 508.97, 26.67, 772.68);
                    L(c, foreground, 26.58, 773.42, 209.68, 717.08);
                    L(c, foreground, 84.21, 590.05, 25, 773.18);
                    return c;
                }
            case ShapeKind.CoordinateTwoPoint:
                {
                    var c = New(825, 825);
                    L(c, foreground, 125, 670, 775, 670);
                    L(c, foreground, 775, 670, 600, 580);
                    L(c, foreground, 775, 670, 600, 760);
                    L(c, foreground, 125, 670, 125, 50);
                    L(c, foreground, 125, 50, 35, 225);
                    L(c, foreground, 125, 50, 215, 225);
                    return c;
                }
            case ShapeKind.Rectangle:
                {
                    var c = New(753.21, 750.96);
                    RectEdges(c, foreground);
                    return c;
                }
            case ShapeKind.RectangleFromCenter:
                {
                    var c = New(753.21, 750.96);
                    RectEdges(c, foreground);
                    L(c, foreground, 376.56, 375.53, 376.66, 375.43, pen: 150);
                    return c;
                }
            case ShapeKind.Ellipse:
                {
                    var c = New(825, 649.3);
                    E(c, foreground, 412.5, 324.65, 387.5, 299.65);
                    return c;
                }
            case ShapeKind.Circle:
            case ShapeKind.CircleFromCenter:
                {
                    var c = New(825, 825);
                    E(c, foreground, 412.5, 412.5, 387.5, 387.5);
                    if (kind is ShapeKind.CircleFromCenter or ShapeKind.DashedCircleFromCenter)
                        L(c, foreground, 412.45, 412.55, 412.55, 412.45, pen: 150);
                    return c;
                }
            case ShapeKind.DashedCircle:
            case ShapeKind.DashedCircleFromCenter:
                {
                    var c = New(825, 825);
                    E(c, foreground, 412.5, 412.5, 387.5, 387.5, dash: new[] { 2.029, 2.029 });
                    if (kind is ShapeKind.CircleFromCenter or ShapeKind.DashedCircleFromCenter)
                        L(c, foreground, 412.45, 412.55, 412.55, 412.45, pen: 150);
                    return c;
                }
            case ShapeKind.EllipseFromCenter:
                {
                    var c = New(825, 649.3);
                    E(c, foreground, 412.5, 324.65, 387.5, 299.65);
                    L(c, foreground, 412.45, 324.7, 412.55, 324.6, pen: 150);
                    return c;
                }
            case ShapeKind.EllipseWithFoci:
            case ShapeKind.EllipseWithFociFromCenter:
                {
                    var c = New(825, 649.3);
                    E(c, foreground, 412.5, 324.65, 387.5, 299.65);
                    if (kind == ShapeKind.EllipseWithFociFromCenter) L(c, foreground, 412.45, 324.7, 412.55, 324.6, pen: 150);
                    L(c, foreground, 212.45, 324.7, 212.55, 324.6, pen: 75);
                    L(c, foreground, 612.45, 324.7, 612.55, 324.6, pen: 75);
                    return c;
                }
            case ShapeKind.Hyperbola:
            case ShapeKind.HyperbolaWithFoci:
            case ShapeKind.HyperbolaWithAsymptotes:
            case ShapeKind.HyperbolaWithFociAndAsymptotes:
                {
                    var c = New(777.7, 772.73);
                    const double tx = -111.15, ty = -113.63;
                    if (ShapeGenerator.HasHyperbolaAsymptotes(kind))
                    {
                        L(c, foreground, 25, 25, 750, 748, pen: 25, dash: new[] { 3.0, 3.0 });
                        L(c, foreground, 25, 748, 750, 25, pen: 25, dash: new[] { 3.0, 3.0 });
                    }
                    P(c, foreground, "M136.54,861.37A395.1,395.1,0,0,0,216.54,814.37C254.61,785.46,277.79,756.9,284.54,748.37A351.08,351.08,0,0,0,330.54,672.37C345.4,638.21,350.64,610.37,355.54,583.37A523.22,523.22,0,0,0,363.85,500.5", 57, tx, ty);
                    P(c, foreground, "M136.15,138.63A395.1,395.1,0,0,1,216.15,185.63C254.22,214.54,277.41,243.1,284.15,251.63A350.65,350.65,0,0,1,330.15,327.63C345.01,361.79,350.25,389.63,355.15,416.63A522,522,0,0,1,363.46,499.5", 57, tx, ty);
                    P(c, foreground, "M863.46,861.37A395.1,395.1,0,0,1,783.46,814.37C745.39,785.46,722.21,756.9,715.46,748.37A351.08,351.08,0,0,1,669.46,672.37C654.6,638.21,649.36,610.37,644.46,583.37A523.22,523.22,0,0,1,636.15,500.5", 57, tx, ty);
                    P(c, foreground, "M863.85,138.63A395.1,395.1,0,0,0,783.85,185.63C745.78,214.54,722.59,243.1,715.85,251.63A350.65,350.65,0,0,0,669.85,327.63C654.99,361.79,649.75,389.63,644.85,416.63A522,522,0,0,0,636.54,499.5", 57, tx, ty);
                    if (ShapeGenerator.HasHyperbolaFoci(kind))
                    {
                        L(c, foreground, 108.8, 386.42, 108.9, 386.32, pen: 85);
                        L(c, foreground, 668.8, 386.42, 668.9, 386.32, pen: 85);
                    }
                    return c;
                }
            case ShapeKind.ParabolaUp:
            case ShapeKind.ParabolaRight:
            case ShapeKind.ParabolaWithFoci:
            case ShapeKind.ParabolaUpWithFoci:
                {
                    var c = New(684.27, 635.2);
                    const double tx = -157.87, ty = -182.4;
                    P(c, foreground, "M182.87,207.4C191.75,296.78 210.54,423.16 252.87,553.03 260.15,575.33 290.28,665.09 352.09,727.67 378.68,754.59 401.88,767.11 413.96,772.86A203.34,203.34,0,0,0,496.84,792.4", 50, tx, ty);
                    P(c, foreground, "M817.13,207.6C808.25,296.98 789.46,423.36 747.13,553.23 739.85,575.53 709.72,665.29 647.91,727.87 621.32,754.79 598.12,767.31 586.04,773.06A203.34,203.34,0,0,1,503.16,792.6", 50, tx, ty);
                    if (kind is ShapeKind.ParabolaWithFoci or ShapeKind.ParabolaUpWithFoci)
                        L(c, foreground, 342.08, 417.65, 342.18, 417.55, pen: 75);
                    return c;
                }
            case ShapeKind.Cylinder:
                {
                    var c = New(579.5, 850);
                    E(c, foreground, 290, 125, 264.5, 100);
                    BottomArcs(c, foreground, -210, -75);
                    L(c, foreground, 25, 125, 25, 725);
                    L(c, foreground, 554, 125, 554, 725);
                    return c;
                }
            case ShapeKind.Cone:
                {
                    var c = New(579.5, 750);
                    BottomArcs(c, foreground, -210, -175);
                    L(c, foreground, 290, 25, 554, 625);
                    L(c, foreground, 25, 625, 290, 25);
                    return c;
                }
            case ShapeKind.Cuboid:
                {
                    var c = New(801.77, 798.2);
                    L(c, foreground, 25.23, 224.28, 572.99, 224.67);
                    L(c, foreground, 25.23, 772.23, 25.23, 224.47);
                    L(c, foreground, 575.5, 772.79, 575.5, 225.03);
                    L(c, foreground, 26.01, 772.23, 573.77, 772.62);
                    L(c, foreground, 25, 225, 225, 25);
                    L(c, foreground, 575.75, 225.25, 775.75, 25.25);
                    L(c, foreground, 224.5, 25.5, 775.5, 25.5);
                    L(c, foreground, 576.77, 773.2, 776.77, 573.2);
                    L(c, foreground, 775.75, 25.5, 776.25, 573.5);
                    // 隐藏棱：实线端头 + 虚线中段
                    L(c, foreground, 223.77, 573.08, 223.77, 523.08);
                    L(c, foreground, 223.77, 433.53, 223.77, 120.1, dash: new[] { 1.791, 1.791 });
                    L(c, foreground, 223.77, 75.32, 223.77, 25.32);
                    L(c, foreground, 25.77, 772.2, 61.12, 736.85);
                    L(c, foreground, 104.22, 693.75, 168.86, 629.1, dash: new[] { 1.219, 1.219 });
                    L(c, foreground, 190.41, 607.56, 225.77, 572.2);
                    L(c, foreground, 223.89, 572.01, 273.89, 572.04);
                    L(c, foreground, 363.44, 572.11, 676.87, 572.33, dash: new[] { 1.791, 1.791 });
                    L(c, foreground, 721.65, 572.36, 771.65, 572.4);
                    return c;
                }
            default:
                return New(32, 32);
        }
    }

    private static List<InkCanvas.Core.Ink.InkStroke> GridIconContours(ShapeKind kind) => new ShapeDefinition
    {
        Kind = kind,
        Parameters = kind == ShapeKind.TableGrid ? [35, 67, 265, 233] : [35, 35, 265, 265],
        GridOptions = new(76, 2, 3, 3, 8),
    }.Generate(new(), Guid.NewGuid());

    private static Canvas New(double w, double h) => new() { Width = w, Height = h };

    private static void L(Canvas c, Brush fg, double x1, double y1, double x2, double y2,
        double pen = 50, double[] dash = null)
    {
        var line = new Line
        {
            X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
            Stroke = fg,
            StrokeThickness = pen,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Miter,
        };
        if (dash is not null)
        {
            line.StrokeDashArray = Dash(dash);
            line.StrokeDashCap = PenLineCap.Round;
        }
        c.Children.Add(line);
    }

    private static void E(Canvas c, Brush fg, double cx, double cy, double rx, double ry,
        double pen = 50, double[] dash = null)
    {
        var ellipse = new Ellipse
        {
            Width = rx * 2, Height = ry * 2,
            Stroke = fg,
            StrokeThickness = pen,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Miter,
        };
        if (dash is not null)
        {
            ellipse.StrokeDashArray = Dash(dash);
            ellipse.StrokeDashCap = PenLineCap.Round;
        }
        Canvas.SetLeft(ellipse, cx - rx);
        Canvas.SetTop(ellipse, cy - ry);
        c.Children.Add(ellipse);
    }

    /// <summary>Attribute-path figure (WPF Geometry='F1 M…z M0,0z M…' with the degenerate
    /// bounding figures stripped) inside a translated DrawingGroup.</summary>
    private static DoubleCollection Dash(double[] values)
    {
        var dc = new DoubleCollection();
        foreach (double v in values) dc.Add(v);
        return dc;
    }

    private static void P(Canvas c, Brush fg, string data, double pen, double tx, double ty,
        double[] dash = null)
    {
        var path = (Microsoft.UI.Xaml.Shapes.Path)XamlReader.Load(
            "<Path xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Data=\"" + data + "\"/>");
        path.Stroke = fg;
        path.StrokeThickness = pen;
        path.StrokeStartLineCap = PenLineCap.Round;
        path.StrokeEndLineCap = PenLineCap.Round;
        path.StrokeLineJoin = PenLineJoin.Miter;
        if (dash is not null)
        {
            path.StrokeDashArray = Dash(dash);
            path.StrokeDashCap = PenLineCap.Round;
        }
        Canvas.SetLeft(path, tx);
        Canvas.SetTop(path, ty);
        c.Children.Add(path);
    }

    private static void RectEdges(Canvas c, Brush fg)
    {
        L(c, fg, 25, 25, 725, 25.5);
        L(c, fg, 25, 725.25, 25, 25.25);
        L(c, fg, 728.21, 725.96, 728.21, 25.96);
        L(c, fg, 26, 725.25, 726, 725.75);
    }

    private static void CoordX(Canvas c, Brush fg, double y)
    {
        L(c, fg, 25, y, 787.05, y);
        L(c, fg, 787.64, y - 0.46, 618.33, y - 90.09);
        L(c, fg, 617.22, y + 88.45, 788.58, y + 0.83);
    }

    private static void CoordY(Canvas c, Brush fg, double x)
    {
        L(c, fg, x, 788.58, x, 26.53);
        L(c, fg, x - 0.46, 25.94, x - 90.09, 195.25);
        L(c, fg, x + 88.45, 196.36, x + 0.83, 25);
    }

    /// <summary>圆柱/圆锥共用的底面椭圆：前半实线、后半虚线（2.0084），左右实线端头。</summary>
    private static void BottomArcs(Canvas c, Brush fg, double tx, double ty)
    {
        P(c, fg, "M764.5,800C764.5,855.23 646.08,900 500,900 353.92,900 235.5,855.23 235.5,800", 50, tx, ty);
        P(c, fg, "M235.5,800C235.5,785,244.17,770.87,259.72,758.14", 50, tx, ty);
        P(c, fg, "M350.75,717.43C393.23,706.43 444.63,700 500,700 578.18,700 648.44,712.82 696.87,733.21", 50, tx, ty, dash: new[] { 2.0084, 2.0084 });
        P(c, fg, "M740.28,758.14C755.83,770.87,764.5,785.05,764.5,800", 50, tx, ty);
    }
}

/// <summary>Shared shape menu with tap selection, hold-to-repeat and persistent pin state.</summary>
public sealed class ShapePreview : UserControl
{
    private const double RowHeight = 50;
    private const double RowOverlap = -8;
    private const double DiagramRowHeight = 54;

    private readonly InkController _controller;
    public PopupHeader Header { get; }
    private readonly DispatcherQueueTimer _holdTimer;
    private readonly System.Collections.Generic.List<Grid> _cells = new();
    private readonly SegmentedSelector _categories;
    private readonly Button _libraryButton;
    private readonly int _polygonCategory = -1;
    private readonly ShapeMenuCategory[] _menuCategories;
    private readonly Dictionary<ShapeKind, int> _categoryByKind;
    private int CategoryCount => _menuCategories.Length;
    private readonly List<(int VertexCount, TouchIconButton Button)> _polygonButtons = new();
    private readonly StackPanel _categoryBodies = new() { Width = 230 };
    private readonly Brush _foreground;
    private readonly ShapeMenuItem[] _items;
    private readonly IPolygonExtension _extension;
    private readonly int _theme;
    private int _selectedCategory;
    private Grid _pressedCell;
    private bool _holdFired;
    private uint? _pressedPointer;
    private Point _pressPosition;
    private bool _autoHide = true;
    private bool _trackingSelection;
    private bool ShowingAll => _selectedCategory == CategoryCount;
    private static double CategoryHeight(ShapeMenuCategory category) => category.Rows.Length * RowHeight
        + Math.Max(0, category.Rows.Length - 1) * RowOverlap;
    private static double StandardBodyHeight => ShapeMenuCatalog.Categories.Max(CategoryHeight);
    private double BodyHeight(int index)
    {
        var category = _menuCategories[index];
        if (index == _polygonCategory) return Math.Max(StandardBodyHeight, 84 + CategoryHeight(category));
        return index < ShapeMenuCatalog.Categories.Length ? CategoryHeight(category) : category.Rows.Length * DiagramRowHeight + 4;
    }

    /// <summary>Raised after a tap or long press selects a shape.</summary>
    public event Action<ShapeKind, bool> SelectionMade;

    /// <summary>Raised when the pin toggles auto-hide, so hosts can persist the state.</summary>
    public event Action AutoHideChanged;

    public int ShapeCount => _items.Length;
    public int AllCategoriesIndex => CategoryCount;
    public IReadOnlyList<Grid> VisibleCells => _cells.Where(cell => cell.Tag is ShapeMenuItem item
        && (ShowingAll || _categoryByKind[item.Kind] == _selectedCategory))
        .OrderBy(cell => Array.IndexOf(_items, (ShapeMenuItem)cell.Tag)).ToArray();
    public Grid GetCell(ShapeKind kind)
    {
        if (_categoryByKind.TryGetValue(kind, out int index)) EnsureCategory(index);
        return _cells.Single(cell => ((ShapeMenuItem)cell.Tag).Kind == kind);
    }

    public void SelectCategoryFor(ShapeKind kind)
    {
        if (ShowingAll) return;
        int index = kind == ShapeKind.Polygon ? _polygonCategory : _categoryByKind.GetValueOrDefault(kind, -1);
        if (index >= 0) SelectCategory(index);
    }

    public void SelectCategory(int index)
    {
        if (index < 0 || index > AllCategoriesIndex) return;
        if (_selectedCategory != index && !ShowingAll) ResetPress();
        _selectedCategory = index;
        if (!ShowingAll)
        {
            for (int i = 0; i < _categoryBodies.Children.Count; i++)
            {
                if (i == index || _categoryBodies.Children[i] is Border) continue;
                int category = i;
                _cells.RemoveAll(cell => _categoryByKind[((ShapeMenuItem)cell.Tag).Kind] == category);
                if (i == _polygonCategory) _polygonButtons.Clear();
                _categoryBodies.Children[i] = new Border { Visibility = Visibility.Collapsed };
            }
        }
        if (ShowingAll)
            for (int category = 0; category < CategoryCount; category++) EnsureCategory(category);
        else EnsureCategory(index);
        for (int i = 0; i < _categoryBodies.Children.Count; i++)
            _categoryBodies.Children[i].Visibility = ShowingAll || i == index ? Visibility.Visible : Visibility.Collapsed;
        _categoryBodies.Height = ShowingAll ? Enumerable.Range(0, CategoryCount).Sum(BodyHeight)
            : Math.Max(StandardBodyHeight, BodyHeight(index));
        int tab = index < ShapeMenuCatalog.Categories.Length ? index : -1;
        if (_categories.SelectedIndex != tab) _categories.SelectedIndex = tab;
        if (_libraryButton is not null)
            _libraryButton.Content = index >= ShapeMenuCatalog.Categories.Length && !ShowingAll
                ? Loc.T("controls.shapeMenu.libraryWithCategoryFormat", _menuCategories[index].Name) : Loc.T("controls.shapeMenu.library");
    }

    public ShapePreview(InkController controller, int theme, bool boardMode = false)
    {
        _controller = controller;
        _theme = theme;
        var fg = PopupBrushes.Foreground(theme);
        _foreground = fg;
        bool dark = PopupBrushes.IsDark(theme);
        _holdTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _holdTimer.Interval = TimeSpan.FromMilliseconds(500);
        _holdTimer.IsRepeating = false;
        _holdTimer.Tick += OnHoldTick;

        Header = new PopupHeader(Loc.T("controls.shapeMenu.header"), theme);
        Header.PinChanged += () => { _autoHide = !Header.IsPinned; AutoHideChanged?.Invoke(); };
        _extension = controller.PolygonExtension;
        var expansionItems = ShapeMenuCatalog.ExpansionItems
            .Where(item => _extension?.AdditionalShapes.Contains(item.Kind) == true).ToArray();
        _items = ShapeMenuCatalog.Rows.SelectMany(row => row).Concat(expansionItems).ToArray();
        var menu = ShapeMenuCatalog.Categories.ToList();
        if (_extension is not null)
        {
            _polygonCategory = menu.Count;
            var basic = expansionItems.Where(item => !TeachingDiagrams.Contains(item.Kind)).ToArray();
            menu.Add(new(basic.Length > 0 ? "controls.shapeMenu.extensions" : "controls.shapeMenu.polygons", basic.Chunk(5).ToArray()));
            foreach (var category in ShapeMenuCatalog.TeachingCategories)
            {
                var rows = category.Rows.SelectMany(row => row).Where(item => controller.CanDrawShape(item.Kind)).Chunk(3).ToArray();
                if (rows.Length > 0) menu.Add(category with { Rows = rows });
            }
        }
        _menuCategories = menu.ToArray();
        _categoryByKind = menu.SelectMany((category, index) => category.Rows.SelectMany(row => row)
            .Select(item => (item.Kind, Index: index))).ToDictionary(item => item.Kind, item => item.Index);
        int basicCount = ShapeMenuCatalog.Categories.Length;
        _categories = new SegmentedSelector(menu.Take(basicCount).Select(category => category.Name).ToArray(), columns: basicCount);
        if (_categories.Content is Grid categoryTabs)
        {
            categoryTabs.ColumnDefinitions[0].Width = new GridLength(2.4, GridUnitType.Star);
        }
        for (int index = 0; index < CategoryCount; index++)
        {
            if (index < basicCount) _categories.SetOptionHelp(index, Loc.T("controls.shapeMenu.categoryHelpFormat", menu[index].Name));
            _categoryBodies.Children.Add(new Border { Visibility = Visibility.Collapsed });
        }
        if (menu.Count > basicCount)
        {
            _libraryButton = new Button { Content = Loc.T("controls.shapeMenu.library"), MinHeight = 36, HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(6, 4, 6, 2), AllowFocusOnInteraction = false };
            AutomationProperties.SetName(_libraryButton, Loc.T("controls.shapeMenu.chooseLibrary"));
            var libraries = new MenuFlyout();
            for (int i = basicCount; i < menu.Count; i++)
            {
                int index = i;
                var entry = new MenuFlyoutItem { Text = menu[index].Name };
                entry.Click += (_, _) => SelectCategory(index);
                libraries.Items.Add(entry);
            }
            _libraryButton.Flyout = libraries;
        }
        _categories.SelectedIndex = 0;
        _categories.SelectionChanged += () => SelectCategory(_categories.SelectedIndex);
        SelectCategory(0);
        var body = new Viewbox
        {
            Width = boardMode ? 240 : 200,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = boardMode ? new Thickness(0, 10, 0, 0) : new Thickness(0),
            Stretch = Stretch.Uniform,
            Child = _categoryBodies,
        };

        var panel = new StackPanel();
        panel.Children.Add(Header);
        panel.Children.Add(_categories);
        if (_libraryButton is not null) panel.Children.Add(_libraryButton);
        panel.Children.Add(body);
        // WPF BorderDrawShape / BoardBorderDrawShape chrome: FloatBarBackground /
        // BoardBarBackground (white@0.75 light both; dark black@0.6 screen / black@0.75 board)
        // with FloatBarBorderBrush, CornerRadius 5 (MainWindow.xaml:6188-6200, 2010-2030).
        Content = new Border
        {
            Background = boardMode && dark
                ? new SolidColorBrush(Windows.UI.Color.FromArgb(191, 0, 0, 0))
                : PopupBrushes.FloatBarBackground(theme),
            BorderBrush = PopupBrushes.ToolPanelBorder(theme),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = panel,
        };
        Loaded += (_, _) => SetSelectionTracking(true);
        Unloaded += (_, _) => SetSelectionTracking(false);
    }

    public void SetSelectionTracking(bool active)
    {
        if (_trackingSelection == active) return;
        _trackingSelection = active;
        if (active)
        {
            _controller.ToolChanged += RefreshSelection;
            _controller.ShapeSelectionChanged += RefreshSelection;
            if (_controller.Tool == InkTool.Shape) SelectCategoryFor(_controller.ShapeKind);
            RefreshSelection();
        }
        else
        {
            _controller.ToolChanged -= RefreshSelection;
            _controller.ShapeSelectionChanged -= RefreshSelection;
            ResetPress();
        }
    }

    private StackPanel BuildPolygonPresets(IPolygonExtension extension, int theme, ShapeMenuCategory category)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (int vertices in extension.PresetVertexCounts)
        {
            var button = new TouchIconButton
            {
                Width = 48, MinHeight = 40, Padding = new Thickness(4), LabelFontSize = 12, Label = Loc.T("controls.shapeMenu.verticesFormat", vertices),
                SelectionBackground = PopupBrushes.FloatBarSelected(), ContentForeground = _foreground,
                HoverBackground = PopupBrushes.FloatBarButtonHover(theme), PressedBackground = PopupBrushes.FloatBarButtonPressed(theme),
            };
            button.SetContent(new Viewbox { Width = 24, Height = 24, Child = BuildPolygonIcon(vertices, _foreground) });
            AutomationProperties.SetName(button, Loc.T("controls.shapeMenu.editablePolygonNameFormat", vertices));
            ToolTipService.SetToolTip(button, Loc.T("controls.shapeMenu.polygonTooltip"));
            ButtonHoldAction.Attach(button, () => Pick(sticky: false), () => Pick(sticky: true));
            _polygonButtons.Add((vertices, button));
            row.Children.Add(button);

            void Pick(bool sticky)
            {
                _controller.SelectPolygon(vertices, sticky);
                SelectionMade?.Invoke(ShapeKind.Polygon, sticky);
            }
        }
        var panel = new StackPanel
        {
            Padding = new Thickness(6, 8, 6, 0), Spacing = 6,
            Children = { new TextBlock { Text = Loc.T("controls.shapeMenu.editablePolygon"), Foreground = _foreground, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center }, row },
        };
        if (category.Rows.Length > 0) panel.Children.Add(BuildCategoryRows(category, _foreground));
        return panel;
    }

    private static Canvas BuildPolygonIcon(int count, Brush foreground)
    {
        var canvas = new Canvas { Width = 30, Height = 30 };
        var polygon = new Microsoft.UI.Xaml.Shapes.Polygon { Stroke = foreground, StrokeThickness = 1.7 };
        for (int vertex = 0; vertex < count; vertex++)
        {
            var (sin, cos) = Math.SinCos(Math.Tau * vertex / count - Math.PI / 2);
            polygon.Points.Add(new(15 + 11 * cos, 15 + 11 * sin));
        }
        canvas.Children.Add(polygon);
        return canvas;
    }

    private void EnsureCategory(int index)
    {
        if (_categoryBodies.Children[index] is not Border) return;
        _categoryBodies.Children[index] = index == _polygonCategory
            ? BuildPolygonPresets(_extension, _theme, _menuCategories[index])
            : BuildCategoryRows(_menuCategories[index], _foreground);
        _categoryBodies.Children[index].Visibility = ShowingAll || index == _selectedCategory ? Visibility.Visible : Visibility.Collapsed;
        RefreshSelection();
    }

    private StackPanel BuildCategoryRows(ShapeMenuCategory category, Brush foreground)
    {
        bool diagrams = category.Rows[0] is { Length: > 0 } first && TeachingDiagrams.Contains(first[0].Kind);
        var rows = new StackPanel { Spacing = diagrams ? 0 : RowOverlap };
        foreach (var items in category.Rows)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Height = diagrams ? DiagramRowHeight : RowHeight };
            foreach (var item in items) row.Children.Add(BuildCell(item, foreground));
            rows.Children.Add(row);
        }
        return rows;
    }

    /// <summary>True = auto-hide armed (E718, default); false = pinned open (E77A).</summary>
    public bool AutoHide
    {
        get => _autoHide;
        set
        {
            _autoHide = value;
            Header.IsPinned = !value;
        }
    }

    private Grid BuildCell(ShapeMenuItem item, Brush fg)
    {
        bool teaching = TeachingDiagrams.Contains(item.Kind);
        var icon = new Viewbox
        {
            Height = teaching ? 29 : RowHeight - item.Margin.Top - item.Margin.Bottom,
            Stretch = Stretch.Uniform,
            Child = ShapeIcons.Create(item.Kind, fg),
        };
        if (item.SlotWidth > 0) icon.Width = item.SlotWidth;
        if (item.Rotation != 0)
        {
            icon.RenderTransformOrigin = new Point(0.5, 0.5);
            icon.RenderTransform = new RotateTransform { Angle = item.Rotation };
        }
        var cell = new Grid
        {
            Margin = teaching ? new Thickness(1) : item.Margin,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Tag = item,
        };
        cell.Children.Add(new SelectionIndicator { CornerRadius = new CornerRadius(4) });
        if (teaching)
        {
            cell.Width = 74;
            var label = new TextBlock { Text = item.Label, FontSize = 11, Foreground = fg, TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 72, HorizontalAlignment = HorizontalAlignment.Center };
            cell.Children.Add(new StackPanel { Children = { icon, label }, Spacing = 2, VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false });
        }
        else cell.Children.Add(icon);
        cell.Children.Add(new FontIcon { Glyph = "\uF60E", FontSize = 9,
            FontFamily = IconFontStyle.Font,
            Foreground = PopupBrushes.Accent(), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed, IsHitTestVisible = false });
        AutomationProperties.SetName(cell, item.Label);
        string instruction = item.Kind == ShapeKind.CoordinateTwoPoint
            ? Loc.T("controls.shapeMenu.hintCoordinateTwoPoint")
            : TeachingDiagrams.HasTerminals(item.Kind) ? Loc.T("controls.shapeMenu.hintTerminals")
            : teaching ? Loc.T("controls.shapeMenu.hintTeaching")
            : item.Kind == ShapeKind.Sector ? Loc.T("controls.shapeMenu.hintSector")
            : item.Kind == ShapeKind.ConeFrustum ? Loc.T("controls.shapeMenu.hintConeFrustum")
            : ShapeGenerator.IsPolygonalFrustum(item.Kind) ? Loc.T("controls.shapeMenu.hintPolygonalFrustum")
            : item.Kind == ShapeKind.RoundedRectangleRing ? Loc.T("controls.shapeMenu.hintRoundedRing")
            : ShapeGenerator.IsRoundedRectangle(item.Kind) ? Loc.T("controls.shapeMenu.hintRoundedRectangle")
            : ShapeGenerator.IsGridShape(item.Kind) ? Loc.T("controls.shapeMenu.hintGrid")
            : ShapeGenerator.IsTwoStepSolid(item.Kind)
            ? item.Kind == ShapeKind.SquarePyramid ? Loc.T("controls.shapeMenu.hintSquarePyramid")
                : item.Kind == ShapeKind.Cube ? Loc.T("controls.shapeMenu.hintCube") : Loc.T("controls.shapeMenu.hintTwoStrokeSolid")
            : Loc.T("controls.shapeMenu.hintDefault");
        AutomationProperties.SetHelpText(cell, Loc.T("controls.shapeMenu.helpFormat", instruction));
        ToolTipService.SetToolTip(cell, Loc.T("controls.shapeMenu.tooltipFormat", item.Label, instruction));
        _cells.Add(cell);
        cell.PointerPressed += OnCellPressed;
        cell.PointerReleased += OnCellReleased;
        cell.PointerMoved += OnCellMoved;
        cell.PointerCanceled += OnCellCancel;
        cell.PointerCaptureLost += OnCellCancel;
        return cell;
    }

    /// <summary>Pick through the same entry point used by pointer release.</summary>
    public void SelectItem(int index, bool sticky = false)
    {
        if (index < 0 || index >= _items.Length) return;
        var item = _items[index];
        SelectCategoryFor(item.Kind);
        _controller.SelectShape(item.Kind, sticky);
        RefreshSelection();
        SelectionMade?.Invoke(item.Kind, sticky);
    }

    private void RefreshSelection()
    {
        foreach (var (vertices, button) in _polygonButtons)
            button.IsSelected = _controller.Tool == InkTool.Shape && _controller.ShapeKind == ShapeKind.Polygon
                && _controller.PolygonVertexCount == vertices;
        foreach (var cell in _cells)
        {
            var item = (ShapeMenuItem)cell.Tag;
            bool selected = _controller.Tool == InkTool.Shape && _controller.ShapeKind == item.Kind;
            cell.Children.OfType<SelectionIndicator>().Single().IsSelected = selected;
            cell.Children.OfType<FontIcon>().Single().Visibility = selected && _controller.StickyShape ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetItemStatus(cell, selected ? _controller.StickyShape ? Loc.T("controls.a11y.continuousDraw") : Loc.T("controls.a11y.selected") : "");
        }
    }

    private void OnCellPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_pressedPointer.HasValue || sender is not Grid cell || cell.Tag is not ShapeMenuItem item) return;
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse
            && !e.GetCurrentPoint(cell).Properties.IsLeftButtonPressed) return;
        _pressedCell = cell;
        _pressedPointer = e.Pointer.PointerId;
        _pressPosition = e.GetCurrentPoint(null).Position;
        _holdFired = false;
        cell.CapturePointer(e.Pointer);
        if (item.LongPress) _holdTimer.Start();
        e.Handled = true;
    }

    private void OnCellMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_pressedPointer != e.Pointer.PointerId) return;
        var position = e.GetCurrentPoint(null).Position;
        double dx = position.X - _pressPosition.X, dy = position.Y - _pressPosition.Y;
        // A small contact wobble is normal on infrared screens. A deliberate move cancels the pick.
        if (dx * dx + dy * dy > 64) ResetPress();
    }

    private void OnHoldTick(object sender, object e)
    {
        if (_pressedCell?.Tag is not ShapeMenuItem item || !_pressedPointer.HasValue) return;
        _holdFired = true;
        _pressedCell.Opacity = .55;
        _controller.SelectShape(item.Kind, sticky: true);
    }

    private void OnCellReleased(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Grid cell || !ReferenceEquals(_pressedCell, cell) || _pressedPointer != e.Pointer.PointerId) return;
        int index = Array.IndexOf(_items, (ShapeMenuItem)cell.Tag);
        bool sticky = _holdFired;
        // ReleasePointerCapture can synchronously raise PointerCaptureLost. Save the result first.
        ResetPress();
        cell.ReleasePointerCapture(e.Pointer);
        SelectItem(index, sticky);
        e.Handled = true;
    }

    private void OnCellCancel(object sender, PointerRoutedEventArgs e)
    {
        if (_pressedPointer == e.Pointer.PointerId) ResetPress();
    }

    private void ResetPress()
    {
        _holdTimer.Stop();
        if (_pressedCell is not null) _pressedCell.Opacity = 1;
        _pressedCell = null;
        _pressedPointer = null;
        _holdFired = false;
    }
}
