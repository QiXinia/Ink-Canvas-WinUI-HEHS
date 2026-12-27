using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using static InkCanvas.Modules.AnalyticGeometry.GeometryToolInput;

namespace InkCanvas.Modules.AnalyticGeometry;

public sealed partial class GeometryWorkbenchWindow
{
    private const string AttachDetachTool = "AttachDetachPoint";
    private sealed record NumberInput(string Name, double Default, double Minimum, double Maximum, bool Integer = false, bool Nonzero = false);
    private sealed record ToolRecipe(GeometryToolInput[] Picks, string Format = null, NumberInput Number = null);
    private sealed record DrawingTool(string Category, string Name, string Command, string Help, string Icon, int GeoGebraMode,
        ToolRecipe[] Recipes, int MinimumPoints = 0, bool CloseAtFirst = false, bool Spatial = false);

    private static NumberInput PositiveLength => new(Loc.T("modules.geometry.tools.inputLength"), 3, 1e-8, 1e6);
    private static NumberInput Radius => new(Loc.T("modules.geometry.tools.inputRadius"), 3, 1e-8, 1e6);
    private static NumberInput Degrees => new(Loc.T("modules.geometry.tools.inputAngleDegrees"), 45, -36000, 36000);

    private static ToolRecipe Pick(params GeometryToolInput[] picks) => new(picks);
    private static DrawingTool PointsTool(string category, string name, string command, string help, string icon, int mode, int count)
        => new(category, name, command, help, icon, mode, [Pick(Enumerable.Repeat(Point, count).ToArray())]);

    private static DrawingTool SpatialTool(string category, string name, string command, string help, string icon, int mode,
        params ToolRecipe[] recipes) => new(category, name, command, help, icon, mode, recipes, Spatial: true);

