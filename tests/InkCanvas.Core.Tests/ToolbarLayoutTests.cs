using System.Numerics;
using System.Text.Json;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Selection;
using InkCanvas.Core.Settings;
using InkCanvas.Ink;
using InkCanvas.Features.Persistence;
using InkCanvas.Platform.Windows;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class ToolbarLayoutTests
{
    [Theory]
    [InlineData(0, 0, 1920, 1080)]
    [InlineData(-1920, 0, 1920, 1080)]
    [InlineData(2560, -900, 640, 480)]
    public void SelectionMenusStayOnMonitorAndAvoidMainBar(float x, float y, float width, float height)
    {
        var work = new Rect(x, y, x + width, y + height);
        var main = new Rect(x + width / 2 - 220, y + height - 90, x + width / 2 + 220, y + height - 30);
        foreach (var point in new[] { work.Center, new Vector2(work.Left, work.Top), new Vector2(work.Right, work.Bottom), main.Center })
        foreach (var size in new[] { new Vector2(274, 58), new Vector2(54, 58), new Vector2(274, 210) })
        {
            var selection = new Rect(point.X - 35, point.Y - 25, point.X + 35, point.Y + 25);
            var result = FloatingToolbarLayout.Place(work, selection, main, size);
            Assert.True(result.Left >= work.Left && result.Right <= work.Right);
            Assert.True(result.Top >= work.Top && result.Bottom <= work.Bottom);
            Assert.False(result.Intersects(main));
        }
    }

    [Fact]
    public void OversizedMenuIsConstrainedToWorkArea()
    {
        var work = new Rect(-800, -400, -500, -200);
        var result = FloatingToolbarLayout.Place(work, new Rect(-700, -300, -650, -250), Rect.Empty, new Vector2(900, 800));
        Assert.Equal(work, result);
    }

    [Fact]
    public void HighlighterWidthSurvivesToolSwitchAndStrokeSave()
    {
        using var controller = new InkController();
        controller.ConfigurePenWidths(3, 60);
        controller.Tool = InkTool.Highlighter;
        var point = new OverlayPointer(1, 100, 100, .5f, 0, 0, OverlayPointerKind.Mouse, 1);
        controller.OnPointerDown(point);
        controller.OnPointerUp(point with { TimeMs = 15 });
        Assert.Equal(60, controller.Document.Strokes.Single().Attributes.BaseWidth);
        controller.Tool = InkTool.Pen;
        Assert.Equal(3, controller.CurrentAttributes.BaseWidth);
        controller.Tool = InkTool.Highlighter;
        Assert.Equal(60, controller.CurrentAttributes.BaseWidth);
        var settings = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(new AppSettings
        {
            Canvas = new CanvasSettings { InkWidth = 3, HighlighterWidth = 60 },
        }));
        Assert.Equal(60, settings.Canvas.HighlighterWidth);
        Assert.Equal(3, settings.Canvas.InkWidth);
    }

    [Fact]
    public void LegacySettingsKeepTheirHighlighterWidth()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>("{\"canvas\":{\"inkWidth\":7}}");
        Assert.Null(settings.Canvas.HighlighterWidth);
        Assert.Equal(7, settings.Canvas.HighlighterWidth ?? settings.Canvas.InkWidth);
    }

    [Fact]
    public void SelectionWidthScalesRenderedSamplesAndRestoresTheirExactPressureProfile()
    {
        using var controller = new InkController();
        var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 4 });
        stroke.RestorePoints([new InkPoint(12, 45, .16f, .73f, 0, true, 5, -7),
            new InkPoint(60, 45, .87f, 6.2f, 22, true, 12, -14)]);
        stroke.Complete();
        var backup = stroke.Clone();
        var initial = stroke.Points.ToArray();
        var beforeBounds = stroke.Bounds;
        var version = stroke.GeometryVersion;
        controller.Document.Add(stroke);
        controller.Tool = InkTool.Select;
        controller.SelectAll();
        controller.ScaleSelectionWidth(1.25f);
        Assert.Equal(initial.Select(p => p.Width * 1.25f), stroke.Points.Select(p => p.Width));
        Assert.Equal(initial, backup.Points);
        Assert.True(stroke.GeometryVersion > version);
        Assert.True(stroke.Bounds.Height > beforeBounds.Height);
        var adjusted = stroke.Points.ToArray();
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".icink");
        try
        {
            InkFileStore.Save(path, controller.Document.Strokes);
            var reopened = Assert.Single(InkFileStore.Load(path));
            Assert.Equal(adjusted, reopened.Points);
        }
        finally { File.Delete(path); }
        controller.CurrentAttributes.BaseWidth = 2;
        controller.RestoreSelectionWidth();
        Assert.Equal(initial.Select(p => p.Width * .5f), stroke.Points.Select(p => p.Width));
        controller.Undo();
        Assert.Equal(adjusted, stroke.Points);
        controller.Undo();
        Assert.Equal(initial, stroke.Points);
        controller.Redo();
        Assert.Equal(adjusted, stroke.Points);
    }

    [Fact]
    public void SelectionWidthKeepsTheInkWashLimitAndIgnoresFilledPaths()
    {
        using var controller = new InkController { InkWashWidth = 32 };
        var brush = new InkStroke(new StrokeAttributes { BaseWidth = 100, TaperKind = TaperKind.InkWash });
        brush.RestorePoints([new InkPoint(5, 10, .5f, 50, 0), new InkPoint(30, 10, .5f, 70, 8)]);
        brush.Complete();
        var fill = new InkStroke(new StrokeAttributes { BaseWidth = 4 })
        {
            ShapeSource = new ShapeSource(Guid.NewGuid(), "drawing", "") { FilledContourLengths = [3] },
        };
        fill.RestorePoints([new InkPoint(2, 5, .5f, 4, 0), new InkPoint(6, 5, .5f, 4, 5), new InkPoint(5, 9, .5f, 4, 7)]);
        fill.Complete();
        controller.Document.Add(brush);
        controller.Document.Add(fill);
        controller.Tool = InkTool.Select;
        controller.SelectAll();
        controller.ScaleSelectionWidth(2);
        Assert.Equal(120, brush.Attributes.BaseWidth);
        Assert.Equal(60, brush.Points[0].Width, 4);
        Assert.Equal(4, fill.Attributes.BaseWidth);
        controller.RestoreSelectionWidth();
        Assert.Equal(32, brush.Attributes.BaseWidth);
        Assert.Equal(16, brush.Points[0].Width, 4);
        Assert.Equal(4, fill.Points[0].Width);
    }

    [Fact]
    public void SelectionStyleChangesAreUndoable()
    {
        using var controller = new InkController();
        var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 4 });
        stroke.AddPoint(100, 100); stroke.AddPoint(150, 150); stroke.Complete();
        controller.Document.Add(stroke);
        controller.Tool = InkTool.Select;
        controller.SelectAll();
        var before = stroke.Attributes.Color;
        var red = InkColor.Opaque(220, 38, 38);
        controller.RecolorSelection(red);
        controller.ScaleSelectionWidth(1.25f);
        Assert.Equal(5, stroke.Attributes.BaseWidth);
        controller.Undo();
        Assert.Equal(4, stroke.Attributes.BaseWidth);
        Assert.Equal(red, stroke.Attributes.Color);
        controller.Undo();
        Assert.Equal(before, stroke.Attributes.Color);
        controller.Redo();
        Assert.Equal(red, stroke.Attributes.Color);
    }
}
