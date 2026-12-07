using System.Numerics;
using InkCanvas.Ink.Rendering;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using PdfSharp.Drawing;
using Windows.UI;

namespace InkCanvas.Modules.Pdf;

internal sealed class PdfBoardObjectDrawing(XGraphics graphics) : IBoardObjectDrawing
{
    public CanvasDevice Device => CanvasDevice.GetSharedDevice();
    public Matrix3x2 Transform { get; set; } = Matrix3x2.Identity;

    public void DrawTextLayout(CanvasTextLayout layout, float x, float y, Color color)
    {
        using var glyphs = CanvasGeometry.CreateText(layout);
        var path = ReadPath(glyphs);
        InTransform(Matrix3x2.CreateTranslation(x, y) * Transform, () => graphics.DrawPath(Brush(color), path));
    }

    public void FillRoundedRectangle(float x, float y, float width, float height, float radius, Color color)
    {
        using var shape = CanvasGeometry.CreateRoundedRectangle(Device, x, y, width, height, radius, radius);
        var path = ReadPath(shape);
        InTransform(Transform, () => graphics.DrawPath(Brush(color), path));
    }

    public void DrawLine(float x1, float y1, float x2, float y2, Color color, float width)
        => InTransform(Transform, () => graphics.DrawLine(new XPen(ToPdfColor(color), width), x1, y1, x2, y2));

    public void DrawGeometry(CanvasGeometry geometry, Color color, float width)
    {
        var path = ReadPath(geometry);
        InTransform(Transform, () => graphics.DrawPath(new XPen(ToPdfColor(color), width), path));
    }

    internal void InTransform(Matrix3x2 matrix, Action draw)
    {
        if (matrix.IsIdentity) { draw(); return; }
        var state = graphics.Save();
        try
        {
            graphics.MultiplyTransform(new XMatrix(matrix.M11, matrix.M12, matrix.M21, matrix.M22, matrix.M31, matrix.M32));
            draw();
        }
        finally { graphics.Restore(state); }
    }

    internal static XColor ToPdfColor(Color color) => XColor.FromArgb(color.A, color.R, color.G, color.B);
    private static XSolidBrush Brush(Color color) => new(ToPdfColor(color));

    private static XGraphicsPath ReadPath(CanvasGeometry geometry)
    {
        using var curves = geometry.Simplify(CanvasGeometrySimplification.CubicsAndLines);
        var receiver = new PathReceiver();
        curves.SendPathTo(receiver);
        return receiver.Path;
    }

    private sealed class PathReceiver : ICanvasPathReceiver
    {
        private Vector2 _current;
        public XGraphicsPath Path { get; } = new();

        public void BeginFigure(Vector2 start, CanvasFigureFill fill)
        {
            Path.StartFigure();
            _current = start;
        }

        public void EndFigure(CanvasFigureLoop loop)
        {
            if (loop == CanvasFigureLoop.Closed) Path.CloseFigure();
        }

        public void AddLine(Vector2 end)
        {
            Path.AddLine(Point(_current), Point(end));
            _current = end;
        }

        public void AddCubicBezier(Vector2 control1, Vector2 control2, Vector2 end)
        {
            Path.AddBezier(Point(_current), Point(control1), Point(control2), Point(end));
            _current = end;
        }

        public void AddQuadraticBezier(Vector2 control, Vector2 end)
            => AddCubicBezier(Vector2.Lerp(_current, control, 2f / 3), Vector2.Lerp(end, control, 2f / 3), end);

        public void AddArc(Vector2 end, float radiusX, float radiusY, float rotation, CanvasSweepDirection direction, CanvasArcSize size)
            => throw new InvalidOperationException("PDF outline arcs must be converted to cubic curves.");

        public void SetFilledRegionDetermination(CanvasFilledRegionDetermination determination)
            => Path.FillMode = determination == CanvasFilledRegionDetermination.Winding ? XFillMode.Winding : XFillMode.Alternate;

        public void SetSegmentOptions(CanvasFigureSegmentOptions options) { }
        private static XPoint Point(Vector2 point) => new(point.X, point.Y);
    }
}
