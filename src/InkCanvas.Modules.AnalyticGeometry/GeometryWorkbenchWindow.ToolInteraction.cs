using System.Globalization;
using Vector2 = System.Numerics.Vector2;
using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Core.Localization;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static InkCanvas.Modules.AnalyticGeometry.GeometryToolInput;

namespace InkCanvas.Modules.AnalyticGeometry;

[Flags]
internal enum GeometryToolInput
{
    Point = 1 << 0,
    PathPoint = 1 << 1,
    Segment = 1 << 2,
    InfiniteLine = 1 << 3,
    Vector = 1 << 4,
    Circle = 1 << 5,
    Ellipse = 1 << 6,
    Hyperbola = 1 << 7,
    OtherConic = 1 << 8,
    PolygonRegion = 1 << 9,
    Function = 1 << 10,
    Curve = 1 << 11,
    SizedRegion = 1 << 12,
    Plane = 1 << 13,
    Surface = 1 << 14,
    Solid = 1 << 15,
    Linear = Segment | InfiniteLine,
    CenteredConic = Circle | Ellipse | Hyperbola,
    Conic = CenteredConic | OtherConic,
    FiniteLength = Segment | Vector,
    Region = Circle | Ellipse | PolygonRegion | Plane,
    AreaRegion = Circle | Ellipse | PolygonRegion | SizedRegion,
    ConstraintPath = Linear | Conic | PolygonRegion | Function | Curve | SizedRegion,
    Transformable = Point | ConstraintPath | Vector | Plane | Surface | Solid,
}

public sealed partial class GeometryWorkbenchWindow
{
    private sealed record ToolSelection(ConstructionView.ObjectPick Object, GeoVector Position, GeometryToolInput Kind, string Definition = null);
    private readonly List<ToolSelection> _toolSelections = new();
    private Button _finishTool;
    private ContentDialog _toolDialog;
    internal bool HasOpenToolDialog => _toolDialog is not null;
    private GeometryToolInput _toolInput;

    private static GeometryToolInput GetInputKind(GeometryValue value) => value.Kind switch
    {
        GeometryKind.Point => Point | (value.AttachmentTarget is { } path && ConstructionDocument.IsAttachablePath(path)
            ? PathPoint : 0),
        GeometryKind.Segment => Segment,
        GeometryKind.Line or GeometryKind.Ray => InfiniteLine,
        GeometryKind.Vector => Vector,
        GeometryKind.Circle => Circle,
        GeometryKind.Conic => value.Expression switch
        {
            "ellipse" => Ellipse,
            "hyperbola" => Hyperbola,
            _ => OtherConic,
        },
        GeometryKind.Polygon => PolygonRegion,
        GeometryKind.Function => Function,
        GeometryKind.Curve => Curve,
        GeometryKind.Region => SizedRegion,
        GeometryKind.Plane => Plane,
        GeometryKind.Surface => Surface,
        GeometryKind.Solid => Solid,
        _ => 0,
    };

    private IEnumerable<ToolRecipe> MatchingRecipes(DrawingTool tool)
        => tool.Recipes.Where(recipe => _toolSelections.Count < recipe.Picks.Length
            && _toolSelections.Select((item, index) => (recipe.Picks[index] & item.Kind) != 0).All(matches => matches));

    private GeometryToolInput NextToolInput(DrawingTool tool)
        => tool.MinimumPoints > 0 ? Point : MatchingRecipes(tool)
            .Aggregate((GeometryToolInput)0, (accepted, recipe) => accepted | recipe.Picks[_toolSelections.Count]);

    private bool AcceptToolObject(ConstructionView.ObjectPick pick)
    {
        var kind = GetInputKind(pick.Value);
        if ((_toolInput & kind) == 0) return false;
        var tool = DrawingTools[_activeToolIndex];
        if ((tool.Command is AttachDetachTool or "Locus") && pick.Output != 0) return false;
        if (tool.Command == "Net" && pick.Value.FaceLoops.Count < 4) return false;
        if (tool.Spatial && pick.Inside && (kind & (Plane | Solid | Surface | PolygonRegion | Circle)) != 0) return true;
        if (pick.Inside && (tool.Command is "PointOnObject" or AttachDetachTool || (kind & AreaRegion) != 0))
            return GeometryPath.IsAttachableRegion(pick.Value);
        return !pick.Inside;
    }

