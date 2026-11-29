using System.Numerics;
using System.Text;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Windows.Foundation;
using Windows.UI;

namespace InkCanvas.Modules.AiAssistant.Mermaid;

internal enum Shape { Box, Round, Pill, Circle, Ellipse, Actor, Diamond, Hexagon, Slant, Cylinder, Note, DoubleCircle, Point }
internal enum Tip { None, Arrow, Open, Hollow, Diamond, HollowDiamond, Circle, Cross, One, OptionalOne, Many, OptionalMany, HalfTop, HalfBottom, StickTop, StickBottom }
internal enum LineStyle { Solid, Dashed, Thick }

internal readonly record struct Mark(int Index = -1, uint? Custom = null, byte Opacity = 255)
{
    public static Mark Surface => new(-2);
    public static Mark Text => new(-1);
    public static Mark Muted => new(-3);
    public static Mark Outline => new(-4);
    public static Mark Grid => new(-5);
    public static Mark Tint(int index) => new(8 + index % 8);
    public static Mark Accent(int index) => new(index % 8);
}

internal abstract record DiagramPart;
internal sealed record ShapePart(Rect Area, Shape Shape, Mark Fill, Mark Stroke) : DiagramPart;
internal readonly record struct TextRun(int Start, int Length, bool Bold, bool Italic);
internal sealed record LabelPart(Rect Area, string Text, float Size, Mark Ink, bool Bold, bool Left, TextRun[] Runs) : DiagramPart;
internal sealed record PathPart(Vector2[] Points, Mark Ink, Tip Start, Tip End, LineStyle Style, bool Closed = false, Mark? Fill = null,
    float? StrokeWidth = null, float[] Dashes = null, float DashSpeed = 0, int Step = 0) : DiagramPart;

internal sealed class MermaidScene
{
    private readonly List<DiagramPart> _parts = [];
    private Rect[] _bounds;
    public IReadOnlyList<DiagramPart> Parts => _parts;
    public DiagramSettings Settings { get; init; } = new();
    public string Name { get; set; }
    public string Description { get; set; }
    public float Width { get; private set; }
    public float Height { get; private set; }
    public float Header => string.IsNullOrWhiteSpace(Name) ? 18 : 53;
    public bool HasMotion { get; private set; }
    public int[] Steps { get; private set; } = [];

    public void Append(MermaidScene scene) => _parts.AddRange(scene._parts);

    public MermaidScene Finish(float width, float height)
    {
        if (!float.IsFinite(width) || !float.IsFinite(height) || width is < 1 or > 32000 || height is < 1 or > 32000 || _parts.Count == 0 || _parts.Count > 4800)
            throw new FormatException("图表尺寸或元素数量超出预览范围。");
        Width = Math.Max(160, width);
        Height = Math.Max(95, height);
        if (!string.IsNullOrWhiteSpace(Name)) Text(new(14, 10, Width - 28, 31), Name, 19, bold: true);
        _bounds = _parts.Select(Bounds).ToArray();
        var paths = _parts.OfType<PathPart>();
        Steps = paths.Where(path => path.Step > 0).Select(path => path.Step).Distinct().Order().ToArray();
        HasMotion = Steps.Length > 0 || paths.Any(path => path.DashSpeed > 0);
        return this;
    }

    public bool Intersects(int index, Rect area)
    {
        var rect = _bounds[index];
        return rect.Left < area.Right && rect.Right > area.Left && rect.Top < area.Bottom && rect.Bottom > area.Top;
    }

    private static Rect Bounds(DiagramPart part)
    {
        if (part is ShapePart shape) return new(shape.Area.X - 2, shape.Area.Y - 2, shape.Area.Width + 4, shape.Area.Height + 4);
        if (part is LabelPart label) return label.Area;
        var path = (PathPart)part;
        var min = path.Points[0]; var max = min;
        foreach (var point in path.Points.AsSpan(1)) { min = Vector2.Min(min, point); max = Vector2.Max(max, point); }
        return new(min.X - 20, min.Y - 20, max.X - min.X + 40, max.Y - min.Y + 40);
    }

    public void Box(Rect area, Shape shape = Shape.Box, Mark? fill = null, Mark? stroke = null) =>
        _parts.Add(new ShapePart(area, shape, fill ?? Mark.Tint(0), stroke ?? Mark.Outline));

