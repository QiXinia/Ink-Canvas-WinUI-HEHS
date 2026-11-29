using System.Numerics;
using InkCanvas.Core.Shapes;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;

namespace InkCanvas.Ink.Rendering;

public sealed partial class InkSceneRenderer
{
    private static void DrawShapeMeasurements(CanvasDrawingSession session, Matrix3x2 view, float scale,
        ShapeDefinition definition, IReadOnlyList<Vector2> controls, Windows.UI.Color accent, Windows.UI.Color paper)
    {
        if (controls.Count < 2) return;
        using var format = new CanvasTextFormat { FontSize = 12 * scale, WordWrapping = CanvasWordWrapping.NoWrap };
        if (TeachingDiagrams.Contains(definition.Kind))
        {
            for (int i = 0; i < controls.Count; i++)
            {
                string name = TeachingDiagrams.ControlLabel(definition.Kind, i);
                if (name.Length > 0) Label(controls[i], name);
            }
            return;
        }
        if (definition.Vertices.Length >= 6)
        {
            var center = Vector2.Zero;
            double perimeter = 0, area = 0;
            float first = Vector2.Distance(controls[0], controls[1]);
            for (int i = 0; i < controls.Count; i++)
            {
                var a = controls[i]; var b = controls[(i + 1) % controls.Count];
                var localA = a - controls[0]; var localB = b - controls[0];
                area += (double)localA.X * localB.Y - (double)localA.Y * localB.X;
                center += a;
                float length = Vector2.Distance(a, b);
                perimeter += length;
                if (controls.Count <= 8 && Vector2.Distance(Vector2.Transform(a, view), Vector2.Transform(b, view)) > 58 * scale)
                    Label((a + b) / 2, first > 0 && i > 0 ? $"{length:0.#} · {length / first:0.##}∶1" : $"{length:0.#}");
            }
            Label(center / controls.Count, $"周长 {perimeter:0.#}  面积 {Math.Abs(area) / 2:0.#}", offsetY: 18);
            return;
        }
        var a0 = controls[0]; var b0 = controls[1];
        if (definition.Kind == ShapeKind.NumberLine && controls.Count >= 4)
        {
            float zero = definition.Parameters.Length > 4 ? definition.Parameters[4] : .5f;
            float spacing = definition.Parameters.Length > 5 ? definition.Parameters[5] : 24;
            Label(controls[2], "0");
            Label(controls[3], $"刻度 {spacing:0.#}");
            if (definition.NumberLine is { ShowInterval: true } options && controls.Count >= 6)
            {
                float length = new Vector2(definition.Parameters[2] - definition.Parameters[0],
                    definition.Parameters[3] - definition.Parameters[1]).Length();
                float a = definition.Parameters.Length > 6 ? definition.Parameters[6] : .22f;
                float b = definition.Parameters.Length > 7 ? definition.Parameters[7] : .75f;
                float unit = (options.Reversed ? -1 : 1) * length / spacing;
                Label(controls[4], $"{(options.StartClosed ? "[" : "(")}{(a - zero) * unit:0.##}");
                Label(controls[5], $"{(b - zero) * unit:0.##}{(options.EndClosed ? "]" : ")")}");
            }
        }
        else if (definition.Kind is ShapeKind.Line or ShapeKind.DashedLine or ShapeKind.DotLine or ShapeKind.Arrow)
            Label((a0 + b0) / 2, $"长度 {Vector2.Distance(a0, b0):0.#}");
        else if (definition.Kind is ShapeKind.CircularArc or ShapeKind.CircularSegment or ShapeKind.Sector)
        {
            float angle = definition.Kind == ShapeKind.Sector
                ? definition.Parameters.Length > 4 ? definition.Parameters[4] : MathF.PI / 2
                : MathF.Atan2(definition.Parameters[3] - definition.Parameters[1], definition.Parameters[2] - definition.Parameters[0]);
            Label(a0, $"半径 {Vector2.Distance(a0, b0):0.#} · {MathF.Abs(angle) * 180 / MathF.PI:0.#}°");
        }
        else if (definition.Kind is ShapeKind.Circle or ShapeKind.CircleFromCenter or ShapeKind.DashedCircle or ShapeKind.DashedCircleFromCenter)
        {
            bool centered = definition.Kind is ShapeKind.CircleFromCenter or ShapeKind.DashedCircleFromCenter;
            float radius = Vector2.Distance(a0, b0) / (centered ? 1 : 2);
            Label(centered ? a0 : (a0 + b0) / 2, $"半径 {radius:0.#} · 周长 {MathF.Tau * radius:0.#} · 面积 {MathF.PI * radius * radius:0.#}");
        }

        void Label(Vector2 anchor, string text, float offsetY = -18)
        {
            var point = Vector2.Transform(anchor, view) + new Vector2(8, offsetY) * scale;
            using var layout = new CanvasTextLayout(session, text, format, 0, 0);
            var bounds = layout.LayoutBounds;
            session.FillRoundedRectangle(point.X - 3 * scale, point.Y - scale, (float)bounds.Width + 6 * scale,
                (float)bounds.Height + 2 * scale, 3 * scale, 3 * scale, paper);
            session.DrawTextLayout(layout, point, accent);
        }
    }
}