    private void GraphClicked(GeoVector position, ConstructionView.ObjectPick pick)
    {
        if (_activeToolIndex == 0)
        {
            SelectAlgebraItem(pick?.Label);
            if (pick is null) return;
            DispatchObjectEvent(pick.Label, "OnClick");
            return;
        }
        if (_toolDialog is not null) return;
        if (!position.Finite && pick is null)
        {
            SetStatus(Loc.T("modules.geometry.toolInteraction.cannotPlace"));
            return;
        }
        Guard(() => PickToolInput(position, pick));
    }

    private void PickToolInput(GeoVector position, ConstructionView.ObjectPick pick)
    {
        if (Evaluation is null || _renderedRevision != Document.EvaluationRevision)
            throw new InvalidOperationException(Loc.T("modules.geometry.toolInteraction.updating"));
        var tool = DrawingTools[_activeToolIndex];
        if (tool.Command == AttachDetachTool)
        {
            PickAttachment(pick);
            return;
        }
        if (tool.Command == "PointOnObject")
        {
            if (pick is null) throw new FormatException(tool.Help);
            string label = ConstructionDocument.NextPointLabel(Document.State.Objects);
            string definition;
            if (pick.Inside && GeometryPath.TryGetRegionDefinition(pick.Reference, pick.Value, position, out definition))
                ExecuteInGraphics($"{label}={definition}");
            else if (!pick.Inside && GeometryPath.TryGetParameter(pick.Value, position, out double parameter))
                ExecuteInGraphics($"{label}=PointOnObject({pick.Reference},{ComputerAlgebra.Number(parameter)})");
            else throw new FormatException(Loc.T("modules.geometry.toolInteraction.cannotCreateConstraint"));
            return;
        }
        if (pick is null && ((_toolInput & Point) == 0 || tool.Command is "Locus" or "Relation")) throw new FormatException(tool.Help);
        if (tool.Command == "Locus" && _toolSelections.Count > 0
            && (Document.State.Objects.Any(item => item.Label == pick.Label && ConstructionDocument.IsRegionPoint(item))
                || !ConstructionKernel.DependsOn(Document.State, _toolSelections[0].Object.Label, pick.Label)))
            throw new FormatException(Loc.T("modules.geometry.toolInteraction.selectDrivingPoint"));
        var kind = pick is null ? Point : GetInputKind(pick.Value);
        var point = (kind & Point) != 0 && pick is not null ? pick.Value.Origin : position;

        if (tool.Command == "Point")
        {
            if (pick is null)
            {
                string label = ConstructionDocument.NextPointLabel(Document.State.Objects);
                var placedPoint = NewPointAt(position);
                ExecuteInGraphics($"{label}={placedPoint.Definition}");
            }
            return;
        }
        if (tool.CloseAtFirst && _toolSelections.Count >= tool.MinimumPoints
            && SamePick(_toolSelections[0], pick, point))
        {
            CompleteTool(tool);
            return;
        }
        if (_toolSelections.Any(item => SamePick(item, pick, point)))
        {
            var alternative = pick is null ? null : _view.PickObject(_view.Project(position),
                candidate => AcceptToolObject(candidate) && !_toolSelections.Any(item => item.Object?.Reference == candidate.Reference));
            if (alternative is null) throw new FormatException(Loc.T("modules.geometry.toolInteraction.selectOtherPoint"));
            pick = alternative;
            kind = GetInputKind(pick.Value);
            point = (kind & Point) != 0 ? pick.Value.Origin : position;
        }
        if (tool.Command == "Intersect" && _toolSelections.Count == 0 && pick is not null)
        {
            var crossing = IntersectionAt(position, pick);
            if (crossing is { } intersection)
            {
                string label = ConstructionDocument.NextPointLabel(Document.State.Objects);
                ExecuteInGraphics($"{label}={intersection.Definition}");
                return;
            }
        }

        var placement = pick is null ? NewPointAt(position) : (Definition: (string)null, Position: point);
        var recipe = MatchingRecipes(tool).FirstOrDefault(candidate => candidate.Picks.Length == _toolSelections.Count + 1
            && (candidate.Picks[_toolSelections.Count] & kind) != 0);
        _toolSelections.Add(new(pick, placement.Position, kind, placement.Definition));
        if (_toolSelections.Count == 1 && tool.Command is "Polygon" or "RigidPolygon" or "VectorPolygon" or "RegularPolygon")
            DispatchEvent("", "OnAddPolygon");
        RefreshToolBanner();
        if (recipe?.Number is { } input) _ = CompleteNumberToolAsync(tool, recipe, input);
        else if (recipe is not null) CompleteTool(tool, recipe);
    }

