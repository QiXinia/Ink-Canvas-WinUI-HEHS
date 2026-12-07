using System.Text.Json.Serialization;

namespace InkCanvas.AnalyticGeometry.Construction;

public readonly record struct GeoVector(double X, double Y, double Z = 0)
{
    public static GeoVector operator +(GeoVector a, GeoVector b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static GeoVector operator -(GeoVector a, GeoVector b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static GeoVector operator *(GeoVector a, double factor) => new(a.X * factor, a.Y * factor, a.Z * factor);
    public static GeoVector operator /(GeoVector a, double factor) => a * (1 / factor);
    public double Dot(GeoVector other) => X * other.X + Y * other.Y + Z * other.Z;
    public GeoVector Cross(GeoVector other) => new(Y * other.Z - Z * other.Y, Z * other.X - X * other.Z, X * other.Y - Y * other.X);
    [JsonIgnore] public double Length => Math.Sqrt(Dot(this));
    [JsonIgnore] public bool Finite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);
    public GeoVector Unit() => Length > 1e-10 ? this / Length : throw new InvalidOperationException("方向向量不能为零。");
    public override string ToString() => $"({X:G6}, {Y:G6}" + (Z == 0 ? ")" : $", {Z:G6})");
}

public enum GeometryKind { Scalar, Point, Vector, Line, Ray, Segment, Polygon, Circle, Conic, Function, Curve, Plane, Surface, Solid, Region, Boolean, List, Text, Complex, Image }
public sealed record GeoTriangle(GeoVector A, GeoVector B, GeoVector C);
public sealed record GeometryValue
{
    public GeometryKind Kind { get; init; }
    public string Display { get; init; } = "";
    public string Expression { get; init; } = "";
    public string Variable { get; init; } = "x";
    public double Number { get; init; }
    internal double? ExactSurfaceArea { get; init; }
    internal GeoVector? EquationDirection { get; init; }
    public GeoVector Origin { get; init; }
    public bool SpatialCoordinates { get; init; }
    public GeoVector? TextAnchor { get; init; }
    public GeoVector Direction { get; init; }
    public GeoVector Normal { get; init; } = new(0, 0, 1);
    public double Radius { get; init; }
    public IReadOnlyList<GeoVector> Points { get; init; } = Array.Empty<GeoVector>();
    public IReadOnlyList<GeoVector[]> Paths { get; init; } = Array.Empty<GeoVector[]>();
    public IReadOnlyList<GeoTriangle> Faces { get; init; } = Array.Empty<GeoTriangle>();
    public IReadOnlyList<GeoVector[]> FaceLoops { get; init; } = Array.Empty<GeoVector[]>();
    public IReadOnlyList<GeometryValue> Items { get; init; } = Array.Empty<GeometryValue>();
    public string Error { get; init; }
    public string ControlKind { get; init; } = "";
    public string ControlTarget { get; init; } = "";
    public int ControlSelectionIndex { get; init; } = -1;
    public IReadOnlyList<string> Options { get; init; } = Array.Empty<string>();
    public ImageCorners? ImageCorners { get; init; }
    internal Func<double, double, double> SurfaceFunction { get; init; }
    internal Func<double, double> FunctionEvaluator { get; init; }
    internal PlanarConic? ConicEquation { get; init; }
    internal (string[] Coordinates, double Minimum, double Maximum)? ParametricCurve { get; init; }
    internal double? PathParameter { get; init; }
    internal (double? Minimum, double? Maximum) FunctionDomain { get; init; }
    internal (int Face, double U, double V)? RegionPosition { get; init; }
    [JsonIgnore] public GeometryValue AttachmentTarget { get; init; }
    [JsonIgnore] public bool Defined => Error is null;
    public static GeometryValue Scalar(double value) => new() { Kind = GeometryKind.Scalar, Number = value, Display = value.ToString("G8") };
    public static GeometryValue Point(GeoVector point) => Point(point, spatialCoordinates: false);

    public static GeometryValue Point(GeoVector point, bool spatialCoordinates) => point.Finite
        ? new() { Kind = GeometryKind.Point, Origin = point, Points = new[] { point }, SpatialCoordinates = spatialCoordinates || point.Z != 0,
            Display = spatialCoordinates && point.Z == 0 ? $"({point.X:G6}, {point.Y:G6}, 0)" : point.ToString() }
        : throw new FormatException("点坐标必须为有限实数。");
}

public sealed record ConstructionObject
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Label { get; init; }
    public string Definition { get; init; }
    public bool Visible { get; init; } = true;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideInPrimaryGraphics { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShowInSecondaryGraphics { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideInSpatialGraphics { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ConstructionImage Image { get; init; }
    public string VisibilityCondition { get; init; } = "";
    public bool Fixed { get; init; }
    public bool Trace { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ProtocolBreakpoint { get; init; }
    public bool ShowLabel { get; init; } = true;
    public uint Color { get; init; } = 0xFF2269DE;
    public double LineWidth { get; init; } = 2;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public GeometryLineStyle LineStyle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public GeometryPointStyle PointStyle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double PointSize { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public GeometryLabelMode LabelMode { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string Caption { get; init; }
    public double Opacity { get; init; } = .2;
    public double SliderMin { get; init; } = -10;
    public double SliderMax { get; init; } = 10;
    public double SliderStep { get; init; } = .1;
    public bool Animate { get; init; }
    public bool ShowSlider { get; init; }
    public string OnUpdate { get; init; } = "";
    public string OnClick { get; init; } = "";
    public string OnChange { get; init; } = "";
    public string OnMouseOver { get; init; } = "";
    public string OnMouseOut { get; init; } = "";
    public string OnSelect { get; init; } = "";
    public string OnDeselect { get; init; } = "";
    public string OnDragStart { get; init; } = "";
    public string OnDragEnd { get; init; } = "";
    public bool ControlPositionSet { get; init; }
    public double ControlX { get; init; } = 16;
    public double ControlY { get; init; } = 12;
}

public enum GeometryWorkPlane { XY, XZ, YZ }
public enum GeometryLineStyle { Solid, LongDash, ShortDash, Dot, DashDot }
public enum GeometryPointStyle { Dot, Cross, Ring, Plus, Diamond, HollowDiamond, TriangleUp, TriangleDown, TriangleRight, TriangleLeft, PlainDot }
public enum GeometryLabelMode { Name, NameAndValue, Value, Caption, CaptionAndValue = 9 }
public enum GeometryPointCapture { Off, NearGrid, FixedToGrid, Automatic }
public enum GeometryGraphicsLayout { Automatic, SideBySide, Stacked }
public enum GeometryAnalysisPanel { None, Spreadsheet, Protocol, Probability, FunctionTable }

public sealed record GraphicsViewport(double XMin = -10, double XMax = 10, double YMin = -7.5, double YMax = 7.5,
    bool Axes = true, bool Grid = true, bool PolarGrid = false, bool Open = true,
    GeometryPointCapture PointCapture = GeometryPointCapture.Automatic)
{
    public ConstructionSnapshot ApplyTo(ConstructionSnapshot state) => state with
    {
        XMin = XMin, XMax = XMax, YMin = YMin, YMax = YMax, Axes = Axes, Grid = Grid, PolarGrid = PolarGrid, PointCapture = PointCapture,
        ThreeDimensional = false, Anaglyph = false, AnaglyphBlue = false, WorkPlane = GeometryWorkPlane.XY, WorkPlaneOffset = 0,
    };
}

public sealed record SpatialGraphicsViewport(GraphicsViewport Bounds, double Yaw = -.6, double Pitch = .65,
    GeometryWorkPlane WorkPlane = GeometryWorkPlane.XY, double WorkPlaneOffset = 0, bool Perspective = false,
    bool Oblique = false, bool Anaglyph = false, bool AnaglyphBlue = false)
{
    public static SpatialGraphicsViewport From(ConstructionSnapshot state) => new(
        new(state.XMin, state.XMax, state.YMin, state.YMax, state.Axes, state.Grid, PointCapture: state.PointCapture),
        state.Yaw, state.Pitch, state.WorkPlane, state.WorkPlaneOffset, state.Perspective, state.Oblique, state.Anaglyph, state.AnaglyphBlue);

    public ConstructionSnapshot ApplyTo(ConstructionSnapshot state) => Bounds.ApplyTo(state) with
    {
        ThreeDimensional = true, Yaw = Yaw, Pitch = Pitch, WorkPlane = WorkPlane, WorkPlaneOffset = WorkPlaneOffset,
        Perspective = Perspective, Oblique = Oblique, Anaglyph = Anaglyph, AnaglyphBlue = AnaglyphBlue,
    };
}

public sealed record ConstructionSnapshot
{
    public int FormatVersion { get; init; } = 2;
    public List<ConstructionObject> Objects { get; init; } = new();
    public double XMin { get; init; } = -10;
    public double XMax { get; init; } = 10;
    public double YMin { get; init; } = -7.5;
    public double YMax { get; init; } = 7.5;
    public double Yaw { get; init; } = -.6;
    public double Pitch { get; init; } = .65;
    public bool ThreeDimensional { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public GeometryWorkPlane WorkPlane { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double WorkPlaneOffset { get; init; }
    public bool Perspective { get; init; }
    public bool Oblique { get; init; }
    public bool Anaglyph { get; init; }
    public bool AnaglyphBlue { get; init; }
    public bool PolarGrid { get; init; }
    public bool Axes { get; init; } = true;
    public bool Grid { get; init; } = true;
    public GeometryPointCapture PointCapture { get; init; } = GeometryPointCapture.Automatic;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public GeometryGraphicsLayout GraphicsLayout { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SidebarOnRight { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double SidebarWidth { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public GeometryAnalysisPanel DockedAnalysisPanel { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double DockedAnalysisHeight { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GraphicsViewport SecondaryGraphics { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpatialGraphicsViewport SpatialGraphics { get; init; }
    public List<Algebra.CasWorksheetRow> CasRows { get; init; } = [];
    public Dictionary<string, SpreadsheetCellStyle> SpreadsheetStyles { get; init; } = new(StringComparer.Ordinal);
    public List<ConstructionTool> Tools { get; init; } = new();
    public Dictionary<string, string> EventScripts { get; init; } = new(StringComparer.Ordinal);
    public string AppletScript { get; init; } = "";
    public List<ConstructionListener> AppletListeners { get; init; } = new();
}

public sealed record ConstructionTool(string Name, string[] Inputs, string Definition);

public sealed record ConstructionListener(string EventName, Guid? ObjectId, string Callback);

public sealed record ConstructionEvaluation(IReadOnlyDictionary<string, GeometryValue> Values, int EvaluatedObjects, TimeSpan Elapsed)
{
    internal IReadOnlySet<string> ConditionallyHidden { get; init; }
    public bool IsVisible(ConstructionObject item)
        => item.Visible && ConditionallyHidden?.Contains(item.Label) != true;
}
