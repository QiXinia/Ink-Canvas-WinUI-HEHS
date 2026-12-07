using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using InkCanvas.AnalyticGeometry.Algebra;

namespace InkCanvas.AnalyticGeometry.Construction;

public static class GeoGebraExport
{
    private const string NativeEntry = "inkcanvas/construction.json";
    private const long NativeLimit = 8L * 1024 * 1024;
    private sealed record NativeConstruction(string XmlHash, ConstructionSnapshot Snapshot);

    private static readonly Dictionary<string, string> CommandNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Midpoint"] = "Midpoint", ["Center"] = "Center", ["Centroid"] = "Centroid",
        ["Line"] = "Line", ["Segment"] = "Segment", ["Ray"] = "Ray", ["Vector"] = "Vector",
        ["Parallel"] = "Line", ["ParallelLine"] = "Line", ["Perpendicular"] = "OrthogonalLine",
        ["PerpendicularLine"] = "OrthogonalLine", ["PerpendicularBisector"] = "LineBisector",
        ["AngleBisector"] = "AngularBisector", ["Circle"] = "Circle", ["Circumcircle"] = "Circle",
        ["Ellipse"] = "Ellipse", ["Parabola"] = "Parabola", ["Hyperbola"] = "Hyperbola",
        ["Polygon"] = "Polygon", ["RegularPolygon"] = "Polygon", ["Polyline"] = "PolyLine",
        ["ConvexHull"] = "ConvexHull", ["MinimumSpanningTree"] = "MinimumSpanningTree", ["ShortestDistance"] = "ShortestDistance",
        ["DelaunayTriangulation"] = "DelaunayTriangulation", ["Voronoi"] = "Voronoi", ["TravelingSalesman"] = "TravelingSalesman",
        ["Intersect"] = "Intersect", ["Tangent"] = "Tangent", ["Translate"] = "Translate",
        ["Rotate"] = "Rotate", ["Reflect"] = "Mirror", ["Dilate"] = "Dilate",
        ["Plane"] = "Plane", ["Sphere"] = "Sphere",
        ["Distance"] = "Distance", ["Length"] = "Length", ["Area"] = "Area", ["Radius"] = "Radius",
        ["Slope"] = "Slope", ["Element"] = "Element", ["Sum"] = "Sum", ["Mean"] = "Mean",
        ["Intersection"] = "Intersection", ["Normalize"] = "Normalize",
        ["ApplyMatrix"] = "ApplyMatrix", ["Shear"] = "Shear", ["TriangleCenter"] = "TriangleCenter", ["Trilinear"] = "Trilinear",
        ["Stretch"] = "Stretch", ["TriangleCurve"] = "TriangleCurve", ["RootList"] = "RootList",
        ["Iteration"] = "Iteration", ["IterationList"] = "IterationList", ["RemoveUndefined"] = "RemoveUndefined",
        ["Split"] = "Split", ["ReplaceAll"] = "ReplaceAll", ["StickGraph"] = "StickGraph", ["LineGraph"] = "LineGraph", ["StepGraph"] = "StepGraph",
        ["DataFunction"] = "DataFunction",
    };

    public static IReadOnlyList<string> Save(string path, ConstructionSnapshot state, ConstructionEvaluation evaluation, CancellationToken token = default)
    {
        ConstructionDocument.Validate(state);
        var labels = state.Objects.Select(item => item.Label).ToHashSet(StringComparer.Ordinal);
        var construction = new XElement("construction");
        var written = new HashSet<string>(StringComparer.Ordinal);
        var images = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var warnings = new List<string>();
        var casResults = CasWorksheet.Evaluate(state, evaluation, token);
        var shared = state.CasRows.Select((row, index) => (row.SharedObjectId, index))
            .Where(row => row.SharedObjectId.HasValue).ToDictionary(row => row.SharedObjectId.Value, row => row.index);
        var objectsById = state.Objects.ToDictionary(item => item.Id);
        int casIndex = 0;
        var ordered = Order(state, labels, token);
        foreach (var item in ordered)
        {
            token.ThrowIfCancellationRequested();
            if (shared.TryGetValue(item.Id, out int sharedIndex))
            {
                while (casIndex <= sharedIndex) WriteCasRow(casIndex++);
                continue;
            }
            var value = evaluation.Values.GetValueOrDefault(item.Label);
            bool dependenciesAvailable = ConstructionKernel.GetReferences(state, item, labels).All(written.Contains);
            if (WriteObject(item, value, dependenciesAvailable, construction, images, out bool staticValue))
            {
                written.Add(item.Label);
                if (staticValue) warnings.Add($"{item.Label}：GeoGebra 中保存为静态值。");
            }
            else warnings.Add($"{item.Label}：仅可在 Ink Canvas 中恢复。");
        }
        while (casIndex < state.CasRows.Count) WriteCasRow(casIndex++);
        if (state.Tools.Count > 0) warnings.Add("自定义工具仅可在 Ink Canvas 中恢复。");
        if (state.AppletScript.Length > 0 || state.AppletListeners.Count > 0 || state.EventScripts.Count > 0
            || state.Objects.Any(HasScript)) warnings.Add("事件脚本仅可在 Ink Canvas 中恢复。");
        if (state.ThreeDimensional || state.SpatialGraphics is { Bounds.Open: true })
            warnings.Add("三维相机和投影设置仅可在 Ink Canvas 中恢复。");

        var root = new XElement("geogebra", new XAttribute("format", "5.0"), new XAttribute("app", "classic"),
            View(new(state.XMin, state.XMax, state.YMin, state.YMax, state.Axes, state.Grid, state.PolarGrid, PointCapture: state.PointCapture), 1));
        if (state.SecondaryGraphics is { Open: true } secondary) root.Add(View(secondary, 2));
        root.Add(construction);
        var xml = new XDocument(new XDeclaration("1.0", "utf-8", null), root);
        using var xmlContent = new MemoryStream();
        xml.Save(xmlContent);
        var data = xmlContent.ToArray();
        var native = new NativeConstruction(Convert.ToHexString(SHA256.HashData(data)), state);
        var json = JsonSerializer.SerializeToUtf8Bytes(native);
        if (json.Length > NativeLimit) throw new FormatException("可编辑构造超过 8 MiB。");

        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                WriteEntry(archive, "geogebra.xml", data);
                WriteEntry(archive, NativeEntry, json);
                foreach (var (filename, bytes) in images) WriteEntry(archive, filename, bytes);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
        return warnings;

        void WriteCasRow(int index)
        {
            var row = state.CasRows[index];
            var result = casResults[index].Result;
            var cell = new XElement("cascell");
            var pair = new XElement("cellPair");
            cell.Add(pair);
            if (row.IsText) pair.Add(new XElement("useAsText"));
            string input = row.Input + (row.HideOutput && !row.IsText ? ";" : "");
            if (input.Length > 0 || row.IsText)
                pair.Add(new XElement("inputCell", new XElement("expression", new XAttribute("value", input))));
            bool assigned = CasWorksheet.TryReadAssignment(row, out string label, out string parameter, out _);
            if (assigned) cell.SetAttributeValue("caslabel", label);
            if (result is not null)
            {
                string output = result.Exact;
                if (assigned) output = parameter.Length == 0 ? $"{label}:={output}" : $"{label}({parameter}):={output}";
                pair.Add(new XElement("outputCell", new XElement("expression", new XAttribute("value", output))));
            }
            construction.Add(cell);

            if (row.SharedObjectId is not Guid id || objectsById.GetValueOrDefault(id) is not { } item)
                return;
            var value = evaluation.Values.GetValueOrDefault(item.Label);
            string type = value?.Kind switch
            {
                GeometryKind.Scalar => "numeric",
                GeometryKind.Function => "function",
                GeometryKind.Boolean => "boolean",
                GeometryKind.List => "list",
                _ => "",
            };
            if (type.Length == 0)
            {
                warnings.Add($"{item.Label}：GeoGebra 中可能只显示 CAS 行。");
                return;
            }
            if (!ConstructionKernel.GetReferences(state, item, labels).All(written.Contains))
                warnings.Add($"{item.Label}：GeoGebra 中可能需要重算 CAS 行的前向引用。");
            var style = new XElement("element", new XAttribute("type", type), new XAttribute("label", item.Label));
            WriteStyle(style, item);
            if (type is "numeric" or "boolean")
                style.Add(new XElement("value", new XAttribute("val", type == "numeric" ? Number(value.Number)
                    : value.Number == 0 ? "false" : "true")));
            construction.Add(style);
            written.Add(item.Label);
        }
    }

    internal static ConstructionSnapshot ReadNative(ZipArchive archive, ZipArchiveEntry xml)
    {
        var entry = archive.GetEntry(NativeEntry);
        if (entry is null || entry.Length is <= 0 or > NativeLimit) return null;
        try
        {
            using var json = entry.Open();
            var native = JsonSerializer.Deserialize<NativeConstruction>(json);
            if (native?.Snapshot is null) return null;
            using var xmlContent = xml.Open();
            if (!string.Equals(native.XmlHash, Convert.ToHexString(SHA256.HashData(xmlContent)), StringComparison.Ordinal))
                return null;
            ConstructionDocument.Validate(native.Snapshot);
            ConstructionDocument.ValidateImageContents(native.Snapshot);
            return native.Snapshot;
        }
        catch (Exception error) when (error is IOException or FormatException or JsonException)
        {
            return null;
        }
    }

    private static void WriteEntry(ZipArchive archive, string filename, byte[] data)
    {
        using var entry = archive.CreateEntry(filename, CompressionLevel.Optimal).Open();
        entry.Write(data);
    }

    private static List<ConstructionObject> Order(ConstructionSnapshot state, IReadOnlySet<string> labels, CancellationToken token)
    {
        var uses = new Dictionary<string, List<ConstructionObject>>(StringComparer.Ordinal);
        var pending = new Dictionary<string, int>(StringComparer.Ordinal);
        var ready = new Queue<ConstructionObject>();
        foreach (var item in state.Objects)
        {
            token.ThrowIfCancellationRequested();
            var references = ConstructionKernel.GetReferences(state, item, labels).ToArray();
            pending[item.Label] = references.Length;
            if (references.Length == 0) ready.Enqueue(item);
            foreach (string reference in references)
            {
                if (!uses.TryGetValue(reference, out var dependents)) uses.Add(reference, dependents = []);
                dependents.Add(item);
            }
        }
        var output = new List<ConstructionObject>(state.Objects.Count);
        while (ready.TryDequeue(out var item))
        {
            output.Add(item);
            if (!uses.TryGetValue(item.Label, out var dependents)) continue;
            foreach (var dependent in dependents)
                if (--pending[dependent.Label] == 0) ready.Enqueue(dependent);
        }
        foreach (var item in state.Objects)
            if (pending[item.Label] > 0) output.Add(item);
        return output;
    }

    private static bool WriteObject(ConstructionObject item, GeometryValue value, bool dependenciesAvailable,
        XElement construction, Dictionary<string, byte[]> images, out bool staticValue)
    {
        staticValue = false;
        if (value is not { Defined: true }) return false;
        if (item.Image is { } image && value.ImageCorners is { } corners)
        {
            construction.Add(WriteImage(item, image, corners, dependenciesAvailable, images, out staticValue));
            return true;
        }
        if (value.ControlKind == "dropdown" && dependenciesAvailable
            && MathSyntax.Call(item.Definition, out string dropdownCommand, out var dropdownArgs)
            && dropdownCommand.Equals("Dropdown", StringComparison.OrdinalIgnoreCase))
        {
            var list = new XElement("element", new XAttribute("type", "list"), new XAttribute("label", item.Label),
                new XElement("comboBox", new XAttribute("val", true)),
                new XElement("selectedIndex", new XAttribute("val", value.ControlSelectionIndex)));
            WriteStyle(list, item);
            if (item.ControlPositionSet) list.Add(new XElement("absoluteScreenLocation",
                new XAttribute("x", (int)item.ControlX), new XAttribute("y", (int)item.ControlY)));
            construction.Add(Expression(item.Label, dropdownArgs[0], null), list);
            return true;
        }
        string type = value.Kind switch
        {
            GeometryKind.Point => !value.SpatialCoordinates && value.Origin.Z == 0 ? "point" : "point3d",
            GeometryKind.Scalar => "numeric",
            GeometryKind.Boolean => "boolean",
            GeometryKind.Function => "function",
            GeometryKind.Text => "text",
            GeometryKind.List => "list",
            GeometryKind.Line => value.Origin.Z == 0 && value.Direction.Z == 0 ? "line" : "line3d",
            GeometryKind.Segment => value.Origin.Z == 0 && value.Direction.Z == 0 ? "segment" : "segment3d",
            GeometryKind.Ray => value.Origin.Z == 0 && value.Direction.Z == 0 ? "ray" : "ray3d",
            GeometryKind.Vector => value.Direction.Z == 0 ? "vector" : "vector3d",
            GeometryKind.Circle or GeometryKind.Conic => value.Origin.Z == 0 && value.Normal.Z != 0 ? "conic" : "conic3d",
            GeometryKind.Polygon => value.Points.All(point => point.Z == 0) ? "polygon" : "polygon3d",
            GeometryKind.Curve => "locus",
            GeometryKind.Plane => "plane3d",
            GeometryKind.Solid when value.Expression == "sphere" => "quadric",
            _ => "",
        };
        if (type.Length == 0) return false;
        string definition = MathSyntax.Normalize(item.Definition);
        var style = new XElement("element", new XAttribute("type", type), new XAttribute("label", item.Label));
        XElement source = null;
        if (dependenciesAvailable && MathSyntax.Call(definition, out string command, out string[] arguments))
        {
            if (CommandNames.TryGetValue(command, out string name) && CompatibleArguments(command, value, arguments))
            {
                if (name == "PolyLine") type = "polyline";
                style.SetAttributeValue("type", type);
                source = new XElement("command", new XAttribute("name", name),
                    new XElement("input", arguments.Select((input, index) => new XAttribute("a" + index, input))),
                    new XElement("output", new XAttribute("a0", item.Label)));
            }
            else if (command.Equals("LineEquation", StringComparison.OrdinalIgnoreCase) && arguments.Length == 1)
                source = Expression(item.Label, arguments[0], type);
            else if (command.Equals("Function", StringComparison.OrdinalIgnoreCase) && arguments.Length == 2)
                source = Expression(item.Label, $"{item.Label}({arguments[1]})={arguments[0]}", null);
        }
        else if (dependenciesAvailable)
        {
            source = value.Kind switch
            {
                GeometryKind.Point or GeometryKind.Line or GeometryKind.Scalar or GeometryKind.Boolean or GeometryKind.List
                    => Expression(item.Label, definition, value.Kind is GeometryKind.Point or GeometryKind.Line ? type : null),
                GeometryKind.Text when definition.StartsWith('"') => Expression(item.Label, definition, null),
                GeometryKind.Function => Expression(item.Label, $"{item.Label}({value.Variable})={definition}", null),
                _ => null,
            };
        }
        if (source is null)
        {
            staticValue = true;
            source = value.Kind switch
            {
                GeometryKind.Point => Expression(item.Label, Coordinates(value.Origin, value.SpatialCoordinates), "point"),
                GeometryKind.Scalar when double.IsFinite(value.Number) => Expression(item.Label, Number(value.Number), null),
                GeometryKind.Boolean => Expression(item.Label, value.Number != 0 ? "true" : "false", null),
                GeometryKind.Text => Expression(item.Label, JsonSerializer.Serialize(value.Display,
                    new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), null),
                _ => null,
            };
        }
        if (source is null) return false;
        if (value.Kind == GeometryKind.Point)
        {
            style.Add(new XElement("coords", new XAttribute("x", value.Origin.X), new XAttribute("y", value.Origin.Y),
                new XAttribute("z", type == "point" ? 1 : value.Origin.Z), type == "point" ? null : new XAttribute("w", 1)));
            style.Add(new XElement("pointStyle", new XAttribute("val", (int)item.PointStyle)),
                new XElement("pointSize", new XAttribute("val", GeometryObjectStyle.Radius(item))));
        }
        if (value.Kind is GeometryKind.Scalar or GeometryKind.Boolean)
            style.Add(new XElement("value", new XAttribute("val", value.Kind == GeometryKind.Boolean
                ? (value.Number != 0 ? "true" : "false") : Number(value.Number))));
        WriteStyle(style, item);
        if (value.Kind == GeometryKind.Scalar && item.ShowSlider)
            style.Add(new XElement("slider", new XAttribute("min", item.SliderMin), new XAttribute("max", item.SliderMax),
                    new XAttribute("x", item.ControlX), new XAttribute("y", item.ControlY), new XAttribute("width", 180),
                    new XAttribute("horizontal", true), new XAttribute("absoluteScreenLocation", true)),
                new XElement("animation", new XAttribute("step", item.SliderStep), new XAttribute("type", 0), new XAttribute("playing", item.Animate)));
        construction.Add(source, style);
        return true;
    }

    private static XElement WriteImage(ConstructionObject item, ConstructionImage image, ImageCorners corners, bool dependenciesAvailable,
        Dictionary<string, byte[]> images, out bool staticValue)
    {
        string filename = "images/" + Convert.ToHexString(SHA256.HashData(image.Data)).ToLowerInvariant()
            + (image.MediaType == "image/png" ? ".png" : ".jpg");
        images.TryAdd(filename, image.Data);
        var element = new XElement("element", new XAttribute("type", "image"), new XAttribute("label", item.Label),
            new XElement("file", new XAttribute("name", filename)),
            new XElement("inBackground", new XAttribute("val", image.Background)));
        WriteStyle(element, item);
        staticValue = false;
        if ((image.ScreenX, image.ScreenY) is (double x, double y))
            element.Add(new XElement("absoluteScreenLocation", new XAttribute("x", (int)Math.Clamp(x, int.MinValue, int.MaxValue)),
                new XAttribute("y", (int)Math.Clamp(y, int.MinValue, int.MaxValue))));
        else if (dependenciesAvailable && MathSyntax.Call(item.Definition, out string command, out var arguments)
            && command.Equals("ImageCorners", StringComparison.OrdinalIgnoreCase) && arguments.Length is 5 or 6
            && (arguments.Length == 5 || arguments[5] == "false") && arguments.Take(3).All(argument => argument != "false"))
        {
            for (int index = 0; index < 3; index++)
                element.Add(new XElement("startPoint", new XAttribute("number", index), new XAttribute("exp", arguments[index])));
        }
        else
        {
            staticValue = true;
            var positions = new[] { corners.BottomLeft, corners.BottomRight, corners.TopLeft };
            for (int index = 0; index < positions.Length; index++)
                element.Add(new XElement("startPoint", new XAttribute("number", index), new XAttribute("x", positions[index].X),
                    new XAttribute("y", positions[index].Y), new XAttribute("z", 1)));
        }
        if (image.Crop is { } crop)
            element.Add(new XElement("cropBox", new XAttribute("cropped", true), new XAttribute("x", crop.X * image.Width),
                new XAttribute("y", crop.Y * image.Height), new XAttribute("width", crop.Width * image.Width),
                new XAttribute("height", crop.Height * image.Height)));
        return element;
    }

    private static void WriteStyle(XElement element, ConstructionObject item)
    {
        int viewFlags = (item.HideInPrimaryGraphics ? 1 : 0) | (item.ShowInSecondaryGraphics ? 2 : 0) | (item.HideInSpatialGraphics ? 8 : 0);
        element.Add(new XElement("show", new XAttribute("object", item.Visible), new XAttribute("label", item.ShowLabel),
                viewFlags == 0 ? null : new XAttribute("ev", viewFlags)),
            new XElement("objColor", new XAttribute("r", (item.Color >> 16) & 255), new XAttribute("g", (item.Color >> 8) & 255),
                new XAttribute("b", item.Color & 255), new XAttribute("alpha", item.Opacity)),
            new XElement("lineStyle", new XAttribute("thickness", Math.Clamp((int)Math.Round(item.LineWidth), 1, 30)),
                new XAttribute("type", GeometryObjectStyle.XmlLineStyle(item.LineStyle)), new XAttribute("typeHidden", 1)),
            new XElement("labelMode", new XAttribute("val", (int)item.LabelMode)));
        if (!string.IsNullOrEmpty(item.Caption)) element.Add(new XElement("caption", new XAttribute("val", item.Caption)));
        if (item.Fixed) element.Add(new XElement("fixed", new XAttribute("val", true)));
        if (item.Trace) element.Add(new XElement("trace", new XAttribute("val", true)));
        if (item.VisibilityCondition.Length > 0)
            element.Add(new XElement("condition", new XAttribute("showObject", item.VisibilityCondition)));
    }

    private static bool CompatibleArguments(string command, GeometryValue value, string[] arguments)
        => command.ToLowerInvariant() switch
        {
            "intersect" => value.Kind == GeometryKind.Point,
            "tangent" => value.Kind is GeometryKind.Line or GeometryKind.Ray,
            "rotate" => arguments.Length is 2 or 3,
            "length" or "area" => value.Kind == GeometryKind.Scalar,
            "circle" => arguments.Length is 2 or 3,
            _ => true,
        };

    private static XElement Expression(string label, string input, string type)
        => new("expression", new XAttribute("label", label), new XAttribute("exp", input), type is null ? null : new XAttribute("type", type));

    private static XElement View(GraphicsViewport state, int index)
    {
        double scaleX = ConstructionExport.Width / (state.XMax - state.XMin);
        double scaleY = ConstructionExport.Height / (state.YMax - state.YMin);
        return new("euclidianView", new XElement("viewNumber", new XAttribute("viewNo", index)),
            new XElement("size", new XAttribute("width", ConstructionExport.Width), new XAttribute("height", ConstructionExport.Height)),
            new XElement("coordSystem", new XAttribute("xZero", -state.XMin * scaleX), new XAttribute("yZero", state.YMax * scaleY),
                new XAttribute("scale", scaleX), new XAttribute("yscale", scaleY)),
            new XElement("evSettings", new XAttribute("axes", state.Axes), new XAttribute("grid", state.Grid),
                new XAttribute("pointCapturing", state.PointCapture switch
                {
                    GeometryPointCapture.Off => 0, GeometryPointCapture.NearGrid => 1, GeometryPointCapture.FixedToGrid => 2, _ => 3,
                }), new XAttribute("gridType", state.PolarGrid ? 2 : 0)));
    }

    private static string Coordinates(GeoVector point, bool forceSpatial)
        => !forceSpatial && point.Z == 0 ? $"({Number(point.X)},{Number(point.Y)})" : $"({Number(point.X)},{Number(point.Y)},{Number(point.Z)})";

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static bool HasScript(ConstructionObject item)
        => item.OnClick.Length > 0 || item.OnUpdate.Length > 0 || item.OnChange.Length > 0
            || item.OnMouseOver.Length > 0 || item.OnMouseOut.Length > 0 || item.OnSelect.Length > 0
            || item.OnDeselect.Length > 0 || item.OnDragStart.Length > 0 || item.OnDragEnd.Length > 0;
}