    private bool SamePick(ToolSelection previous, ConstructionView.ObjectPick current, GeoVector position)
    {
        if (previous.Object is not null) return previous.Object.Reference == current?.Reference;
        return current is null && Vector2.DistanceSquared(_view.Project(previous.Position), _view.Project(position)) < 49;
    }

    private (string Definition, GeoVector Position) NewPointAt(GeoVector position)
    {
        var crossing = IntersectionAt(position);
        if (crossing is { } intersection) return intersection;
        var pixel = _view.Project(position);
        var path = _view.PickObject(pixel, candidate => !candidate.Inside && ConstructionDocument.IsAttachablePath(candidate.Value), includePoints: false);
        if (path is not null && GeometryPath.TryGetParameter(path.Value, _view.PositionAt(pixel, path), out double parameter))
        {
            string definition = $"PointOnObject({path.Reference},{ComputerAlgebra.Number(parameter)})";
            if (EvaluateToolExpression(definition) is { Kind: GeometryKind.Point } constrained)
                return (definition, constrained.Origin);
        }
        var captured = _view.CapturePoint(position);
        return (Coordinates(captured), captured);
    }

    private (string Definition, GeoVector Position)? IntersectionAt(GeoVector cursor, ConstructionView.ObjectPick first = null)
    {
        var pixel = _view.Project(cursor);
        var paths = _view.PickPathsAt(pixel, candidate => (GetInputKind(candidate.Value) & (Linear | Conic | Function)) != 0);
        double best = 12 * 12;
        (string Definition, GeoVector Position)? nearest = null;
        for (int i = 0; i < Math.Min(paths.Length - 1, 3); i++)
        for (int j = i + 1; j < paths.Length; j++)
        {
            var a = paths[i];
            var b = paths[j];
            if (first is not null && first.Reference != a.Reference && first.Reference != b.Reference) continue;
            string command = $"Intersect({a.Reference},{b.Reference})";
            var value = EvaluateToolExpression(command);
            if (value is null) continue;
            IReadOnlyList<GeometryValue> results = value.Kind == GeometryKind.List ? value.Items : new[] { value };
            for (int result = 0; result < results.Count; result++)
            {
                var point = results[result];
                if (point.Kind != GeometryKind.Point) continue;
                double distance = Vector2.DistanceSquared(pixel, _view.Project(point.Origin));
                if (distance >= best) continue;
                best = distance;
                nearest = ($"ConstructionOutput({command},{result + 1})", point.Origin);
            }
        }
        return nearest;
    }

    private GeometryValue EvaluateToolExpression(string expression)
    {
        try { return ConstructionKernel.EvaluateExpression(Document.State, Evaluation, expression, _lifetime.Token); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return null; }
    }

