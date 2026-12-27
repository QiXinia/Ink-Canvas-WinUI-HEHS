using System.Numerics;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Latex;
using InkCanvas.Core.Selection;
using InkCanvas.Ink;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;

namespace InkCanvas.Ink.Rendering;

/// <summary>
/// Draws native formula objects from the pure <see cref="FormulaLayout"/> box tree directly into a
/// Win2D drawing session: atoms, fraction bars, radicals, fences and matrix grids are stroked as
/// vectors. The LaTeX source is never converted to a bitmap on this path.
/// </summary>
public sealed class FormulaSceneRenderer : IDisposable
{
    private const float LayoutMaxWidth = 100000f;

    private sealed class Entry
    {
        public FormulaLayout Layout;
        public string Error;
    }

    private readonly Dictionary<string, Entry> _cache = new();
    private bool _disposed;

    public void Draw(CanvasDrawingSession session, IBoardFormulaElement formula, Matrix3x2 view)
    {
        if (session is not null) Draw(new CanvasBoardObjectDrawing(session), formula, view);
    }

    public void Draw<TDrawing>(TDrawing session, IBoardFormulaElement formula, Matrix3x2 view) where TDrawing : IBoardObjectDrawing
    {
        if (_disposed || session is null || formula is null) return;
        var frame = formula.Frame;
        if (frame.Bounds.Width <= 0.5f || frame.Bounds.Height <= 0.5f) return;

        var color = AiRenderColor.Parse(formula.Color);
        // Oversized imports must not allocate a full copy in the cache key on each frame.
        Entry entry = formula.Latex?.Length > LatexToMathML.MaxLatexLength ? null : GetLayout(session.Device, formula);
        var previous = session.Transform;
        try
        {
            if (entry?.Layout is null)
            {
                DrawLatexFallback(session, formula, frame, view, color);
                return;
            }

            FormulaLayout layout = entry.Layout;
            float scale = MathF.Min(frame.Bounds.Width / MathF.Max(1f, layout.Width),
                frame.Bounds.Height / MathF.Max(1f, layout.Height));
            if (!float.IsFinite(scale) || scale <= 0) scale = 1f;
            float offsetX = frame.Bounds.Left + (frame.Bounds.Width - layout.Width * scale) * 0.5f;
            float offsetY = frame.Bounds.Top + (frame.Bounds.Height - layout.Height * scale) * 0.5f;

            session.Transform = Matrix3x2.CreateScale(scale)
                * Matrix3x2.CreateTranslation(offsetX, offsetY)
                * frame.Transform * view;
            DrawLayout(session, layout, color, formula.FontFamily);
        }
        finally
        {
            session.Transform = previous;
        }
    }

    private void DrawLatexFallback<TDrawing>(TDrawing session, IBoardFormulaElement formula,
        SelectionFrame frame, Matrix3x2 view, Windows.UI.Color color) where TDrawing : IBoardObjectDrawing
    {
        using var format = new CanvasTextFormat
        {
            FontFamily = "Consolas",
            FontSize = (float)Math.Clamp(formula.FontSize, 8, 400),
            WordWrapping = CanvasWordWrapping.Wrap,
        };
        string text = FormulaLayout.SourcePreview(formula.Latex).Trim();
        if (text.Length == 0) return;
        using var layout = new CanvasTextLayout(session.Device, text, format,
            (float)MathF.Max(1f, frame.Bounds.Width), (float)MathF.Max(1f, frame.Bounds.Height));

        float scale = MathF.Min(frame.Bounds.Width / MathF.Max(1f, (float)layout.LayoutBounds.Width),
            frame.Bounds.Height / MathF.Max(1f, (float)layout.LayoutBounds.Height));
        if (!float.IsFinite(scale) || scale <= 0) return;
        session.Transform = Matrix3x2.CreateScale(scale)
            * Matrix3x2.CreateTranslation(frame.Bounds.Left, frame.Bounds.Top)
            * frame.Transform * view;
        session.DrawTextLayout(layout, 0, 0, color);
    }

    public static FormulaLayout Measure(CanvasDevice device, string latex, float size, out string error, string fontFamily = null)
        => FormulaLayout.Create(latex, size, out error,
            (text, atomSize) => MeasureText(device, text, atomSize, ResolveFont(fontFamily)));

    public static void DrawLayout(CanvasDrawingSession session, FormulaLayout layout, Windows.UI.Color color, string fontFamily = null)
        => DrawLayout(new CanvasBoardObjectDrawing(session), layout, color, fontFamily);

    private static void DrawLayout<TDrawing>(TDrawing session, FormulaLayout layout, Windows.UI.Color color, string fontFamily)
        where TDrawing : IBoardObjectDrawing
        => DrawBox(session, layout.Root, 0, 0, ResolveFont(fontFamily), color);

