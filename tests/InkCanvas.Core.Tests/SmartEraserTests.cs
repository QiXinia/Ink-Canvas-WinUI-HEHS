using System.Numerics;
using InkCanvas.Core.Ink;
using InkCanvas.Ink;
using InkCanvas.Platform.Windows;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class SmartEraserTests
{
    [Theory]
    [InlineData(OverlayPointerKind.Mouse)]
    [InlineData(OverlayPointerKind.Pen)]
    [InlineData(OverlayPointerKind.Touch)]
    public void SmartSweepProtectsAdjacentInkAndCanBeUndoneInOneStep(OverlayPointerKind kind)
    {
        using var controller = CreateController();
        var target = Line(100);
        var adjacent = Line(114);
        controller.Document.AddRange([target, adjacent]);
        var down = Sample(80, 100, kind);
        controller.OnPointerDown(down);
        Assert.InRange(controller.EraserPreviewRadius, 5, 12);
        controller.OnPointerMove(down with { X = 140, TimeMs = 101 });
        controller.OnPointerUp(down with { X = 230, TimeMs = 200 });

        Assert.Contains(adjacent, controller.Document.Strokes);
        var fragments = controller.Document.Strokes.Where(stroke => stroke != adjacent).ToArray();
        Assert.Equal(2, fragments.Length);
        Assert.True(fragments[0].Points[^1].X < 80 && fragments[1].Points[0].X > 230);
        Assert.Equal(1, controller.History.UndoCount);
        controller.Undo();
        Assert.Equal(new[] { target, adjacent }, controller.Document.Strokes);
        controller.Redo();
        Assert.Equal(new[] { fragments[0], fragments[1], adjacent }, controller.Document.Strokes);
    }

    [Fact]
    public void FastSweepInIndexedDocumentProtectsDenseNeighborAndPreservesHistory()
    {
        using var controller = CreateController();
        var target = DenseLine(100);
        var adjacent = DenseLine(114);
        var distant = Enumerable.Range(0, 512).Select(index => Line(300 + 8 * index)).ToArray();
        controller.Document.AddRange(distant);
        controller.Document.AddRange([target, adjacent]);
        var down = Sample(180, 100, OverlayPointerKind.Touch);
        controller.OnPointerDown(down);
        controller.OnPointerMove(down with { X = 620, TimeMs = 115 });
        controller.OnPointerUp(down with { X = 760, TimeMs = 130 });

        Assert.Same(adjacent, controller.Document.Strokes[^1]);
        Assert.Equal(distant.Length + 3, controller.Document.Count);
        Assert.True(controller.Document.Strokes[^3].Points[^1].X < 180);
        Assert.True(controller.Document.Strokes[^2].Points[0].X > 760);
        Assert.Equal(1, controller.History.UndoCount);
        controller.Undo();
        Assert.Equal(distant.Concat([target, adjacent]), controller.Document.Strokes);

        static InkStroke DenseLine(float y)
        {
            var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 4, TaperKind = TaperKind.None });
            for (int x = 20; x <= 900; x++) stroke.AddPoint(x, y);
            stroke.Complete();
            return stroke;
        }
    }

    [Fact]
    public void NearbyObjectsInOtherLayersDoNotNarrowOrErase()
    {
        using var controller = CreateController();
        var target = Line(100);
        var otherLayer = Line(112);
        otherLayer.InkLayerIndex = 1;
        controller.Document.AddRange([target, otherLayer]);
        controller.ViewTransform = Matrix3x2.CreateScale(2);
        var pointer = Sample(300, 200, OverlayPointerKind.Pen);
        controller.OnPointerHover(pointer);
        Assert.Equal(50, controller.EraserPreviewRadius);
        controller.OnPointerDown(pointer);
        Assert.Equal(50, controller.EraserPreviewRadius);
        controller.OnPointerUp(pointer);
        Assert.Contains(otherLayer, controller.Document.Strokes);
        Assert.Equal(2, controller.Document.Strokes.Count(stroke => stroke != otherLayer));
    }

    [Fact]
    public void ShapeMembersCountAsOneObjectAndMissDoesNotCreateHistory()
    {
        using var controller = CreateController();
        var top = Line(100);
        var bottom = Line(116);
        top.ShapeSource = bottom.ShapeSource = new ShapeSource(Guid.NewGuid(), "polygon", "outline");
        controller.Document.AddRange([top, bottom]);
        controller.OnPointerHover(Sample(150, 100, OverlayPointerKind.Mouse));
        Assert.Equal(50, controller.EraserPreviewRadius);
        var outside = Sample(150, 250, OverlayPointerKind.Touch);
        controller.OnPointerDown(outside);
        controller.OnPointerMove(outside with { X = 375 });
        controller.OnPointerUp(outside with { X = 395 });
        Assert.Equal(new[] { top, bottom }, controller.Document.Strokes);
        Assert.False(controller.History.CanUndo);
    }

    private static InkController CreateController() => new() { Tool = InkTool.Eraser, EraserMode = InkEraserMode.Smart, EraserRadius = 50 };

    private static OverlayPointer Sample(float x, float y, OverlayPointerKind kind) => new(1, x, y, .5f, 8, 8, kind, 100);

    private static InkStroke Line(float y)
    {
        var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 4 });
        stroke.AddPoint(10, y);
        stroke.AddPoint(350, y);
        stroke.Complete();
        return stroke;
    }
}