    private GeometryValue BuildToolPreview(GeoVector cursor)
    {
        if (_toolSelections.Count == 0 || _toolDialog is not null || (_toolInput & Point) == 0) return null;
        var tool = DrawingTools[_activeToolIndex];
        var snapped = _view.PickPointAt(_view.Project(cursor), item => item.Value.Kind == GeometryKind.Point);
        if (snapped is not null) cursor = snapped.Value.Origin;
        if (_toolSelections[0].Object?.Value is { Kind: GeometryKind.Polygon } basis && tool.Command is "Prism" or "Pyramid")
        {
            var vertices = basis.Points;
            var paths = new List<GeoVector[]>();
            if (tool.Command == "Pyramid")
                paths.AddRange(vertices.Select(vertex => new[] { vertex, cursor }));
            else
            {
                var delta = cursor - vertices[0];
                paths.Add(vertices.Append(vertices[0]).Select(vertex => vertex + delta).ToArray());
                paths.AddRange(vertices.Select(vertex => new[] { vertex, vertex + delta }));
            }
            return new() { Kind = GeometryKind.Curve, Paths = paths };
        }
        if ((_toolSelections[0].Kind & Point) == 0) return null;
        var points = _toolSelections.Select(item => item.Position).Append(cursor).ToArray();
        var first = points[0];
        var direction = cursor - first;
        if (direction.Length < 1e-10) return null;
        switch (tool.Command)
        {
            case "Line": return new() { Kind = GeometryKind.Line, Origin = first, Direction = direction };
            case "Ray": return new() { Kind = GeometryKind.Ray, Origin = first, Direction = direction };
            case "Sphere" when points.Length == 2:
                double radius = direction.Length;
                return new() { Kind = GeometryKind.Curve, Paths = Enumerable.Range(0, 3).Select(plane =>
                    Enumerable.Range(0, 49).Select(index =>
                    {
                        var (sin, cos) = Math.SinCos(index * Math.Tau / 48);
                        return first + (plane switch { 0 => new GeoVector(cos, sin), 1 => new(cos, 0, sin), _ => new(0, cos, sin) }) * radius;
                    }).ToArray()).ToArray() };
            case "Cylinder" or "Cone" when points.Length == 2:
                return new() { Kind = GeometryKind.Curve, Paths = new[] { points } };
            case "Plane" when points.Length <= 3:
                return new() { Kind = GeometryKind.Curve, Paths = new[] { points.Length == 3 ? points.Append(first).ToArray() : points } };
            case "Circle" when points.Length == 2:
                return new() { Kind = GeometryKind.Circle, Paths = new[] { Enumerable.Range(0, 49).Select(index =>
                    first + new GeoVector(Math.Cos(index * Math.Tau / 48), Math.Sin(index * Math.Tau / 48)) * direction.Length).ToArray() } };
            case "Vector": return new() { Kind = GeometryKind.Vector, Paths = new[] { points } };
            case "Segment":
            case "PolyLine":
            case "FitLine":
            case "PerpendicularBisector":
            case "Midpoint":
            case "Angle":
            case "AngleBisector": return new() { Kind = GeometryKind.Curve, Paths = new[] { points } };
            case "Polygon":
            case "RegularPolygon":
            case "RigidPolygon":
            case "VectorPolygon":
                return new() { Kind = GeometryKind.Curve, Paths = new[] { points.Length >= 3 ? points.Append(first).ToArray() : points } };
            default: return null;
        }
    }

    private void ClearToolSelection()
    {
        _toolDialog?.Hide();
        _toolSelections.Clear();
        RefreshToolBanner();
    }