    public void Text(Rect area, string text, float size = 14, Mark? ink = null, bool bold = false, bool left = false)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var (plain, runs) = DiagramText.Runs(text);
        if (plain.Length > 0) _parts.Add(new LabelPart(area, plain, size, ink ?? Mark.Text, bold, left, runs));
    }

    public void Path(Vector2[] points, Mark? ink = null, Tip start = Tip.None, Tip end = Tip.None, LineStyle style = LineStyle.Solid,
        bool closed = false, Mark? fill = null, float? strokeWidth = null, float[] dashes = null, float dashSpeed = 0, int step = 0)
    {
        if (points.Length > 1) _parts.Add(new PathPart(points, ink ?? Mark.Muted, start, end, style, closed, fill, strokeWidth, dashes, dashSpeed, step));
    }

    public void Line(float x, float y, float toX, float toY, Mark? ink = null, LineStyle style = LineStyle.Solid, Tip end = Tip.None) =>
        Path([new(x, y), new(toX, toY)], ink, style: style, end: end);
}

internal static class MermaidPainter
{
    private static readonly uint[] Light = [0x3867B0, 0x13796E, 0x8752AA, 0xA4651F, 0xAE4A64, 0x436AA5, 0x497641, 0x785E4F];
    private static readonly uint[] Dark = [0x8BB8FF, 0x56C8B5, 0xC69EED, 0xE7B166, 0xF29AAE, 0xA4B7FF, 0x96CC8F, 0xD4AF95];

