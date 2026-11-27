using System.Numerics;
using InkCanvas.AnalyticGeometry.Construction;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Rect = Windows.Foundation.Rect;

namespace InkCanvas.Modules.AnalyticGeometry;

internal sealed class ConstructionTextOutlines
{
    private const float FlatteningTolerance = .18f;
    private readonly Dictionary<(string Text, float Size, string Font), (Vector2[][] Rings, Rect Bounds)> _cache = new();

    public Vector2[][] Create(string text, Vector2 position, float size, string font = "Cambria Math")
    {
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y)
            || position.X >= ConstructionExport.Width || position.Y >= ConstructionExport.Height) return [];
        var key = (text, size, font);
        if (!_cache.TryGetValue(key, out var outline))
        {
            var device = CanvasDevice.GetSharedDevice();
            using var format = new CanvasTextFormat { FontFamily = font, FontSize = size, WordWrapping = CanvasWordWrapping.NoWrap };
            using var layout = new CanvasTextLayout(device, text, format, (float)ConstructionExport.Width, (float)ConstructionExport.Height);
            using var glyphs = CanvasGeometry.CreateText(layout);
            using var flattened = glyphs.Simplify(CanvasGeometrySimplification.Lines, Matrix3x2.Identity, FlatteningTolerance);
            outline = (ReadRings(flattened), flattened.ComputeBounds());
            if (outline.Rings.Sum(ring => ring.Length) <= 4096)
            {
                if (_cache.Count >= 128) _cache.Clear();
                _cache.Add(key, outline);
            }
        }
        var bounds = outline.Bounds;
        double left = position.X + bounds.Left, right = position.X + bounds.Right;
        double top = position.Y + bounds.Top, bottom = position.Y + bounds.Bottom;
        if (outline.Rings.Length == 0 || right <= 0 || bottom <= 0 || left >= ConstructionExport.Width || top >= ConstructionExport.Height) return [];
        if (left >= 0 && top >= 0 && right <= ConstructionExport.Width && bottom <= ConstructionExport.Height)
            return outline.Rings.Select(ring => ring.Select(point => point + position).ToArray()).ToArray();

        var resource = CanvasDevice.GetSharedDevice();
        using var path = new CanvasPathBuilder(resource);
        path.SetFilledRegionDetermination(CanvasFilledRegionDetermination.Winding);
        foreach (var ring in outline.Rings)
        {
            path.BeginFigure(ring[0] + position);
            for (int index = 1; index < ring.Length; index++) path.AddLine(ring[index] + position);
            path.EndFigure(CanvasFigureLoop.Closed);
        }
        using var geometry = CanvasGeometry.CreatePath(path);
        using var viewport = CanvasGeometry.CreateRectangle(resource, 0, 0, (float)ConstructionExport.Width, (float)ConstructionExport.Height);
        using var clipped = geometry.CombineWith(viewport, Matrix3x2.Identity, CanvasGeometryCombine.Intersect);
        return ReadRings(clipped);
    }

    private static Vector2[][] ReadRings(CanvasGeometry geometry)
    {
        var receiver = new RingReceiver();
        geometry.SendPathTo(receiver);
        return receiver.Rings.ToArray();
    }

    private sealed class RingReceiver : ICanvasPathReceiver
    {
        private readonly List<Vector2> _points = new();
        public List<Vector2[]> Rings { get; } = new();

        public void BeginFigure(Vector2 startPoint, CanvasFigureFill fill) { _points.Clear(); _points.Add(startPoint); }
        public void AddLine(Vector2 endPoint) => _points.Add(endPoint);
        public void EndFigure(CanvasFigureLoop loop)
        {
            if (_points.Count > 1 && _points[0] == _points[^1]) _points.RemoveAt(_points.Count - 1);
            if (_points.Count >= 3) Rings.Add(_points.ToArray());
        }
        public void SetFilledRegionDetermination(CanvasFilledRegionDetermination determination) { }
        public void SetSegmentOptions(CanvasFigureSegmentOptions options) { }
        public void AddCubicBezier(Vector2 first, Vector2 second, Vector2 end) => throw new InvalidOperationException("Text outlines must be flattened.");
        public void AddQuadraticBezier(Vector2 control, Vector2 end) => throw new InvalidOperationException("Text outlines must be flattened.");
        public void AddArc(Vector2 end, float radiusX, float radiusY, float rotation, CanvasSweepDirection direction, CanvasArcSize size)
            => throw new InvalidOperationException("Text outlines must be flattened.");
    }
}
