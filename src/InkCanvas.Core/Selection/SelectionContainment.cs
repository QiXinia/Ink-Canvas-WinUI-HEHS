using System.Numerics;
using Clipper2Lib;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Shapes;

namespace InkCanvas.Core.Selection;

/// <summary>Full containment in a view-space rectangle or the filled area of a lasso.</summary>
public readonly struct SelectionContainment
{
    internal const double ClipScale = 1024;
    private readonly Rect _bounds;
    private readonly LassoGeometry _lasso;
    private readonly Matrix3x2 _view;

    public SelectionContainment(Rect rectangle, Matrix3x2 view) => (_bounds, _lasso, _view) = (rectangle, null, view);
    public SelectionContainment(LassoGeometry lasso, Matrix3x2 view) =>
        (_bounds, _lasso, _view) = (lasso.IsValid ? lasso.Bounds : Rect.Empty, lasso, view);

    public bool ContainsStroke(InkStroke stroke)
    {
        if (_bounds.IsEmpty || stroke.Count == 0) return false;
        if (stroke.ShapeSource?.Geometry is { Construction: ShapeConstruction.Connector,
            LineStyle: ShapeLineStyle.Dashed or ShapeLineStyle.Dotted })
        {
            var contours = ShapeDefinition.RenderContours(stroke);
            return contours.Count > 0 && contours.All(ContainsStroke);
        }

        bool inkWash = InkBrush.UsesInkWash(stroke);
        var worldBounds = stroke.Bounds;
        if (inkWash)
        {
            // The spline can overshoot adjacent samples and the dry brush extends past the last sample.
            float spread = MathF.Max(worldBounds.Width, worldBounds.Height) / 8 + 3 * stroke.MaxPointHalfWidth + 32;
            worldBounds = worldBounds.Inflate(spread);
        }
        else if (stroke.Attributes.Nib == PenNib.Ellipse45)
        {
            // A tilted nib can project a wider outline than the untilted oval's minor axis.
            worldBounds = worldBounds.Inflate(MathF.Max(.25f, stroke.MaxPointHalfWidth) * .55f);
        }
        var bounds = LassoGeometry.TransformBounds(worldBounds, _view);
        if (!_bounds.Intersects(bounds)) return false;
        if (ContainsBounds(bounds)) return true;
        if (stroke.ShapeSource?.IsFill == true) return ContainsFill(stroke);
        if (inkWash) return ContainsInkWash(stroke);

        // The outline contains the endpoints. Reject a long, partly boxed stroke before building its capsules.
        if (!_bounds.Contains(Vector2.Transform(stroke.Points[0].Position, _view))
            || !_bounds.Contains(Vector2.Transform(stroke.Points[^1].Position, _view))) return false;
        Span<Vector2> outline = stackalloc Vector2[26];
        for (int i = 0; i < Math.Max(1, stroke.Count - 1); i++)
        {
            int count = StrokeGeometry.WriteInkSegment(stroke, i, 1, outline);
            if (!ContainsContour(outline[..count], _view)) return false;
        }
        return true;
    }

    public bool ContainsFrame(SelectionFrame frame)
    {
        if (_bounds.IsEmpty || frame.Bounds.IsEmpty) return false;
        var b = frame.Bounds;
        Span<Vector2> corners = stackalloc Vector2[] { new(b.Left, b.Top), new(b.Right, b.Top),
            new(b.Right, b.Bottom), new(b.Left, b.Bottom) };
        return ContainsContour(corners, frame.Transform * _view);
    }

    private bool ContainsFill(InkStroke stroke)
    {
        var subject = _lasso is null ? null : new Paths64();
        foreach (var (start, count) in stroke.FillContours())
        {
            var path = subject is null ? null : new Path64(count);
            for (int i = start; i < start + count; i++)
            {
                var point = Vector2.Transform(stroke.Points[i].Position, _view);
                if (!_bounds.Contains(point)) return false;
                path?.Add(ToClipPoint(point));
            }
            subject?.Add(path);
        }
        return _lasso is null || _lasso.ContainsPaths(subject);
    }

    private bool ContainsInkWash(InkStroke stroke)
    {
        for (int start = 0; start < stroke.Count - 1; start += CalligraphyBrushGeometry.ChunkPointCount)
        {
            int end = Math.Min(start + CalligraphyBrushGeometry.ChunkPointCount, stroke.Count - 1);
            var chunk = CalligraphyBrushGeometry.BuildChunk(stroke, start, end, start == 0, end == stroke.Count - 1, stroke.IsCompleted);
            if (chunk is null) continue;
            if (!ContainsContours(chunk.WetBody) || !ContainsContours(chunk.GreyDryDrag)
                || !ContainsContours(chunk.OuterClusters) || !ContainsContours(chunk.CoreClusters)) return false;
        }
        return true;
    }

    private bool ContainsContours(Vector2[][] contours)
    {
        foreach (var contour in contours)
            if (!ContainsContour(contour, _view)) return false;
        return true;
    }

    private bool ContainsContour(ReadOnlySpan<Vector2> contour, Matrix3x2 transform)
    {
        var min = new Vector2(float.PositiveInfinity);
        var max = new Vector2(float.NegativeInfinity);
        foreach (var vertex in contour)
        {
            var point = Vector2.Transform(vertex, transform);
            if (!_bounds.Contains(point)) return false;
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
        if (_lasso is null || _lasso.ContainsBounds(new Rect(min.X, min.Y, max.X, max.Y))) return true;

        var path = new Path64(contour.Length);
        foreach (var vertex in contour) path.Add(ToClipPoint(Vector2.Transform(vertex, transform)));
        return _lasso.ContainsPaths(new Paths64 { path });
    }

    private bool ContainsBounds(Rect bounds) => _lasso?.ContainsBounds(bounds)
        ?? (bounds.Left >= _bounds.Left && bounds.Right <= _bounds.Right
            && bounds.Top >= _bounds.Top && bounds.Bottom <= _bounds.Bottom);

    internal static Point64 ToClipPoint(Vector2 point) => new(point.X * ClipScale, point.Y * ClipScale);
}