    private void RefreshToolBanner()
    {
        var tool = DrawingTools[_activeToolIndex];
        _toolInput = tool.Command == AttachDetachTool && _toolSelections.Count > 0
            ? ConstraintPath | Region : NextToolInput(tool);
        _view.ToolPreview = _toolSelections.Count > 0 && (_toolInput & Point) != 0 ? BuildToolPreview : null;
        _view.ShowToolSelection(_toolSelections.Where(item => item.Object is not null).Select(item => item.Object.Label),
            _toolSelections.Where(item => item.Object is null).Select(item => item.Position).ToArray());
        string progress = _toolSelections.Count > 0 ? Loc.T("modules.geometry.toolInteraction.selectedCount", _toolSelections.Count) : "";
        string help = tool.Command == AttachDetachTool && _toolSelections.Count > 0 ? Loc.T("modules.geometry.toolInteraction.selectPathOrRegion") : tool.Help;
        if (ActiveGraphics.ThreeDimensional && (_toolInput & Point) != 0)
            help += Loc.T("modules.geometry.toolInteraction.workPlaneInfo", Document.State.WorkPlane, Document.State.WorkPlaneOffset.ToString("G5"));
        if (_toolBannerText is not null) _toolBannerText.Text = $"{tool.Name} · {help}{progress}";
        if (_finishTool is not null)
        {
            _finishTool.Visibility = tool.MinimumPoints > 0 ? Visibility.Visible : Visibility.Collapsed;
            _finishTool.IsEnabled = _toolSelections.Count >= tool.MinimumPoints;
        }
        SetStatus(help + progress);
    }

    private async Task CompleteNumberToolAsync(DrawingTool tool, ToolRecipe recipe, NumberInput input)
    {
        try
        {
            if (_root.XamlRoot is null) throw new InvalidOperationException(Loc.T("modules.geometry.toolInteraction.workspaceNotReady"));
            var box = new NumberBox
            {
                Header = input.Name, Value = input.Default, Minimum = input.Minimum, Maximum = input.Maximum,
                MinWidth = 240, MinHeight = 42, ValidationMode = NumberBoxValidationMode.Disabled,
            };
            var dialog = new ContentDialog
            {
                XamlRoot = _root.XamlRoot, RequestedTheme = _root.ActualTheme, Title = tool.Name, Content = box,
                PrimaryButtonText = Loc.T("modules.geometry.toolInteraction.create"), CloseButtonText = Loc.T("modules.geometry.toolInteraction.cancel"), DefaultButton = ContentDialogButton.Primary,
            };
            void UpdateEnabled() => dialog.IsPrimaryButtonEnabled = double.IsFinite(box.Value)
                && box.Value >= input.Minimum && box.Value <= input.Maximum
                && (!input.Integer || box.Value == Math.Truncate(box.Value))
                && (!(input.Nonzero || tool.Command == "Dilate") || box.Value != 0);
            box.ValueChanged += (_, _) => UpdateEnabled();
            dialog.PrimaryButtonClick += (_, args) =>
            {
                UpdateEnabled();
                args.Cancel = !dialog.IsPrimaryButtonEnabled;
            };
            UpdateEnabled();
            _toolDialog = dialog;
            int revision = Document.EvaluationRevision;
            LocalizedTypography.Apply(dialog);
            var result = await dialog.ShowAsync();
            _toolDialog = null;
            if (!_closed && result == ContentDialogResult.Primary && _toolSelections.Count == recipe.Picks.Length
                && revision == Document.EvaluationRevision && ReferenceEquals(tool, DrawingTools[_activeToolIndex]))
                CompleteTool(tool, recipe, box.Value);
            else if (!_closed) ClearToolSelection();
        }
        catch (Exception ex)
        {
            if (!_closed)
            {
                ClearToolSelection();
                SetStatus(ex.GetBaseException().Message);
            }
        }
        finally { _toolDialog = null; }
    }