    // Number dialogs validate the selected tool by identity. Keep one localized set per workbench.
    private DrawingTool[] DrawingTools { get; } =
    [
        new(Loc.T("modules.geometry.tools.groupPointsAndDrawing"), Loc.T("modules.geometry.tools.moveSelect.name"), "", Loc.T("modules.geometry.tools.moveSelect.help"), "move", 0, []),
        PointsTool(Loc.T("modules.geometry.tools.groupPointsAndDrawing"), Loc.T("modules.geometry.tools.point.name"), "Point", Loc.T("modules.geometry.tools.point.help"), "point", 1, 1),
        new(Loc.T("modules.geometry.tools.groupPointsAndDrawing"), Loc.T("modules.geometry.tools.pointOnObject.name"), "PointOnObject", Loc.T("modules.geometry.tools.pointOnObject.help"), "attachpoint", 501, [Pick(ConstraintPath | Region)]),
        new(Loc.T("modules.geometry.tools.groupPointsAndDrawing"), Loc.T("modules.geometry.tools.midpoint.name"), "Midpoint", Loc.T("modules.geometry.tools.midpoint.help"), "midpoint", 19,
            [Pick(Segment | CenteredConic), Pick(Point, Point)]),
        new(Loc.T("modules.geometry.tools.groupPointsAndDrawing"), Loc.T("modules.geometry.tools.intersect.name"), "Intersect", Loc.T("modules.geometry.tools.intersect.help"), "intersect", 5,
            [Pick(Linear, Linear | Conic | Function), Pick(Conic, Linear | Conic), Pick(Function, Function | Linear)]),
        new(Loc.T("modules.geometry.tools.groupPointsAndDrawing"), Loc.T("modules.geometry.tools.attachDetach.name"), AttachDetachTool, Loc.T("modules.geometry.tools.attachDetach.help"), "attachpoint", 67, [Pick(Point)]),
        new(Loc.T("modules.geometry.tools.groupPointsAndDrawing"), Loc.T("modules.geometry.tools.closestPoint.name"), "ClosestPoint", Loc.T("modules.geometry.tools.closestPoint.help"), "attachpoint", 0, [Pick(ConstraintPath, Point)]),
        PointsTool(Loc.T("modules.geometry.tools.groupPointsAndDrawing"), Loc.T("modules.geometry.tools.segment.name"), "Segment", Loc.T("modules.geometry.tools.segment.help"), "segment", 15, 2),
        PointsTool(Loc.T("modules.geometry.tools.groupPointsAndDrawing"), Loc.T("modules.geometry.tools.line.name"), "Line", Loc.T("modules.geometry.tools.line.help"), "line", 2, 2),
        PointsTool(Loc.T("modules.geometry.tools.groupPointsAndDrawing"), Loc.T("modules.geometry.tools.ray.name"), "Ray", Loc.T("modules.geometry.tools.ray.help"), "ray", 18, 2),
        PointsTool(Loc.T("modules.geometry.tools.groupPointsAndDrawing"), Loc.T("modules.geometry.tools.vector.name"), "Vector", Loc.T("modules.geometry.tools.vector.help"), "vector", 7, 2),
        new(Loc.T("modules.geometry.tools.groupPointsAndDrawing"), Loc.T("modules.geometry.tools.fixedLengthSegment.name"), "Segment", Loc.T("modules.geometry.tools.fixedLengthSegment.help"), "segment", 45, [new([Point], Number: PositiveLength)]),
        new(Loc.T("modules.geometry.tools.groupPointsAndDrawing"), Loc.T("modules.geometry.tools.equalVector.name"), "VectorFromPoint", Loc.T("modules.geometry.tools.equalVector.help"), "vector", 37, [Pick(Point, Vector)]),

        new(Loc.T("modules.geometry.tools.groupLinesAndFunctions"), Loc.T("modules.geometry.tools.perpendicularBisector.name"), "PerpendicularBisector", Loc.T("modules.geometry.tools.perpendicularBisector.help"), "perpbisector", 8,
            [Pick(Segment), Pick(Point, Point)]),
        new(Loc.T("modules.geometry.tools.groupLinesAndFunctions"), Loc.T("modules.geometry.tools.angleBisector.name"), "AngleBisector", Loc.T("modules.geometry.tools.angleBisector.help"), "anglebisector", 9,
            [Pick(Linear, Linear), Pick(Point, Point, Point)]),
        new(Loc.T("modules.geometry.tools.groupLinesAndFunctions"), Loc.T("modules.geometry.tools.parallel.name"), "Parallel", Loc.T("modules.geometry.tools.parallel.help"), "parallel", 3,
            [Pick(Point, Linear), new([Linear, Point], "Parallel({1},{0})")]),
        new(Loc.T("modules.geometry.tools.groupLinesAndFunctions"), Loc.T("modules.geometry.tools.perpendicular.name"), "Perpendicular", Loc.T("modules.geometry.tools.perpendicular.help"), "perpbisector", 4,
            [Pick(Point, Linear), new([Linear, Point], "Perpendicular({1},{0})")]),
        new(Loc.T("modules.geometry.tools.groupLinesAndFunctions"), Loc.T("modules.geometry.tools.tangent.name"), "Tangent", Loc.T("modules.geometry.tools.tangent.help"), "tangent", 13,
            [Pick(Point, Function | Conic), Pick(Linear, Conic), Pick(Conic, Conic),
                new([Conic, Point | Linear], "Tangent({1},{0})"), new([Function, Point], "Tangent({1},{0})")]),
        new(Loc.T("modules.geometry.tools.groupLinesAndFunctions"), Loc.T("modules.geometry.tools.polar.name"), "Polar", Loc.T("modules.geometry.tools.polar.help"), "tangent", 44,
            [Pick(Point, Conic), new([Linear | Vector, Conic], "Diameter({0},{1})")]),
        new(Loc.T("modules.geometry.tools.groupLinesAndFunctions"), Loc.T("modules.geometry.tools.fitLine.name"), "FitLine", Loc.T("modules.geometry.tools.fitLine.help"), "fitline", 58, [], MinimumPoints: 2),
        new(Loc.T("modules.geometry.tools.groupLinesAndFunctions"), Loc.T("modules.geometry.tools.locus.name"), "Locus", Loc.T("modules.geometry.tools.locus.help"), "curve", 47, [Pick(Point, PathPoint)]),
        new(Loc.T("modules.geometry.tools.groupLinesAndFunctions"), Loc.T("modules.geometry.tools.root.name"), "Root", Loc.T("modules.geometry.tools.root.help"), "intersect", 76, [Pick(Function)]),
        new(Loc.T("modules.geometry.tools.groupLinesAndFunctions"), Loc.T("modules.geometry.tools.extremum.name"), "Extremum", Loc.T("modules.geometry.tools.extremum.help"), "curve", 75, [Pick(Function)]),

        new(Loc.T("modules.geometry.tools.groupPolygons"), Loc.T("modules.geometry.tools.polygon.name"), "Polygon", Loc.T("modules.geometry.tools.polygon.help"), "polygon", 16, [], 3, true),
        new(Loc.T("modules.geometry.tools.groupPolygons"), Loc.T("modules.geometry.tools.polyline.name"), "PolyLine", Loc.T("modules.geometry.tools.polyline.help"), "polyline", 65, [], 2),
        new(Loc.T("modules.geometry.tools.groupPolygons"), Loc.T("modules.geometry.tools.regularPolygon.name"), "RegularPolygon", Loc.T("modules.geometry.tools.regularPolygon.help"), "polygon", 51,
            [new([Point, Point], Number: new(Loc.T("modules.geometry.tools.inputSideCount"), 5, 3, 256, true))]),
        new(Loc.T("modules.geometry.tools.groupPolygons"), Loc.T("modules.geometry.tools.rigidPolygon.name"), "RigidPolygon", Loc.T("modules.geometry.tools.rigidPolygon.help"), "polygon", 64, [], 3, true),
        new(Loc.T("modules.geometry.tools.groupPolygons"), Loc.T("modules.geometry.tools.vectorPolygon.name"), "VectorPolygon", Loc.T("modules.geometry.tools.vectorPolygon.help"), "polygon", 70, [], 3, true),
        new(Loc.T("modules.geometry.tools.groupPolygons"), Loc.T("modules.geometry.tools.intersectPath.name"), "IntersectPath", Loc.T("modules.geometry.tools.intersectPath.help"), "intersect", 69,
            [Pick(PolygonRegion, PolygonRegion | Linear), Pick(Linear, PolygonRegion)]),
        new(Loc.T("modules.geometry.tools.groupPolygons"), Loc.T("modules.geometry.tools.union.name"), "Union", Loc.T("modules.geometry.tools.union.help"), "polygon", 0,
            [Pick(PolygonRegion, PolygonRegion)]),
        new(Loc.T("modules.geometry.tools.groupPolygons"), Loc.T("modules.geometry.tools.difference.name"), "Difference", Loc.T("modules.geometry.tools.difference.help"), "polygon", 0,
            [Pick(PolygonRegion, PolygonRegion)]),
        new(Loc.T("modules.geometry.tools.groupPointSets"), Loc.T("modules.geometry.tools.convexHull.name"), "ConvexHull", Loc.T("modules.geometry.tools.convexHull.help"), "polygon", 0, [], MinimumPoints: 2),
        new(Loc.T("modules.geometry.tools.groupPointSets"), Loc.T("modules.geometry.tools.minimumSpanningTree.name"), "MinimumSpanningTree", Loc.T("modules.geometry.tools.minimumSpanningTree.help"), "polyline", 0, [], MinimumPoints: 2),
        new(Loc.T("modules.geometry.tools.groupPointSets"), Loc.T("modules.geometry.tools.delaunay.name"), "DelaunayTriangulation", Loc.T("modules.geometry.tools.delaunay.help"), "polygon", 0, [], MinimumPoints: 3),
        new(Loc.T("modules.geometry.tools.groupPointSets"), Loc.T("modules.geometry.tools.voronoi.name"), "Voronoi", Loc.T("modules.geometry.tools.voronoi.help"), "polygon", 0, [], MinimumPoints: 2),
        new(Loc.T("modules.geometry.tools.groupPointSets"), Loc.T("modules.geometry.tools.travelingSalesman.name"), "TravelingSalesman", Loc.T("modules.geometry.tools.travelingSalesman.help"), "polyline", 0, [], MinimumPoints: 2),

        PointsTool(Loc.T("modules.geometry.tools.groupCirclesAndConics"), Loc.T("modules.geometry.tools.circle.name"), "Circle", Loc.T("modules.geometry.tools.circle.help"), "circle", 10, 2),
        new(Loc.T("modules.geometry.tools.groupCirclesAndConics"), Loc.T("modules.geometry.tools.fixedRadiusCircle.name"), "Circle", Loc.T("modules.geometry.tools.fixedRadiusCircle.help"), "circle", 34, [new([Point], Number: Radius)]),
        PointsTool(Loc.T("modules.geometry.tools.groupCirclesAndConics"), Loc.T("modules.geometry.tools.threePointCircle.name"), "Circumcircle", Loc.T("modules.geometry.tools.threePointCircle.help"), "circumcircle", 11, 3),
        PointsTool(Loc.T("modules.geometry.tools.groupCirclesAndConics"), Loc.T("modules.geometry.tools.incircle.name"), "Incircle", Loc.T("modules.geometry.tools.incircle.help"), "circle", 0, 3),
        new(Loc.T("modules.geometry.tools.groupCirclesAndConics"), Loc.T("modules.geometry.tools.compass.name"), "Compass", Loc.T("modules.geometry.tools.compass.help"), "circle", 53,
            [Pick(Segment | Circle, Point), Pick(Point, Point, Point)]),
        PointsTool(Loc.T("modules.geometry.tools.groupCirclesAndConics"), Loc.T("modules.geometry.tools.arc.name"), "Arc", Loc.T("modules.geometry.tools.arc.help"), "arc", 20, 3),
        PointsTool(Loc.T("modules.geometry.tools.groupCirclesAndConics"), Loc.T("modules.geometry.tools.sector.name"), "Sector", Loc.T("modules.geometry.tools.sector.help"), "sector", 21, 3),
        PointsTool(Loc.T("modules.geometry.tools.groupCirclesAndConics"), Loc.T("modules.geometry.tools.circumscribedArc.name"), "Circumarc", Loc.T("modules.geometry.tools.circumscribedArc.help"), "arc", 22, 3),
        PointsTool(Loc.T("modules.geometry.tools.groupCirclesAndConics"), Loc.T("modules.geometry.tools.circumscribedSector.name"), "Circumsector", Loc.T("modules.geometry.tools.circumscribedSector.help"), "sector", 23, 3),
        PointsTool(Loc.T("modules.geometry.tools.groupCirclesAndConics"), Loc.T("modules.geometry.tools.semicircle.name"), "Semicircle", Loc.T("modules.geometry.tools.semicircle.help"), "semicircle", 24, 2),
        PointsTool(Loc.T("modules.geometry.tools.groupCirclesAndConics"), Loc.T("modules.geometry.tools.ellipse.name"), "Ellipse", Loc.T("modules.geometry.tools.ellipse.help"), "ellipse", 55, 3),
        PointsTool(Loc.T("modules.geometry.tools.groupCirclesAndConics"), Loc.T("modules.geometry.tools.hyperbola.name"), "Hyperbola", Loc.T("modules.geometry.tools.hyperbola.help"), "hyperbola", 56, 3),
        new(Loc.T("modules.geometry.tools.groupCirclesAndConics"), Loc.T("modules.geometry.tools.parabola.name"), "Parabola", Loc.T("modules.geometry.tools.parabola.help"), "curve", 57,
            [Pick(Point, Linear), new([Linear, Point], "Parabola({1},{0})")]),
        PointsTool(Loc.T("modules.geometry.tools.groupCirclesAndConics"), Loc.T("modules.geometry.tools.fivePointConic.name"), "Conic", Loc.T("modules.geometry.tools.fivePointConic.help"), "ellipse", 12, 5),

        new(Loc.T("modules.geometry.tools.groupMeasurements"), Loc.T("modules.geometry.tools.angle.name"), "Angle", Loc.T("modules.geometry.tools.angle.help"), "anglebisector", 36,
            [Pick(Point, Point, Point), Pick(Linear | Vector, Linear | Vector), Pick(PolygonRegion)]),
        new(Loc.T("modules.geometry.tools.groupMeasurements"), Loc.T("modules.geometry.tools.fixedAngle.name"), "Angle", Loc.T("modules.geometry.tools.fixedAngle.help"), "anglebisector", 46,
            [new([Point, Point], Number: Degrees)]),
        new(Loc.T("modules.geometry.tools.groupMeasurements"), Loc.T("modules.geometry.tools.distanceLength.name"), "Distance", Loc.T("modules.geometry.tools.distanceLength.help"), "measure", 38,
            [new([FiniteLength], "Length({0})"), new([PolygonRegion | Circle | GeometryToolInput.Ellipse], "Perimeter({0})"),
                Pick(Point, Point | Linear), new([InfiniteLine, Point], "Distance({1},{0})")]),
        new(Loc.T("modules.geometry.tools.groupMeasurements"), Loc.T("modules.geometry.tools.area.name"), "Area", Loc.T("modules.geometry.tools.area.help"), "polygon", 49, [Pick(AreaRegion)]),
        new(Loc.T("modules.geometry.tools.groupMeasurements"), Loc.T("modules.geometry.tools.slope.name"), "Slope", Loc.T("modules.geometry.tools.slope.help"), "fitline", 50, [Pick(Linear)]),
        new(Loc.T("modules.geometry.tools.groupMeasurements"), Loc.T("modules.geometry.tools.relation.name"), "Relation", Loc.T("modules.geometry.tools.relation.help"), "measure", 14,
            [Pick(Point, Point | Linear | Conic), Pick(Linear, Linear | Point | Conic), Pick(Conic, Linear | Point)]),

        new(Loc.T("modules.geometry.tools.groupTransforms"), Loc.T("modules.geometry.tools.reflectLine.name"), "Reflect", Loc.T("modules.geometry.tools.reflectLine.help"), "reflect", 30, [Pick(Transformable, Linear)]),
        new(Loc.T("modules.geometry.tools.groupTransforms"), Loc.T("modules.geometry.tools.reflectPoint.name"), "Reflect", Loc.T("modules.geometry.tools.reflectPoint.help"), "reflect", 29, [Pick(Transformable, Point)]),
        new(Loc.T("modules.geometry.tools.groupTransforms"), Loc.T("modules.geometry.tools.inversion.name"), "Reflect", Loc.T("modules.geometry.tools.inversion.help"), "circle", 54, [Pick(Transformable, Circle)]),
        new(Loc.T("modules.geometry.tools.groupTransforms"), Loc.T("modules.geometry.tools.translateByVector.name"), "Translate", Loc.T("modules.geometry.tools.translateByVector.help"), "vector", 31, [Pick(Transformable, Vector)]),
        new(Loc.T("modules.geometry.tools.groupTransforms"), Loc.T("modules.geometry.tools.rotateAngle.name"), "Rotate", Loc.T("modules.geometry.tools.rotateAngle.help"), "rotate", 32,
            [new([Transformable, Point], "Rotate({0},{2}*pi/180,{1})", Degrees)]),
        new(Loc.T("modules.geometry.tools.groupTransforms"), Loc.T("modules.geometry.tools.dilate.name"), "Dilate", Loc.T("modules.geometry.tools.dilate.help"), "polygon", 33,
            [new([Transformable, Point], "Dilate({0},{2},{1})", new(Loc.T("modules.geometry.tools.inputScaleFactor"), 2, -1e6, 1e6))]),

        SpatialTool(Loc.T("modules.geometry.tools.groupSpatialPlanesAndCurves"), Loc.T("modules.geometry.tools.planeThroughThreePoints.name"), "Plane", Loc.T("modules.geometry.tools.planeThroughThreePoints.help"), "plane", 510, Pick(Point, Point, Point)),
        SpatialTool(Loc.T("modules.geometry.tools.groupSpatialPlanesAndCurves"), Loc.T("modules.geometry.tools.plane.name"), "Plane", Loc.T("modules.geometry.tools.plane.help"), "plane", 511,
            Pick(PolygonRegion | Circle), Pick(InfiniteLine, InfiniteLine), Pick(Point, Linear), new([Linear, Point], "Plane({1},{0})")),
        SpatialTool(Loc.T("modules.geometry.tools.groupSpatialPlanesAndCurves"), Loc.T("modules.geometry.tools.parallelPlane.name"), "ParallelPlane", Loc.T("modules.geometry.tools.parallelPlane.help"), "plane", 513,
            Pick(Point, Plane), new([Plane, Point], "ParallelPlane({1},{0})")),
        SpatialTool(Loc.T("modules.geometry.tools.groupSpatialPlanesAndCurves"), Loc.T("modules.geometry.tools.perpendicularPlane.name"), "PerpendicularPlane", Loc.T("modules.geometry.tools.perpendicularPlane.help"), "plane", 512,
            Pick(Point, Linear | Vector), new([Linear | Vector, Point], "PerpendicularPlane({1},{0})")),
        SpatialTool(Loc.T("modules.geometry.tools.groupSpatialPlanesAndCurves"), Loc.T("modules.geometry.tools.spatialPerpendicular.name"), "Perpendicular", Loc.T("modules.geometry.tools.spatialPerpendicular.help"), "perpbisector", 514,
            Pick(Point, Plane), new([Point, Linear], "Perpendicular({0},{1},space)")),
        SpatialTool(Loc.T("modules.geometry.tools.groupSpatialPlanesAndCurves"), Loc.T("modules.geometry.tools.spatialCircle.name"), "Circle", Loc.T("modules.geometry.tools.spatialCircle.help"), "circle", 550,
            new ToolRecipe([Point, Plane | Linear | Vector], "Circle({0},{2},{1})", Radius)),
        SpatialTool(Loc.T("modules.geometry.tools.groupSpatialPlanesAndCurves"), Loc.T("modules.geometry.tools.axisCircle.name"), "Circle", Loc.T("modules.geometry.tools.axisCircle.help"), "circle", 551, Pick(InfiniteLine, Point)),
        SpatialTool(Loc.T("modules.geometry.tools.groupSpatialPlanesAndCurves"), Loc.T("modules.geometry.tools.spatialIntersect.name"), "Intersect", Loc.T("modules.geometry.tools.spatialIntersect.help"), "intersect", 69,
            Pick(Plane, Plane | Linear | Solid | Surface), Pick(Linear | Solid | Surface, Plane),
            new([Plane, PolygonRegion], "IntersectPath({0},{1})"), new([PolygonRegion, Plane], "IntersectPath({0},{1})"),
            Pick(Solid | Surface, Solid | Surface)),

        SpatialTool(Loc.T("modules.geometry.tools.groupSolidsAndSections"), Loc.T("modules.geometry.tools.sphereTwoPoints.name"), "Sphere", Loc.T("modules.geometry.tools.sphereTwoPoints.help"), "sphere", 521, Pick(Point, Point)),
        SpatialTool(Loc.T("modules.geometry.tools.groupSolidsAndSections"), Loc.T("modules.geometry.tools.fixedRadiusSphere.name"), "Sphere", Loc.T("modules.geometry.tools.fixedRadiusSphere.help"), "sphere", 520, new ToolRecipe([Point], Number: Radius)),
        SpatialTool(Loc.T("modules.geometry.tools.groupSolidsAndSections"), Loc.T("modules.geometry.tools.cylinder.name"), "Cylinder", Loc.T("modules.geometry.tools.cylinder.help"), "cylinder", 523, new ToolRecipe([Point, Point], Number: Radius)),
        SpatialTool(Loc.T("modules.geometry.tools.groupSolidsAndSections"), Loc.T("modules.geometry.tools.cone.name"), "Cone", Loc.T("modules.geometry.tools.cone.help"), "cone", 522, new ToolRecipe([Point, Point], Number: Radius)),
        SpatialTool(Loc.T("modules.geometry.tools.groupSolidsAndSections"), Loc.T("modules.geometry.tools.cube.name"), "Cube", Loc.T("modules.geometry.tools.cube.help"), "solid", 536,
            Pick(PolygonRegion), new([Point, Point], "GgbRegularSolid(\"Cube\",{0},{1})")),
        SpatialTool(Loc.T("modules.geometry.tools.groupSolidsAndSections"), Loc.T("modules.geometry.tools.tetrahedron.name"), "GgbRegularSolid", Loc.T("modules.geometry.tools.tetrahedron.help"), "pyramid", 537,
            new([PolygonRegion], "GgbRegularSolid(\"Tetrahedron\",{0})"), new([Point, Point], "GgbRegularSolid(\"Tetrahedron\",{0},{1})")),
        SpatialTool(Loc.T("modules.geometry.tools.groupSolidsAndSections"), Loc.T("modules.geometry.tools.prism.name"), "Prism", Loc.T("modules.geometry.tools.prism.help"), "solid", 531, Pick(PolygonRegion, Point)),
        SpatialTool(Loc.T("modules.geometry.tools.groupSolidsAndSections"), Loc.T("modules.geometry.tools.pyramid.name"), "Pyramid", Loc.T("modules.geometry.tools.pyramid.help"), "pyramid", 533, Pick(PolygonRegion, Point)),
        SpatialTool(Loc.T("modules.geometry.tools.groupSolidsAndSections"), Loc.T("modules.geometry.tools.extrude.name"), "Prism", Loc.T("modules.geometry.tools.extrude.help"), "solid", 532,
            new ToolRecipe([PolygonRegion], Number: new(Loc.T("modules.geometry.tools.inputHeight"), 3, -1e6, 1e6, Nonzero: true)),
            new ToolRecipe([Circle], "Cylinder({0},{1})", new(Loc.T("modules.geometry.tools.inputHeight"), 3, -1e6, 1e6, Nonzero: true))),
        SpatialTool(Loc.T("modules.geometry.tools.groupSolidsAndSections"), Loc.T("modules.geometry.tools.coneByHeight.name"), "Pyramid", Loc.T("modules.geometry.tools.coneByHeight.help"), "pyramid", 534,
            new ToolRecipe([PolygonRegion], Number: new(Loc.T("modules.geometry.tools.inputHeight"), 3, -1e6, 1e6, Nonzero: true)),
            new ToolRecipe([Circle], "Cone({0},{1})", new(Loc.T("modules.geometry.tools.inputHeight"), 3, -1e6, 1e6, Nonzero: true))),
        SpatialTool(Loc.T("modules.geometry.tools.groupSolidsAndSections"), Loc.T("modules.geometry.tools.net.name"), "Net", Loc.T("modules.geometry.tools.net.help"), "solid", 535,
            new ToolRecipe([Solid], Number: new(Loc.T("modules.geometry.tools.inputUnfoldRatio"), 1, 0, 1))),
        SpatialTool(Loc.T("modules.geometry.tools.groupSolidsAndSections"), Loc.T("modules.geometry.tools.surfaceOfRevolution.name"), "Revolve", Loc.T("modules.geometry.tools.surfaceOfRevolution.help"), "curve", 538,
            new ToolRecipe([Curve | Function | Segment, InfiniteLine], "Revolve({0},{1},{2}*pi/180)", Degrees)),
        SpatialTool(Loc.T("modules.geometry.tools.groupSpatialMeasurements"), Loc.T("modules.geometry.tools.volume.name"), "Volume", Loc.T("modules.geometry.tools.volume.help"), "measure", 560, Pick(Solid)),
        SpatialTool(Loc.T("modules.geometry.tools.groupSpatialMeasurements"), Loc.T("modules.geometry.tools.surfaceArea.name"), "SurfaceArea", Loc.T("modules.geometry.tools.surfaceArea.help"), "measure", 49, Pick(Solid | Surface)),
        SpatialTool(Loc.T("modules.geometry.tools.groupSpatialMeasurements"), Loc.T("modules.geometry.tools.planeReflection.name"), "Reflect", Loc.T("modules.geometry.tools.planeReflection.help"), "reflect", 571, Pick(Transformable, Plane)),
        SpatialTool(Loc.T("modules.geometry.tools.groupSpatialMeasurements"), Loc.T("modules.geometry.tools.rotateAroundLine.name"), "Rotate", Loc.T("modules.geometry.tools.rotateAroundLine.help"), "reflect", 570,
            new ToolRecipe([Transformable, Linear], "Rotate({0},{2}*pi/180,{1})", Degrees)),
    ];

