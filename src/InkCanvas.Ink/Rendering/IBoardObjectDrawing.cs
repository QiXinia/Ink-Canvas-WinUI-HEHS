using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Windows.UI;

namespace InkCanvas.Ink.Rendering;

// Native text and formulas share their layout and geometry between the canvas and PDF export.
public interface IBoardObjectDrawing
{
    CanvasDevice Device { get; }
    Matrix3x2 Transform { get; set; }
    void DrawTextLayout(CanvasTextLayout layout, float x, float y, Color color);
    void FillRoundedRectangle(float x, float y, float width, float height, float radius, Color color);
    void DrawLine(float x1, float y1, float x2, float y2, Color color, float width);
    void DrawGeometry(CanvasGeometry geometry, Color color, float width);
}

internal readonly struct CanvasBoardObjectDrawing(CanvasDrawingSession session) : IBoardObjectDrawing
{
    public CanvasDevice Device => session.Device;
    public Matrix3x2 Transform { get => session.Transform; set => session.Transform = value; }
    public void DrawTextLayout(CanvasTextLayout layout, float x, float y, Color color)
        => session.DrawTextLayout(layout, x, y, color);
    public void FillRoundedRectangle(float x, float y, float width, float height, float radius, Color color)
        => session.FillRoundedRectangle(x, y, width, height, radius, radius, color);
    public void DrawLine(float x1, float y1, float x2, float y2, Color color, float width)
        => session.DrawLine(x1, y1, x2, y2, color, width);
    public void DrawGeometry(CanvasGeometry geometry, Color color, float width)
        => session.DrawGeometry(geometry, color, width);
}