    private void CompleteTool(DrawingTool tool, ToolRecipe recipe = null, double? number = null)
    {
        if (tool.Command == "Relation")
        {
            var picks = _toolSelections.Select(item => item.Object).ToArray();
            ClearToolSelection();
            if (picks.Any(pick => pick is null)) { SetStatus(Loc.T("modules.geometry.toolInteraction.selectExistingObject")); return; }
            RunFileAction(() => ShowRelationAsync(picks[0], picks[1]));
            return;
        }
        if (tool.Command == "Angle" && _toolSelections[0].Object is { Value.Kind: GeometryKind.Polygon } anglePolygon)
        {
            var angles = Enumerable.Range(1, anglePolygon.Value.Points.Count).Select(index => Measurement(
                $"Angle({anglePolygon.Reference},{index})", new[] { $"PolygonVertex({anglePolygon.Reference},{index})" }, Loc.T("modules.geometry.toolInteraction.angle")));
            ClearToolSelection();
            ExecuteInGraphics(string.Join(';', angles));
            return;
        }
        var definitions = new List<string>();
        var objects = Document.State.Objects.ToList();
        var args = new List<string>();
        string AddOutput(string definition, bool point = false, string prefix = "g")
        {
            string label = point ? ConstructionDocument.NextPointLabel(objects) : ConstructionDocument.NextLabel(objects, prefix);
            objects.Add(new() { Label = label, Definition = definition });
            definitions.Add($"{label}={definition}");
            return label;
        }
        int livePoints = tool.Command switch
        {
            "RigidPolygon" => 2,
            "VectorPolygon" => 1,
            _ => _toolSelections.Count,
        };
        for (int i = 0; i < livePoints; i++)
        {
            var item = _toolSelections[i];
            if (item.Object is { } existing) args.Add(existing.Reference);
            else
            {
                args.Add(AddOutput(item.Definition ?? Coordinates(item.Position), point: true));
            }
        }
        if (number is { } parameter) args.Add(ComputerAlgebra.Number(parameter));

        string command = recipe?.Format is { } format
            ? string.Format(CultureInfo.InvariantCulture, format, args.Cast<object>().ToArray())
            : $"{tool.Command}({string.Join(',', args)})";
        command = tool.Command switch
        {
            "FitLine" or "ConvexHull" or "MinimumSpanningTree" or "DelaunayTriangulation" or "Voronoi" or "TravelingSalesman"
                => $"{tool.Command}({{{string.Join(',', args)}}})",
            "RigidPolygon" => $"RigidPolygon({{{string.Join(',', _toolSelections.Select(item => Coordinates(item.Position)))}}},{args[0]},{args[1]})",
            "VectorPolygon" => $"VectorPolygon({args[0]},{{{string.Join(',', _toolSelections.Skip(1).Select((item, index) =>
                $"Vector({Coordinates(item.Position - _toolSelections[index].Position)})"))}}})",
            "Angle" when number.HasValue => FixedAngle(args, objects, definitions),
            "Angle" => Measurement(command, args, Loc.T("modules.geometry.toolInteraction.angle")),
            "Distance" when command.StartsWith("Length(", StringComparison.Ordinal) => Measurement(command, args, Loc.T("modules.geometry.toolInteraction.length")),
            "Distance" when command.StartsWith("Perimeter(", StringComparison.Ordinal) => Measurement(command, args, Loc.T("modules.geometry.toolInteraction.perimeter")),
            "Distance" => Measurement(command, args, Loc.T("modules.geometry.toolInteraction.distance")),
            "Area" => Measurement(command, args, Loc.T("modules.geometry.toolInteraction.area")),
            "Volume" => Measurement(command, args, Loc.T("modules.geometry.toolInteraction.volume")),
            "SurfaceArea" => Measurement(command, args, Loc.T("modules.geometry.toolInteraction.surfaceArea")),
            "Slope" => Measurement(command, args, Loc.T("modules.geometry.toolInteraction.slope")),
            "Segment" when number.HasValue => $"Segment({args[0]},{AddOutput($"PointOnObject(Circle({args[0]},{args[1]}),0)", point: true)})",
            _ => command,
        };

        string polygon = null;
        var edges = new HashSet<string>(StringComparer.Ordinal);
        int vertices = tool.Command == "RegularPolygon" ? (int)number.Value : _toolSelections.Count;
        if (tool.Command is "Polygon" or "RigidPolygon" or "VectorPolygon" or "RegularPolygon")
        {
            polygon = AddOutput(command, prefix: "poly");
            int firstGenerated = tool.Command switch { "RegularPolygon" or "RigidPolygon" => 3, "VectorPolygon" => 2, _ => vertices + 1 };
            for (int index = firstGenerated; index <= vertices; index++)
                AddOutput($"PolygonVertex({polygon},{index})", point: true);
            for (int index = 1; index <= vertices; index++)
                edges.Add(AddOutput($"PolygonSide({polygon},{index})", prefix: "s"));
        }
        else if ((tool.Command is "Intersect" or "Tangent" or "AngleBisector" or "Root" or "Extremum")
            && definitions.Count == 0 && EvaluateToolExpression(command) is { } result)
        {
            if (result.Kind == GeometryKind.List)
            {
                for (int index = 0; index < result.Items.Count; index++)
                    AddOutput($"ConstructionOutput({command},{index + 1})", result.Items[index].Kind == GeometryKind.Point);
                if (result.Items.Count == 0)
                {
                    if (tool.Command == "Intersect" && _toolSelections.All(item => (item.Kind & (Linear | Conic)) != 0))
                    {
                        var first = _toolSelections[0].Kind;
                        var second = _toolSelections[1].Kind;
                        int count = (first & Linear) != 0 && (second & Linear) != 0 ? 1
                            : first == Circle && second == Circle || ((first | second) & Linear) != 0 ? 2 : 4;
                        for (int index = 1; index <= count; index++)
                            AddOutput($"ConstructionOutput({command},{index})", point: true);
                    }
                    else
                    {
                        ClearToolSelection();
                        SetStatus(Loc.T("modules.geometry.toolInteraction.noResult"));
                        return;
                    }
                }
            }
            else AddOutput(command, result.Kind == GeometryKind.Point);
        }
        else AddOutput(command, point: tool.Command is "Midpoint" or "ClosestPoint");

        ClearToolSelection();
        uint polygonColor = 0;
        ExecuteInGraphics(string.Join(';', definitions), item =>
        {
            if (item.Label == polygon) polygonColor = item.Color;
            return edges.Contains(item.Label) ? item with { Color = polygonColor, ShowLabel = false } : item;
        });
        if (polygon is not null) DispatchEvent(polygon, "OnAddPolygonComplete");
    }

    private static string FixedAngle(List<string> args, List<ConstructionObject> objects, List<string> definitions)
    {
        string rotated = ConstructionDocument.NextPointLabel(objects);
        string radians = $"({args[2]})*pi/180";
        definitions.Add($"{rotated}=Rotate({args[0]},{radians},{args[1]})");
        return Measurement(radians, new[] { args[0], args[1], rotated }, Loc.T("modules.geometry.toolInteraction.angle"));
    }

    private static string Measurement(string expression, IEnumerable<string> sources, string kind)
        => $"Measure({expression},{{{string.Join(',', sources)}}},\"{kind}\")";

    private void PickAttachment(ConstructionView.ObjectPick pick)
    {
        if (pick is null || pick.Output != 0) throw new FormatException(Loc.T("modules.geometry.toolInteraction.selectSingleAttachable"));
        if (_toolSelections.Count > 0)
        {
            Document.AttachPoint(Evaluation, _toolSelections[0].Object.Label, pick.Label, pick.Inside);
            ClearToolSelection();
            return;
        }

        var item = Document.State.Objects.FirstOrDefault(candidate => candidate.Label == pick.Label);
        if (item is null || item.Fixed || pick.Value.Kind != GeometryKind.Point)
            throw new FormatException(Loc.T("modules.geometry.toolInteraction.selectMovableFreeOrAttached"));
        if (ConstructionDocument.AttachedPath(item, pick.Value) is not null)
        {
            Document.DetachPoint(Evaluation, pick.Label);
            return;
        }
        if (!ConstructionDocument.IsFreePoint(item)) throw new FormatException(Loc.T("modules.geometry.toolInteraction.selectMovableFreePoint"));
        _toolSelections.Add(new(pick, pick.Value.Origin, Point));
        RefreshToolBanner();
    }
}

