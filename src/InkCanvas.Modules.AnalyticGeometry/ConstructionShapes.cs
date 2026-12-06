using System.Numerics;
using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Selection;

namespace InkCanvas.Modules.AnalyticGeometry;

internal static class ConstructionShapes
{
    public const string Provider = "inkcanvas.geometry-construction";
    public static List<InkStroke> Create(ConstructionSnapshot state, ConstructionEvaluation evaluation, Matrix3x2 placement,
        ConstructionTypography typography, ConstructionTextOutlines outlines, Guid? group = null, bool preview = false,
        bool encodeDefinition = true, CancellationToken token = default, ConstructionSnapshot document = null)
    {
        var source = new ShapeSource(group ?? Guid.NewGuid(), Provider, encodeDefinition ? ConstructionExport.Encode(document ?? state) : "");
        var projection = new GeometryProjection(state, ConstructionExport.Width, ConstructionExport.Height);
        var strokes = new List<InkStroke>();
        var labels = new List<(string Text, Vector2 Position, float Size, uint Color)>();
        int points = 0;
        foreach (var item in state.Objects.Where(evaluation.IsVisible))
        {
            token.ThrowIfCancellationRequested();
            if (item.Image is not null) continue;
            if (!evaluation.Values.TryGetValue(item.Label, out var value) || !value.Defined) continue;
            foreach (var path in projection.Paths(value))
            {
                if (item.LineStyle == GeometryLineStyle.Solid) Add(path, item.Color, item.LineWidth);
                else AddDashed(path, item);
            }
            foreach (var point in value.Points)
            {
                var p = projection.Project(point);
                if (p.X < 0 || p.X > ConstructionExport.Width || p.Y < 0 || p.Y > ConstructionExport.Height) continue;
                float radius = GeometryObjectStyle.Radius(item);
                if (item.PointStyle is GeometryPointStyle.Dot or GeometryPointStyle.PlainDot)
                    Add([p, p + new Vector2(.01f, 0)], item.Color, radius * 2);
                else if (item.PointStyle == GeometryPointStyle.Ring)
                    Add(Enumerable.Range(0, 33).Select(index =>
                    {
                        var (sin, cos) = MathF.SinCos(index * MathF.Tau / 32);
                        return p + new Vector2(cos, sin) * radius;
                    }).ToArray(), item.Color, 1.6);
                else
                    foreach (var marker in GeometryObjectStyle.MarkerPaths(item.PointStyle, p, radius))
                        Add(marker, item.Color, 1.6, GeometryObjectStyle.FilledMarker(item.PointStyle) ? [marker.Length] : null);
            }
            if (typography.GetText(item, value, projection) is { } label)
                labels.Add((label.Text, label.Position, label.Size, item.Color));
        }
        if (state.Axes)
        {
            var axes = state.ThreeDimensional ? new[] { new GeoVector(8, 0), new GeoVector(0, 8), new GeoVector(0, 0, 8) }
                : new[] { new GeoVector(state.XMax, 0), new GeoVector(0, state.YMax) };
            var origins = state.ThreeDimensional ? new[] { new GeoVector(), new GeoVector(), new GeoVector() }
                : new[] { new GeoVector(state.XMin, 0), new GeoVector(0, state.YMin) };
            for (int i = 0; i < axes.Length; i++)
            {
                var axis = new GeometryValue { Paths = new[] { new[] { origins[i], axes[i] } } };
                foreach (var path in projection.Paths(axis)) Add(path, 0xFF818B99, 1);
            }
            foreach (var label in typography.AxisLabels(state, projection, (float)ConstructionExport.Width, (float)ConstructionExport.Height))
            {
                if (label.Tick is { } tick)
                {
                    var half = label.Horizontal ? new Vector2(0, 3) : new Vector2(3, 0);
                    Add([tick - half, tick + half], 0xFF818B99, 1);
                }
                AddText(label.Text, label.Position, typography.AxisSize, 0xFF64748B, "Segoe UI");
            }
        }
        foreach (var label in labels)
            AddText(label.Text, label.Position, label.Size, label.Color);
        return strokes;

        void AddDashed(Vector2[] path, ConstructionObject item)
        {
            var pattern = GeometryObjectStyle.Dashes(item.LineStyle);
            var current = new List<Vector2>(8) { path[0] };
            int phase = 0;
            double remaining = pattern[0] * item.LineWidth;
            for (int index = 1; index < path.Length; index++)
            {
                token.ThrowIfCancellationRequested();
                var start = path[index - 1];
                var delta = path[index] - start;
                double length = delta.Length();
                double traveled = 0;
                while (traveled < length - 1e-6)
                {
                    double step = Math.Min(length - traveled, remaining);
                    var end = start + delta * (float)((traveled + step) / length);
                    traveled += step;
                    remaining -= step;
                    if ((phase & 1) == 0) current.Add(end);
                    if (remaining > 1e-6) continue;
                    if ((phase & 1) == 0)
                    {
                        Add(current.ToArray(), item.Color, item.LineWidth);
                        current.Clear();
                    }
                    else current.Add(end);
                    phase = (phase + 1) % pattern.Length;
                    remaining = pattern[phase] * item.LineWidth;
                }
            }
            if (current.Count > 1) Add(current.ToArray(), item.Color, item.LineWidth);
        }

        void AddText(string text, Vector2 position, float size, uint color, string font = "Cambria Math")
        {
            token.ThrowIfCancellationRequested();
            var rings = outlines.Create(text, position, size, font);
            if (rings.Length > 0)
                Add(rings.SelectMany(ring => ring).ToArray(), color, 1, rings.Select(ring => ring.Length).ToArray());
        }

        void Add(Vector2[] path, uint color, double width, int[] rings = null)
        {
            points += path.Length;
            if (points > 200000) throw new FormatException(Loc.T("modules.geometry.constructionShapes.tooManyVertices"));
            var style = new StrokeAttributes { BaseWidth = (float)width, TaperKind = TaperKind.None, Nib = PenNib.Round,
                Color = new InkColor(preview ? (byte)Math.Min(160,color >> 24) : (byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color) };
            var stroke = new InkStroke(style) { IsRecognizedShape = true, ShapeSource = rings is null ? source : source with { FilledContourLengths = rings } };
            stroke.RestorePoints(path.Select(point => new InkPoint(point.X, point.Y, .5f, style.BaseWidth, 0)));
            stroke.Complete();
            stroke.ObjectFrame = new SelectionFrame(new Rect(0, 0, (float)ConstructionExport.Width, (float)ConstructionExport.Height), Matrix3x2.Identity);
            stroke.Transform(placement, scaleWidth: false); strokes.Add(stroke);
        }
    }
}
