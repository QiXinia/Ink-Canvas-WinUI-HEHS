using System.Numerics;
using System.Text.Json;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Selection;
using InkCanvas.Ink;
using InkCanvas.Platform.Windows;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class MobilePageInkSelectionTests
{
    [Fact]
    public void PageInkSelectionAndUndoKeepTheOriginalDrawingOrderAtEveryZoom()
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Shared", "page-ink-selection.json")));
        var data = json.RootElement;
        Assert.Equal(1, data.GetProperty("version").GetInt32());
        foreach (var scenario in data.GetProperty("cases").EnumerateArray())
        foreach (var view in data.GetProperty("views").EnumerateArray())
        {
            string name = $"{scenario.GetProperty("name")} / {view.GetProperty("name")}";
            var matrix = Matrix3x2.CreateScale(view.GetProperty("scale").GetSingle()) *
                Matrix3x2.CreateTranslation(view.GetProperty("left").GetSingle(), view.GetProperty("top").GetSingle());
            using var ink = new InkController
            {
                Tool = InkTool.Select,
                SelectionMode = scenario.TryGetProperty("lasso", out var freehand) && freehand.GetBoolean()
                    ? InkSelectionMode.Lasso : InkSelectionMode.Rectangle,
                RequireFullRegionSelection = false,
                ViewTransform = matrix
            };
            var ids = new Dictionary<InkStroke, string>();
            foreach (var source in data.GetProperty("strokes").EnumerateArray())
            {
                var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 2, TaperKind = TaperKind.None });
                foreach (var p in source.GetProperty("points").EnumerateArray()) stroke.AddPoint(p[0].GetSingle(), p[1].GetSingle());
                stroke.Complete();
                ids.Add(stroke, source.GetProperty("id").GetString());
            }
            ink.Document.AddRange(ids.Keys);
            string[] Order() => ink.Document.Strokes.Select(s => ids[s]).ToArray();
            string[] before = Order();
            var expected = scenario.GetProperty("expect").EnumerateArray().Select(id => id.GetString()).ToArray();
            var path = scenario.GetProperty("path").EnumerateArray().Select(p =>
            {
                var screen = Vector2.Transform(new Vector2(p[0].GetSingle(), p[1].GetSingle()), matrix);
                return new OverlayPointer(7, screen.X, screen.Y, .5f, 4, 4, OverlayPointerKind.Touch, 0);
            }).ToArray();
            ink.OnPointerDown(path[0]);
            foreach (var point in path.Skip(1)) ink.OnPointerMove(point);
            if (scenario.TryGetProperty("cancel", out var cancel) && cancel.GetBoolean()) ink.OnPointerCanceled(path[^1]);
            else ink.OnPointerUp(path[^1]);
            Assert.True(ink.Selection.Select(s => ids[s]).Order().SequenceEqual(expected.Order()), name);
            Assert.Equal(before, Order());
            Assert.Equal(0, ink.History.UndoCount);
            ink.DeleteSelection();
            var after = before.Except(expected).ToArray();
            Assert.Equal(after, Order());
            Assert.Equal(expected.Length == 0 ? 0 : 1, ink.History.UndoCount);
            if (expected.Length == 0) continue;
            ink.Undo();
            Assert.True(Order().SequenceEqual(before), $"{name} undo returned {string.Join(", ", Order())}");
            Assert.Equal(0, ink.History.UndoCount);
            ink.Redo();
            Assert.Equal(after, Order());
            ink.Undo();
            Assert.Equal(before, Order());
        }
    }
}