    private static string ResolveFont(string fontFamily) => string.IsNullOrWhiteSpace(fontFamily) ? "Cambria Math" : fontFamily;

    private static void DrawBox<TDrawing>(TDrawing session, FormulaBox box, float x, float y,
        string fontFamily, Windows.UI.Color color) where TDrawing : IBoardObjectDrawing
    {
        switch (box)
        {
            case FormulaAtomBox atom:
                DrawAtom(session, atom, x, y, fontFamily, color);
                break;
            case FormulaRowBox row:
            {
                float cursor = x;
                foreach (FormulaBox child in row.Children)
                {
                    DrawBox(session, child, cursor, y + row.Baseline - child.Baseline, fontFamily, color);
                    cursor += child.Width + row.Gap;
                }
                break;
            }
            case FormulaFractionBox fraction:
                DrawBox(session, fraction.Numerator, x + fraction.NumeratorX, y + fraction.NumeratorY, fontFamily, color);
                session.DrawLine(x, y + fraction.BarY, x + fraction.Width, y + fraction.BarY,
                    color, MathF.Max(1f, fraction.BarThickness));
                DrawBox(session, fraction.Denominator, x + fraction.DenominatorX, y + fraction.DenominatorY, fontFamily, color);
                break;
            case FormulaScriptBox script:
                DrawBox(session, script.Basis, x + script.BasisX, y + script.BasisY, fontFamily, color);
                if (script.Superscript is not null)
                    DrawBox(session, script.Superscript, x + script.SuperscriptX, y + script.SuperscriptY, fontFamily, color);
                if (script.Subscript is not null)
                    DrawBox(session, script.Subscript, x + script.SubscriptX, y + script.SubscriptY, fontFamily, color);
                break;
            case FormulaRadicalBox radical:
                DrawRadicalSign(session, radical, x, y, color);
                if (radical.Index is not null)
                    DrawBox(session, radical.Index, x + radical.IndexX, y + radical.IndexY, fontFamily, color);
                DrawBox(session, radical.Radicand, x + radical.RadicandX, y + radical.RadicandY, fontFamily, color);
                break;
            case FormulaFencedBox fenced:
                DrawBox(session, fenced.Content, x + fenced.ContentX, y, fontFamily, color);
                DrawFence(session, fenced.Open, x, y, fenced.OpenWidth, fenced.Height, fenced.FontSize, fontFamily, color);
                DrawFence(session, fenced.Close, x + fenced.Width - fenced.CloseWidth, y, fenced.CloseWidth, fenced.Height, fenced.FontSize, fontFamily, color);
                break;
            case FormulaTableBox table:
                DrawTableGrid(session, table, x, y, color);
                foreach (FormulaTableCell cell in table.Cells)
                    DrawBox(session, cell.Box, x + cell.X, y + cell.Y, fontFamily, color);
                break;
        }
    }

    private static void DrawAtom<TDrawing>(TDrawing session, FormulaAtomBox atom, float x, float y,
        string fontFamily, Windows.UI.Color color) where TDrawing : IBoardObjectDrawing
    {
        if (string.IsNullOrEmpty(atom.Text) || atom.FontSize <= 0) return;
        string family = atom.IsTextFont || ContainsCjk(atom.Text)
            ? InkFontDefaults.TextFontFamily
            : fontFamily;
        using var format = new CanvasTextFormat
        {
            FontFamily = family,
            FontSize = atom.FontSize,
            WordWrapping = CanvasWordWrapping.NoWrap,
        };
        using var layout = new CanvasTextLayout(session.Device, atom.Text, format,
            LayoutMaxWidth, LayoutMaxWidth);
        float width = (float)layout.LayoutBounds.Width;
        session.DrawTextLayout(layout, x + (atom.Width - width) * 0.5f, y, color);
    }

    private static void DrawRadicalSign<TDrawing>(TDrawing session, FormulaRadicalBox radical,
        float x, float y, Windows.UI.Color color) where TDrawing : IBoardObjectDrawing
    {
        float left = x + radical.BarLeft;
        float signWidth = radical.FontSize * 0.66f;
        float foot = y + radical.Height - radical.FontSize * 0.07f;
        float bar = y + radical.BarY;
        float rise = foot - bar;
        using var path = new CanvasPathBuilder(session.Device);
        path.BeginFigure(left - signWidth, bar + rise * 0.60f);
        path.AddLine(left - signWidth * 0.78f, bar + rise * 0.53f);
        path.AddLine(left - signWidth * 0.49f, foot);
        path.AddLine(left, bar);
        path.AddLine(x + radical.BarRight, bar);
        path.EndFigure(CanvasFigureLoop.Open);
        using var geometry = CanvasGeometry.CreatePath(path);
        session.DrawGeometry(geometry, color, radical.BarThickness);
    }