    internal static Color ColorOf(Mark mark, bool dark, DiagramSettings settings = null)
    {
        var theme = settings?.Get("theme")?.ToLowerInvariant();
        if (theme == "dark") dark = true;
        if (theme == "forest" && mark.Index is 0 or 8 && mark.Custom is null) mark = mark with { Custom = mark.Index == 8
            ? dark ? 0x253B33u : 0xE0F1E4u : dark ? 0x86D4A4u : 0x387D52u };
        string key = mark.Index switch
        {
            -2 => "background", -1 => "primaryTextColor", -3 => "lineColor", -4 => "primaryBorderColor", 8 => "primaryColor", _ => null,
        };
        if (mark.Custom is null && key is not null && MermaidParser.StyleColor(settings?.Get("themeVariables." + key)) is { } specified)
            mark = specified with { Opacity = (byte)(specified.Opacity * mark.Opacity / 255) };
        uint value = mark.Custom ?? (mark.Index switch
        {
            -5 => dark ? 0x414852u : 0xE3E8EFu,
            -4 => dark ? 0x626F82u : 0xA8B7CBu,
            -3 => dark ? 0xBDC7D5u : 0x536174u,
            -2 => dark ? 0x1B2029u : 0xFFFFFFu,
            -1 => dark ? 0xF2F5FAu : 0x172639u,
            _ => (dark ? Dark : Light)[mark.Index % 8],
        });
        if (mark.Index >= 8 && mark.Custom is null)
        {
            uint background = dark ? 0x242936u : 0xFFFFFFu;
            uint Blend(int shift) => (((value >> shift & 255) * 2 + (background >> shift & 255) * 8) / 10) << shift;
            value = Blend(16) | Blend(8) | Blend(0);
        }
        return Color.FromArgb(mark.Opacity, (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    internal static void Draw(CanvasDrawingSession draw, MermaidScene scene, bool dark, float scale, Rect? region = null, double? seconds = null)
    {
        draw.Transform = Matrix3x2.CreateScale(scale);
        Rect? clip = region is { } area ? new(area.X / scale, area.Y / scale, area.Width / scale, area.Height / scale) : null;
        using var dashes = new CanvasStrokeStyle { DashStyle = CanvasDashStyle.Dash };
        var formats = new Dictionary<(float, bool, bool), CanvasTextFormat>();
        double phase = (seconds ?? 0) / 1.35;
        int activeStep = seconds.HasValue && scene.Steps.Length > 0 ? scene.Steps[(int)(phase % scene.Steps.Length)] : 0;
        try
        {
            for (int index = 0; index < scene.Parts.Count; index++)
            {
                if (clip is { } visible && !scene.Intersects(index, visible)) continue;
                switch (scene.Parts[index])
                {
                    case ShapePart shape: DrawShape(draw, shape, dark, scene.Settings); break;
                    case PathPart path:
                        DrawPath(draw, path, dark, scene.Settings, dashes, seconds ?? 0, activeStep, (float)(phase % 1));
                        break;
                    case LabelPart label:
                        var key = (label.Size, label.Bold, label.Left);
                        if (!formats.TryGetValue(key, out var format))
                        {
                            format = new()
                            {
                                FontFamily = "Segoe UI", FontSize = label.Size,
                                FontWeight = label.Bold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                                HorizontalAlignment = label.Left ? CanvasHorizontalAlignment.Left : CanvasHorizontalAlignment.Center,
                                VerticalAlignment = CanvasVerticalAlignment.Center, WordWrapping = CanvasWordWrapping.EmergencyBreak,
                            };
                            formats.Add(key, format);
                        }
                        var color = ColorOf(label.Ink, dark, scene.Settings);
                        if (label.Runs.Length == 0) draw.DrawText(label.Text, label.Area, color, format);
                        else
                        {
                            using var layout = new CanvasTextLayout(draw, label.Text, format, (float)label.Area.Width, (float)label.Area.Height);
                            foreach (var run in label.Runs)
                            {
                                if (run.Bold) layout.SetFontWeight(run.Start, run.Length, Microsoft.UI.Text.FontWeights.Bold);
                                if (run.Italic) layout.SetFontStyle(run.Start, run.Length, Windows.UI.Text.FontStyle.Italic);
                            }
                            draw.DrawTextLayout(layout, (float)label.Area.X, (float)label.Area.Y, color);
                        }
                        break;
                }
            }
        }
        finally { foreach (var format in formats.Values) format.Dispose(); }
    }

    private static void DrawShape(CanvasDrawingSession draw, ShapePart item, bool dark, DiagramSettings settings)
    {
        var area = item.Area;
        float x = (float)area.X, y = (float)area.Y, w = (float)area.Width, h = (float)area.Height;
        float half = w / 2, mid = h / 2;
        var fill = ColorOf(item.Fill, dark, settings);
        var stroke = ColorOf(item.Stroke, dark, settings);
        switch (item.Shape)
        {
            case Shape.Circle or Shape.Ellipse or Shape.DoubleCircle or Shape.Point:
                draw.FillEllipse(x + half, y + mid, half, mid, fill);
                draw.DrawEllipse(x + half, y + mid, half, mid, stroke, 1.3f);
                if (item.Shape == Shape.DoubleCircle) draw.DrawEllipse(x + half, y + mid, half - 4, mid - 4, stroke, 1.2f);
                return;
            case Shape.Actor:
                float center = x + half;
                float scale = Math.Min(h / 56, w / 26);
                draw.DrawCircle(center, y + 11 * scale, 7 * scale, fill, 1.6f);
                draw.DrawLine(center, y + 18 * scale, center, y + 42 * scale, fill, 1.6f);
                draw.DrawLine(center - 12 * scale, y + 27 * scale, center + 12 * scale, y + 27 * scale, fill, 1.6f);
                draw.DrawLine(center, y + 42 * scale, center - 10 * scale, y + 54 * scale, fill, 1.6f);
                draw.DrawLine(center, y + 42 * scale, center + 10 * scale, y + 54 * scale, fill, 1.6f);
                return;
            case Shape.Diamond:
                Polygon([new(x + half, y), new(x + w, y + mid), new(x + half, y + h), new(x, y + mid)]); return;
            case Shape.Hexagon:
                Polygon([new(x + 14, y), new(x + w - 14, y), new(x + w, y + mid), new(x + w - 14, y + h), new(x + 14, y + h), new(x, y + mid)]); return;
            case Shape.Slant:
                Polygon([new(x + 14, y), new(x + w, y), new(x + w - 14, y + h), new(x, y + h)]); return;
            case Shape.Note:
                Polygon([new(x, y), new(x + w - 12, y), new(x + w, y + 12), new(x + w, y + h), new(x, y + h)]);
                draw.DrawLine(x + w - 12, y, x + w - 12, y + 12, stroke);
                draw.DrawLine(x + w - 12, y + 12, x + w, y + 12, stroke);
                return;
        }
        float radius = item.Shape switch { Shape.Pill => Math.Min(half, mid), Shape.Round or Shape.Cylinder => 8, _ => 1 };
        draw.FillRoundedRectangle(area, radius, radius, fill);
        draw.DrawRoundedRectangle(area, radius, radius, stroke, 1.3f);
        if (item.Shape == Shape.Cylinder) draw.DrawEllipse(x + half, y + 8, half, 8, stroke, 1.2f);

        void Polygon(Vector2[] points)
        {
            using var geometry = CanvasGeometry.CreatePolygon(draw, points);
            draw.FillGeometry(geometry, fill);
            draw.DrawGeometry(geometry, stroke, 1.3f);
        }
    }

    private static void DrawPath(CanvasDrawingSession draw, PathPart path, bool dark, DiagramSettings settings, CanvasStrokeStyle dashes,
        double seconds, int activeStep, float progress)
    {
        var color = ColorOf(path.Ink, dark, settings);
        var points = path.Points;
        float width = path.StrokeWidth ?? (path.Style == LineStyle.Thick ? 3 : 1.5f);
        using var builder = new CanvasPathBuilder(draw);
        builder.BeginFigure(points[0]);
        foreach (var point in points.AsSpan(1)) builder.AddLine(point);
        builder.EndFigure(path.Closed ? CanvasFigureLoop.Closed : CanvasFigureLoop.Open);
        using var geometry = CanvasGeometry.CreatePath(builder);
        if (path.Fill is { } fill) draw.FillGeometry(geometry, ColorOf(fill, dark, settings));
        float[] dash = path.Dashes ?? (path.DashSpeed > 0 ? [8, 5] : null);
        using var pattern = dash is { Length: > 0 } ? new CanvasStrokeStyle
        {
            CustomDashStyle = dash.Select(length => length / width).ToArray(),
            DashOffset = -(float)(seconds * path.DashSpeed % (2 * dash.Sum())) / width,
        } : null;
        bool highlight = activeStep > 0 && path.Step == activeStep;
        draw.DrawGeometry(geometry, color, highlight ? width + 1.5f : width, pattern ?? (path.Style == LineStyle.Dashed ? dashes : null));
        var paper = ColorOf(Mark.Surface, dark, settings);
        DrawTip(draw, points[1], points[0], path.Start, color, paper);
        DrawTip(draw, points[^2], points[^1], path.End, color, paper);
        if (highlight)
        {
            float length = 0;
            for (int i = 1; i < points.Length; i++) length += Vector2.Distance(points[i - 1], points[i]);
            float remaining = length * progress;
            for (int i = 1; i < points.Length; i++)
            {
                float segment = Vector2.Distance(points[i - 1], points[i]);
                if (segment > 0 && remaining <= segment)
                {
                    draw.FillCircle(Vector2.Lerp(points[i - 1], points[i], remaining / segment), 4.5f, color);
                    break;
                }
                remaining -= segment;
            }
        }
    }

    private static void DrawTip(CanvasDrawingSession draw, Vector2 from, Vector2 to, Tip tip, Color color, Color paper)
    {
        if (tip == Tip.None || Vector2.DistanceSquared(from, to) < .01f) return;
        Vector2 along = Vector2.Normalize(to - from), across = new(-along.Y, along.X);
        Vector2 back = to - along * 10, left = back + across * 4.5f, right = back - across * 4.5f;
        switch (tip)
        {
            case Tip.One or Tip.OptionalOne or Tip.Many or Tip.OptionalMany:
                if (tip is Tip.Many or Tip.OptionalMany)
                {
                    draw.DrawLine(to + across * 6, back, color, 1.5f);
                    draw.DrawLine(to - across * 6, back, color, 1.5f);
                }
                else draw.DrawLine(to - along * 3 + across * 5, to - along * 3 - across * 5, color, 1.5f);
                if (tip is Tip.OptionalOne or Tip.OptionalMany)
                {
                    var center = to - along * 15;
                    draw.FillCircle(center, 4, paper); draw.DrawCircle(center, 4, color, 1.5f);
                }
                else draw.DrawLine(back + across * 5, back - across * 5, color, 1.5f);
                return;
            case Tip.Open:
                draw.DrawLine(left, to, color, 1.5f); draw.DrawLine(to, right, color, 1.5f); return;
            case Tip.StickTop or Tip.StickBottom:
                draw.DrawLine(TipSide(tip == Tip.StickTop), to, color, 1.5f); return;
            case Tip.Circle:
                draw.FillCircle(to - along * 4, 3.5f, paper); draw.DrawCircle(to - along * 4, 3.5f, color, 1.5f); return;
            case Tip.Cross:
                draw.DrawLine(left, to - across * 4, color, 1.5f); draw.DrawLine(right, to + across * 4, color, 1.5f); return;
        }
        Vector2[] edge = tip switch
        {
            Tip.Diamond or Tip.HollowDiamond => [to, left, to - along * 19, right],
            Tip.HalfTop or Tip.HalfBottom => [to, TipSide(tip == Tip.HalfTop), back],
            _ => [to, left, right],
        };
        using var geometry = CanvasGeometry.CreatePolygon(draw, edge);
        draw.FillGeometry(geometry, tip is Tip.Hollow or Tip.HollowDiamond ? paper : color);
        draw.DrawGeometry(geometry, color, 1.3f);

        Vector2 TipSide(bool top) => top == (along.X >= 0) ? right : left;
    }
}

internal static class DiagramText
{
    private const char BoldOn = '\uE100', BoldOff = '\uE101', ItalicOn = '\uE102', ItalicOff = '\uE103';

    public static string Markdown(string text)
    {
        text = string.Concat(text.Where(ch => ch is < BoldOn or > ItalicOff));
        if (text.Length < 2 || text[0] != '\u0060' || text[^1] != '\u0060') return text;
        var output = new StringBuilder();
        var source = Markdig.Markdown.Parse(text[1..^1]);
        foreach (var leaf in source.Descendants<LeafBlock>())
        {
            if (leaf.Inline is null) continue;
            if (output.Length > 0) output.Append('\n');
            Visit(leaf.Inline);
        }
        return output.Length == 0 ? text[1..^1] : output.ToString();

        void Visit(Inline inline)
        {
            switch (inline)
            {
                case LiteralInline literal: output.Append(literal.Content.ToString()); break;
                case CodeInline code: output.Append(code.Content); break;
                case LineBreakInline: output.Append('\n'); break;
                case HtmlInline html: output.Append(html.Tag); break;
                case EmphasisInline emphasis:
                    bool bold = emphasis.DelimiterCount == 2;
                    output.Append(bold ? BoldOn : ItalicOn);
                    foreach (var child in emphasis) Visit(child);
                    output.Append(bold ? BoldOff : ItalicOff);
                    break;
                case ContainerInline container:
                    foreach (var child in container) Visit(child);
                    break;
            }
        }
    }

    public static (string Text, TextRun[] Runs) Runs(string text)
    {
        if (!text.Any(ch => ch is >= BoldOn and <= ItalicOff)) return (text, []);
        var output = new StringBuilder();
        var runs = new List<TextRun>();
        int bold = 0, italic = 0, start = 0;
        foreach (char ch in text)
        {
            if (ch is < BoldOn or > ItalicOff) { output.Append(ch); continue; }
            Finish();
            switch (ch)
            {
                case BoldOn: bold++; break;
                case BoldOff: bold--; break;
                case ItalicOn: italic++; break;
                case ItalicOff: italic--; break;
            }
        }
        Finish();
        return (output.ToString(), runs.ToArray());

        void Finish()
        {
            if ((bold > 0 || italic > 0) && output.Length > start) runs.Add(new(start, output.Length - start, bold > 0, italic > 0));
            start = output.Length;
        }
    }

    public static float Width(string text, float size = 14)
    {
        float max = 0, line = 0;
        foreach (var ch in text.EnumerateRunes())
        {
            if (ch.Value == '\n') { max = Math.Max(max, line); line = 0; }
            else line += Units(ch) * size;
        }
        return Math.Max(max, line);
    }

    public static string Wrap(string text, float width, float size = 14)
    {
        var result = new StringBuilder(text.Length);
        float line = 0;
        foreach (var ch in text.EnumerateRunes())
        {
            if (ch.Value == '\n') { result.Append('\n'); line = 0; continue; }
            float next = Units(ch) * size;
            if (line > 0 && line + next > width + .1f)
            {
                result.Append('\n'); line = 0;
                if (ch.Value == ' ') continue;
            }
            result.Append(ch.ToString()); line += next;
        }
        return result.ToString();
    }

    private static float Units(Rune ch) => ch.Value switch
    {
        >= BoldOn and <= ItalicOff => 0,
        ' ' => .34f,
        'i' or 'l' or '.' or ',' or '\u0027' or '!' => .37f,
        'W' or 'M' or '@' => .95f,
        >= 0x2E80 => 1.08f,
        _ => .66f,
    };

    public static float Height(string text, float size = 14) => (1 + text.Count(ch => ch == '\n')) * (size + 6);
}