    private readonly List<TouchIconButton> _toolButtons = new();
    private readonly List<UIElement> _spatialToolGroups = new();
    private bool? _spatialToolsVisible;
    private int _activeToolIndex;

    private FrameworkElement BuildToolsPanel()
    {
        var panel = new StackPanel { Spacing = 14, Padding = new Thickness(12, 8, 12, 16) };
        _toolButtons.Clear();
        _spatialToolGroups.Clear();
        _spatialToolsVisible = null;
        for (int i = 0; i < DrawingTools.Length; i++) _toolButtons.Add(null);

        var groups = DrawingTools.Select((tool, index) => (tool, index)).GroupBy(item => item.tool.Category);
        foreach (var group in groups.OrderBy(group => group.Key == Loc.T("modules.geometry.tools.groupPointsAndDrawing") ? 0 : group.First().tool.Spatial ? 1 : 2))
        {
            var heading = new TextBlock
            {
                Text = group.Key,
                FontSize = 13,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Opacity = 0.72,
                Margin = new Thickness(2, 2, 0, 0),
            };
            panel.Children.Add(heading);

            var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
            const int columns = 3;
            for (int c = 0; c < columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var items = group.ToArray();
            int rows = (items.Length + columns - 1) / columns;
            for (int r = 0; r < rows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            for (int k = 0; k < items.Length; k++)
            {
                var (tool, toolIndex) = items[k];
                var button = new TouchIconButton
                {
                    Label = tool.Name,
                    LabelFontSize = 11,
                    IconAreaHeight = 30,
                    MinHeight = 62,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(4, 6, 4, 6),
                    CornerRadius = new CornerRadius(10),
                };
                button.SetContent(CreateToolGlyph(tool.Icon));
                AutomationProperties.SetName(button, Loc.T("modules.geometry.tools.namePrefix") + tool.Name);
                ToolTipService.SetToolTip(button, tool.Help);
                int captured = toolIndex;
                button.Click += (_, _) => SelectTool(captured);
                Grid.SetColumn(button, k % columns);
                Grid.SetRow(button, k / columns);
                grid.Children.Add(button);
                _toolButtons[toolIndex] = button;
            }
            panel.Children.Add(grid);
            if (items[0].tool.Spatial)
            {
                _spatialToolGroups.Add(heading);
                _spatialToolGroups.Add(grid);
            }
        }

        UpdateSpatialTools();
        SelectTool(0);
        return new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    private void UpdateSpatialTools()
    {
        bool spatial = ActiveGraphics.ThreeDimensional;
        if (_spatialToolsVisible == spatial) return;
        _spatialToolsVisible = spatial;
        foreach (var group in _spatialToolGroups) group.Visibility = spatial ? Visibility.Visible : Visibility.Collapsed;
        if (!spatial && DrawingTools[_activeToolIndex].Spatial) SelectTool(0);
        else if (_activeToolIndex > 0) ClearToolSelection();
    }

    private void SelectTool(int index)
    {
        int previous = _activeToolIndex;
        _activeToolIndex = Math.Clamp(index, 0, DrawingTools.Length - 1);
        if (DrawingTools[_activeToolIndex].Spatial && !ActiveGraphics.ThreeDimensional) _activeToolIndex = 0;
        SyncToolTarget();
        ClearToolSelection();
        for (int i = 0; i < _toolButtons.Count; i++)
            if (_toolButtons[i] is not null) _toolButtons[i].IsSelected = i == _activeToolIndex;

        var tool = DrawingTools[_activeToolIndex];
        if (_toolBanner is not null)
            _toolBanner.Visibility = _activeToolIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (previous != _activeToolIndex)
            DispatchEvent("", "OnSetMode", tool.GeoGebraMode.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private void SyncToolTarget()
    {
        BindTool(_primaryView);
        BindTool(_secondaryView);
        BindTool(_spatialView);

        void BindTool(ConstructionView view)
        {
            if (view is null) return;
            view.ConstructionToolActive = _activeToolIndex > 0 && ReferenceEquals(view, _view);
            view.AcceptToolObject = view.ConstructionToolActive ? AcceptToolObject : null;
        }
    }

    private static UIElement CreateToolGlyph(string kind)
    {
        var canvas = new Canvas { Width = 28, Height = 28 };
        var accent = new SolidColorBrush(Color.FromArgb(255, 34, 105, 222));
        var line = new SolidColorBrush(Color.FromArgb(255, 72, 86, 106));
        void Dot(double x, double y, Brush fill = null)
        {
            var e = new Ellipse { Width = 6.5, Height = 6.5, Fill = fill ?? accent, Stroke = new SolidColorBrush(Microsoft.UI.Colors.White), StrokeThickness = 1 };
            Canvas.SetLeft(e, x - 3.25); Canvas.SetTop(e, y - 3.25); canvas.Children.Add(e);
        }
        void Seg(double x1, double y1, double x2, double y2, Brush stroke = null)
            => canvas.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = stroke ?? line, StrokeThickness = 1.8 });

        switch (kind)
        {
            case "move":
                canvas.Children.Add(new Polygon
                {
                    Points = new PointCollection { new(7, 4), new(7, 22), new(12, 17), new(16, 23), new(19, 21), new(15, 15), new(22, 15) },
                    Fill = line,
                });
                break;
            case "point":
                Dot(14, 14);
                break;
            case "attachpoint":
                Seg(4, 20, 24, 20); Seg(14, 8, 14, 20, accent); Dot(14, 8); Dot(14, 20, line);
                break;
            case "segment":
                Seg(6, 22, 22, 6); Dot(6, 22); Dot(22, 6);
                break;
            case "line":
                Seg(3, 25, 25, 3); Dot(9, 19); Dot(19, 9);
                break;
            case "ray":
                Seg(6, 22, 25, 3); Dot(6, 22); Dot(17, 11);
                break;
            case "vector":
                Seg(6, 22, 22, 6, accent); Seg(22, 6, 15, 7, accent); Seg(22, 6, 21, 13, accent); Dot(6, 22);
                break;
            case "circle":
            case "circumcircle":
                var c = new Ellipse { Width = 20, Height = 20, Stroke = line, StrokeThickness = 1.8 };
                Canvas.SetLeft(c, 4); Canvas.SetTop(c, 4); canvas.Children.Add(c);
                if (kind == "circle") { Dot(14, 14); Dot(24, 14); }
                else { Dot(14, 4); Dot(5, 18); Dot(23, 18); }
                break;
            case "midpoint":
                Seg(5, 22, 23, 6); Dot(5, 22, line); Dot(23, 6, line); Dot(14, 14, accent);
                break;
            case "perpbisector":
                Seg(5, 20, 23, 20); Seg(14, 4, 14, 24, accent); Dot(5, 20); Dot(23, 20);
                break;
            case "anglebisector":
                Seg(6, 22, 24, 22); Seg(6, 22, 18, 5); Seg(6, 22, 23, 12, accent); Dot(6, 22);
                break;
            case "parallel":
                Seg(4, 17, 18, 3); Seg(10, 24, 24, 10, accent); Dot(17, 17);
                break;
            case "intersect":
                Seg(4, 22, 24, 6); Seg(4, 6, 24, 22); Dot(14, 14);
                break;
            case "polyline":
            case "curve":
                Seg(4, 20, 10, 7); Seg(10, 7, 17, 18); Seg(17, 18, 24, 9);
                Dot(4, 20); Dot(24, 9);
                break;
            case "fitline":
                Seg(4, 22, 24, 6, accent); Dot(6, 19, line); Dot(13, 17, line); Dot(20, 7, line);
                break;
            case "measure":
                Seg(4, 16, 24, 16, accent); Seg(4, 10, 4, 22); Seg(24, 10, 24, 22); Seg(14, 12, 14, 16);
                break;
            case "reflect":
                Seg(14, 3, 14, 25); Seg(4, 20, 10, 8); Seg(24, 20, 18, 8, accent);
                break;
            case "polygon":
                canvas.Children.Add(new Polygon
                {
                    Points = new PointCollection { new(14, 5), new(23, 22), new(5, 22) },
                    Fill = new SolidColorBrush(Color.FromArgb(46, 34, 105, 222)),
                    Stroke = line,
                    StrokeThickness = 1.6,
                });
                Dot(14, 5); Dot(23, 22); Dot(5, 22);
                break;
            case "plane":
                canvas.Children.Add(new Polygon
                {
                    Points = new PointCollection { new(8, 7), new(24, 7), new(20, 21), new(4, 21) },
                    Fill = new SolidColorBrush(Color.FromArgb(46, 34, 105, 222)),
                    Stroke = accent,
                    StrokeThickness = 1.6,
                });
                Dot(8, 7); Dot(24, 7); Dot(4, 21);
                break;
            case "solid":
                Seg(5, 10, 16, 10); Seg(16, 10, 16, 24); Seg(16, 24, 5, 24); Seg(5, 24, 5, 10);
                Seg(5, 10, 12, 4); Seg(12, 4, 23, 4); Seg(23, 4, 23, 18);
                Seg(16, 10, 23, 4, accent); Seg(16, 24, 23, 18, accent);
                break;
            case "pyramid":
                Seg(14, 4, 4, 20); Seg(14, 4, 17, 25, accent); Seg(14, 4, 24, 18);
                Seg(4, 20, 17, 25); Seg(17, 25, 24, 18); Seg(24, 18, 4, 20);
                break;
            case "sphere":
                var outline = new Ellipse { Width = 22, Height = 22, Stroke = line, StrokeThickness = 1.6 };
                var equator = new Ellipse { Width = 22, Height = 9, Stroke = accent, StrokeThickness = 1.4 };
                Canvas.SetLeft(outline, 3); Canvas.SetTop(outline, 3); canvas.Children.Add(outline);
                Canvas.SetLeft(equator, 3); Canvas.SetTop(equator, 9.5); canvas.Children.Add(equator);
                break;
            case "cylinder":
            case "cone":
                var baseRim = new Ellipse { Width = 20, Height = 8, Stroke = accent, StrokeThickness = 1.6 };
                Canvas.SetLeft(baseRim, 4); Canvas.SetTop(baseRim, 17); canvas.Children.Add(baseRim);
                if (kind == "cylinder")
                {
                    var topRim = new Ellipse { Width = 20, Height = 8, Stroke = line, StrokeThickness = 1.6 };
                    Canvas.SetLeft(topRim, 4); Canvas.SetTop(topRim, 3); canvas.Children.Add(topRim);
                    Seg(4, 7, 4, 21); Seg(24, 7, 24, 21);
                }
                else { Seg(14, 3, 4, 21); Seg(14, 3, 24, 21); }
                break;
            default:
                var arc = new Ellipse { Width = 18, Height = 18, Stroke = accent, StrokeThickness = 1.8 };
                Canvas.SetLeft(arc, 5); Canvas.SetTop(arc, 5); canvas.Children.Add(arc);
                Dot(14, 14);
                break;
        }
        return canvas;
    }


    private static (string Group, string Name, string Input)[] Examples => new[]
    {
        (Loc.T("modules.geometry.examples.groupLines"), Loc.T("modules.geometry.examples.twoPointLineMidpoint"), "A=(-3,0);B=(3,2);l=Line(A,B);M=Midpoint(A,B)"),
        (Loc.T("modules.geometry.examples.groupLines"), Loc.T("modules.geometry.examples.perpendicularParallel"), "A=(1,3);l=Line((-3,0),(4,1));p=Perpendicular(A,l);q=Parallel(A,l)"),
        (Loc.T("modules.geometry.examples.groupLines"), Loc.T("modules.geometry.examples.circleTangent"), "c=Circle((0,0),3);A=(5,0);g=Tangent(A,c)"),
        (Loc.T("modules.geometry.examples.groupLines"), Loc.T("modules.geometry.examples.twoCircleIntersection"), "c=Circle((0,0),3);d=Circle((3,0),2);I=Intersect(c,d)"),
        (Loc.T("modules.geometry.examples.groupLines"), Loc.T("modules.geometry.examples.regularPolygon"), "g=RegularPolygon((-2,0),(2,0),6)"),
        (Loc.T("modules.geometry.examples.groupTransforms"), Loc.T("modules.geometry.examples.rotationTranslation"), "g=Polygon((0,0),(3,0),(1,2));h=Rotate(g,pi/3,(0,0));k=Translate(h,Vector((3,2)))"),
        (Loc.T("modules.geometry.examples.groupTransforms"), Loc.T("modules.geometry.examples.circleInversion"), "c=Circle((0,0),3);A=(4,2);B=Reflect(A,c)"),
        (Loc.T("modules.geometry.examples.groupTransforms"), Loc.T("modules.geometry.examples.relationshipTest"), "l=Line((0,0),(2,1));m=Parallel((0,3),l);r=Relation(l,m,\"parallel\")"),
        (Loc.T("modules.geometry.examples.groupFunctions"), Loc.T("modules.geometry.examples.parameterDrivenFunction"), "a=1;f(x)=a*sin(x);d=Derivative(f,x);R=Root(f);E=Extremum(f)"),
        (Loc.T("modules.geometry.examples.groupFunctions"), Loc.T("modules.geometry.examples.ellipseFoci"), "c=Ellipse((-3,0),(3,0),5);F=Focus(c);d=Directrix(c)"),
        (Loc.T("modules.geometry.examples.groupFunctions"), Loc.T("modules.geometry.examples.hyperbolaAsymptotes"), "c=Hyperbola((-4,0),(4,0),2);a=Asymptote(c)"),
        (Loc.T("modules.geometry.examples.groupFunctions"), Loc.T("modules.geometry.examples.implicitCurve"), "a=2;g=x^3+y^3-3*a*x*y=0"),
        (Loc.T("modules.geometry.examples.groupFunctions"), Loc.T("modules.geometry.examples.parametricPolar"), "g=Curve(4*cos(t),3*sin(t),t,0,2*pi);h=PolarCurve(3*cos(5*t),0,2*pi)"),
        (Loc.T("modules.geometry.examples.groupFunctions"), Loc.T("modules.geometry.examples.inequalityRegion"), "g=x>=0 && y>=0 && x+y<=5"),
        (Loc.T("modules.geometry.examples.groupCalculus"), Loc.T("modules.geometry.examples.tangentOsculating"), "f(x)=x^2/4;T=Tangent((2,0),f);c=OsculatingCircle(f,2);k=Curvature(f,2)"),
        (Loc.T("modules.geometry.examples.groupCalculus"), Loc.T("modules.geometry.examples.integralRegion"), "f(x)=sin(x);g=IntegralArea(f,0,pi)"),
        (Loc.T("modules.geometry.examples.groupCalculus"), Loc.T("modules.geometry.examples.slopeFieldOde"), "g=SlopeField(x-y);h=SolveODE(x-y,0,1,6)"),
        (Loc.T("modules.geometry.examples.group3D"), Loc.T("modules.geometry.examples.solidsSections"), "g=Cube((-2,-2,-2),4);p=Plane((0,0,0),Vector((1,1,1)));c=Intersect(p,g)"),
        (Loc.T("modules.geometry.examples.group3D"), Loc.T("modules.geometry.examples.polygonExtrusion"), "p=RegularPolygon((-2,-1),(2,-1),5);g=Prism(p,4);h=Pyramid(p,6)"),
        (Loc.T("modules.geometry.examples.group3D"), Loc.T("modules.geometry.examples.regularPolyhedra"), "g=Dodecahedron((0,0,0),2);v=Volume(g);a=SurfaceArea(g)"),
        (Loc.T("modules.geometry.examples.group3D"), Loc.T("modules.geometry.examples.sphereCylinderCone"), "g=Sphere((-4,0,0),2);h=Cylinder((0,0,0),(0,0,4),2);k=Cone((5,0,0),(5,0,4),2)"),
        (Loc.T("modules.geometry.examples.group3D"), Loc.T("modules.geometry.examples.functionSurface"), "g=Surface(sin(x)*cos(y),-5,5,-5,5)"),
        (Loc.T("modules.geometry.examples.group3D"), Loc.T("modules.geometry.examples.spatialParametricCurve"), "g=Curve(3*cos(t),3*sin(t),t/2,t,-6,6)"),
        (Loc.T("modules.geometry.examples.group3D"), Loc.T("modules.geometry.examples.parametricSurface"), "g=Surface((3+cos(v))*cos(u),(3+cos(v))*sin(u),sin(v),u,0,2*pi,v,0,2*pi)"),
        (Loc.T("modules.geometry.examples.group3D"), Loc.T("modules.geometry.examples.implicitSurface"), "g=x^2+y^2-z^2=4"),
        (Loc.T("modules.geometry.examples.group3D"), Loc.T("modules.geometry.examples.dynamicNet"), "a=1;g=Cube((-2,-2,-2),4);n=Net(g,a)"),
        (Loc.T("modules.geometry.examples.group3D"), Loc.T("modules.geometry.examples.surfaceOfRevolutionExample"), "g=Curve(2+t,0,t,0,4);l=Line((0,0,0),(0,0,1));s=Revolve(g,l)"),
        (Loc.T("modules.geometry.examples.groupBatch"), Loc.T("modules.geometry.examples.pointSequence"), "g=Sequence((k, sin(k)),k,-8,8,0.5)"),
        (Loc.T("modules.geometry.examples.groupBatch"), Loc.T("modules.geometry.examples.zipMapping"), "g=Zip(k^2,k,{1,2,3,4})"),
        (Loc.T("modules.geometry.examples.groupBatch"), Loc.T("modules.geometry.examples.parametricLocus"), "a=0;P=(a,a^2);g=Locus(P,a,-3,3)"),
        (Loc.T("modules.geometry.examples.groupBatch"), Loc.T("modules.geometry.examples.symbolicProof"), "A=(-2,1);B=(3,4);M=Midpoint(A,B);p=ProveDetails(AreCollinear(A,M,B))"),
        (Loc.T("modules.geometry.examples.groupBatch"), Loc.T("modules.geometry.examples.customTool"), "DefineTool(DiameterCircle,{U,V},Circle(Midpoint(U,V),Distance(U,V)/2));A=(-3,0);B=(3,2);c=DiameterCircle(A,B)"),
        (Loc.T("modules.geometry.examples.groupBatch"), Loc.T("modules.geometry.examples.interactiveControls"), "a=2;f(x)=a*x^2;show=Checkbox(true);input=InputBox(a);choice=Dropdown({1,2,3},2);next=Button(\"下一步\")"),
        ("CAS", Loc.T("modules.geometry.examples.solveEquation"), "Solve(x^3-2*x-1=0,x)"),
        ("CAS", Loc.T("modules.geometry.examples.solveSystem"), "Solve({x+y=5,x-y=1},{x,y})"),
        ("CAS", Loc.T("modules.geometry.examples.factor"), "Factor(x^4-1)"),
        ("CAS", Loc.T("modules.geometry.examples.definiteIntegral"), "Integral(x^2,x,0,3)"),
        ("CAS", Loc.T("modules.geometry.examples.limit"), "Limit(sin(x)/x,x,0)"),
        ("CAS", Loc.T("modules.geometry.examples.matrixInverse"), "Inverse([[1,2],[3,4]])"),
        ("CAS", Loc.T("modules.geometry.examples.complexNumbers"), "Expand((2+3*i)^3)"),
    };
    internal static IEnumerable<(string Group, string Name, string Input)> ExampleCommands => Examples;

    private void ShowCommandHelp(FrameworkElement anchor = null)
    {
        var panel = new StackPanel { Spacing = 8, Width = 460 };
        foreach (var group in Examples.GroupBy(example => example.Group))
        {
            var rows = new StackPanel { Spacing = 4 };
            foreach (var example in group)
            {
                var button = new Button { Content = example.Name, MinHeight = 42, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
                button.Click += (_, _) =>
                {
                    _input.Text = example.Input;
                    if (example.Group == Loc.T("modules.geometry.examples.group3D")) UpdateSpatialGraphics(state => state, openLegacyView: true);
                    SetStatus(example.Group == "CAS" ? Loc.T("modules.geometry.examples.casResultHint") : Loc.T("modules.geometry.examples.createHint"));
                };
                ToolTipService.SetToolTip(button, example.Input); rows.Children.Add(button);
            }
            panel.Children.Add(new Expander { Header = group.Key, Content = rows, HorizontalAlignment = HorizontalAlignment.Stretch });
        }
        var protocol = new Slider { Header = Loc.T("modules.geometry.examples.protocolPlayback"), Minimum = 0, Maximum = Document.State.Objects.Count, Value = Document.State.Objects.Count, StepFrequency = 1 };
        protocol.ValueChanged += (_, _) => { _protocolStep = (int)protocol.Value; RenderView(); };
        panel.Children.Add(protocol);
        var all = new Button { Content = Loc.T("modules.geometry.protocolView.showAll"), MinHeight = 40 };
        all.Click += (_, _) => { _protocolStep = int.MaxValue; RenderView(); }; panel.Children.Add(all);
        var flyout = new Flyout { Content = new ScrollViewer { Content = panel, MaxHeight = 620 }, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom };
        flyout.ShowAt(anchor ?? _input);
    }
}