    private static void DrawFence<TDrawing>(TDrawing session, string text, float x, float y,
        float width, float height, float size, string fontFamily, Windows.UI.Color color) where TDrawing : IBoardObjectDrawing
    {
        if (string.IsNullOrEmpty(text) || width <= 0 || height <= 0) return;
        using var format = new CanvasTextFormat
        {
            FontFamily = fontFamily,
            FontSize = size,
            WordWrapping = CanvasWordWrapping.NoWrap,
        };
        using var layout = new CanvasTextLayout(session.Device, text, format, LayoutMaxWidth, LayoutMaxWidth);
        var bounds = layout.DrawBounds;
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        float scaleX = MathF.Min(1, width / (float)bounds.Width);
        float scaleY = height / (float)bounds.Height;
        var previous = session.Transform;
        try
        {
            session.Transform = Matrix3x2.CreateScale(scaleX, scaleY)
                * Matrix3x2.CreateTranslation(x + (width - (float)bounds.Width * scaleX) * 0.5f, y) * previous;
            session.DrawTextLayout(layout, (float)-bounds.X, (float)-bounds.Y, color);
        }
        finally { session.Transform = previous; }
    }

    private static void DrawTableGrid<TDrawing>(TDrawing session, FormulaTableBox table,
        float x, float y, Windows.UI.Color color) where TDrawing : IBoardObjectDrawing
    {
        var gridColor = Windows.UI.Color.FromArgb(70, color.R, color.G, color.B);
        float thickness = MathF.Max(0.75f, table.FontSize * 0.025f);
        for (int column = 1; column < table.ColumnX.Length; column++)
        {
            float lineX = x + table.ColumnX[column] - table.CellGapX * 0.5f;
            session.DrawLine(lineX, y, lineX, y + table.Height, gridColor, thickness);
        }
        for (int row = 1; row < table.RowY.Length; row++)
        {
            float lineY = y + table.RowY[row] - table.CellGapY * 0.5f;
            session.DrawLine(x, lineY, x + table.Width, lineY, gridColor, thickness);
        }
    }

    private Entry GetLayout(CanvasDevice device, IBoardFormulaElement formula)
    {
        string key = CacheKey(formula);
        if (_cache.TryGetValue(key, out Entry cached)) return cached;

        float fontSize = (float)Math.Clamp(
            double.IsFinite(formula.FontSize) && formula.FontSize > 0 ? formula.FontSize : 30, 6, 400);
        var entry = new Entry();
        entry.Layout = Measure(device, formula.Latex, fontSize, out entry.Error, formula.FontFamily);
        _cache[key] = entry;
        return entry;
    }

    private static string CacheKey(IBoardFormulaElement formula)
    {
        double requested = double.IsFinite(formula.FontSize) && formula.FontSize > 0 ? formula.FontSize : 30;
        float fontSize = (float)Math.Clamp(requested, 6, 400);
        string family = string.IsNullOrWhiteSpace(formula.FontFamily) ? "Cambria Math" : formula.FontFamily;
        return $"{family}|{fontSize:R}|{formula.Latex ?? ""}";
    }

    /// <summary>Drop layouts for formulas that are no longer present on the page.</summary>
    public void Retain(IEnumerable<IBoardFormulaElement> formulas)
    {
        if (formulas is null)
        {
            Clear();
            return;
        }
        var present = formulas.Where(f => f.Latex?.Length <= LatexToMathML.MaxLatexLength)
            .Select(CacheKey).ToHashSet(StringComparer.Ordinal);
        foreach (string key in _cache.Keys.Where(key => !present.Contains(key)).ToArray())
            _cache.Remove(key);
    }

    private static FormulaTextMetrics MeasureText(CanvasDevice device, string text, float size, string family)
    {
        string value = string.IsNullOrEmpty(text) ? " " : text;
        string chosen = ContainsCjk(value) ? InkFontDefaults.TextFontFamily : family;
        using var format = new CanvasTextFormat
        {
            FontFamily = chosen,
            FontSize = size,
            WordWrapping = CanvasWordWrapping.NoWrap,
        };
        using var layout = new CanvasTextLayout(device, value, format, LayoutMaxWidth, LayoutMaxWidth);
        var bounds = layout.LayoutBounds;
        CanvasLineMetrics[] lines = layout.LineMetrics;
        float height = MathF.Max((float)bounds.Height, size * 1.2f);
        float baseline = lines.Length > 0 ? lines[0].Baseline : height * 0.8f;
        return new FormulaTextMetrics((float)bounds.Width, height, Math.Clamp(baseline, 0, height));
    }

    private static bool ContainsCjk(string value)
    {
        foreach (char character in value ?? "")
            if (character is >= '\u2E80' and <= '\u9FFF' or >= '\uFF00' and <= '\uFFEF') return true;
        return false;
    }

    public void Clear() => _cache.Clear();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Clear();
    }
}
