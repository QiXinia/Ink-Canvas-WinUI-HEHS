using System.Text.Json;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Selection;
using InkCanvas.Ink;
using InkCanvas.Platform.Windows;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class MobileSelectionInteractionTests
{
    private static bool Flag(JsonElement obj, string key) => obj.TryGetProperty(key, out var flag) && flag.GetBoolean();

    [Fact]
    public void DesktopAndTabletsAgreeOnOverlapAndKeyboardSelection()
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Shared", "selection-interactions.json")));
        Assert.Equal(1, json.RootElement.GetProperty("version").GetInt32());
        var covered = new HashSet<(bool lasso, bool keyboard)>();
        foreach (var scenario in json.RootElement.GetProperty("cases").EnumerateArray())
        {
            var steps = scenario.GetProperty("steps").EnumerateArray().ToArray();
            // The latched multi-select switch is specific to touch UI. The other paths use the same desktop modifiers.
            if (steps.Any(s => s.TryGetProperty("multi", out _))) continue;
            bool lasso = Flag(scenario, "lasso");
            covered.Add((lasso, steps.Any(s => Flag(s, "shift") || Flag(s, "control"))));
            using var controller = new InkController
            {
                Tool = InkTool.Select,
                SelectionMode = lasso ? InkSelectionMode.Lasso : InkSelectionMode.Rectangle,
                RequireFullRegionSelection = false
            };
            var ids = new Dictionary<InkStroke, string>();
            var groups = new Dictionary<string, Guid>();
            foreach (var item in json.RootElement.GetProperty("strokes").EnumerateArray())
            {
                var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 2, TaperKind = TaperKind.None });
                if (item.TryGetProperty("group", out var group))
                {
                    string key = group.GetString();
                    if (!groups.TryGetValue(key, out var id)) groups[key] = id = Guid.NewGuid();
                    stroke.ShapeSource = new ShapeSource(id, "synthetic", "{}");
                }
                if (item.TryGetProperty("layer", out var layer)) stroke.InkLayerIndex = layer.GetInt32();
                foreach (var pair in item.GetProperty("points").EnumerateArray()) stroke.AddPoint(pair[0].GetSingle(), pair[1].GetSingle());
                stroke.Complete();
                ids.Add(stroke, item.GetProperty("id").GetString());
            }
            controller.Document.AddRange(ids.Keys.ToArray());
            foreach (var step in steps)
            {
                var path = step.GetProperty("path").EnumerateArray().Select(point =>
                    new OverlayPointer(14, point[0].GetSingle(), point[1].GetSingle(), .5f, 4, 4, OverlayPointerKind.Touch, 0,
                        Shift: Flag(step, "shift"), Control: Flag(step, "control"))).ToArray();
                controller.OnPointerDown(path[0]);
                foreach (var point in path.Skip(1)) controller.OnPointerMove(point);
                if (Flag(step, "cancel")) controller.OnPointerCanceled(path[^1]);
                else controller.OnPointerUp(path[^1]);
                var expected = step.GetProperty("expect").EnumerateArray().Select(id => id.GetString()).Order().ToArray();
                var actual = controller.Selection.Select(s => ids[s]).Order().ToArray();
                Assert.True(actual.SequenceEqual(expected), $"{scenario.GetProperty("name")} at {step} got {string.Join(", ", actual)}");
                Assert.Equal(0, controller.History.UndoCount);
            }
        }
        Assert.Equal(4, covered.Count);
    }
}
