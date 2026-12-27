using System.Text.Json;
using InkCanvas.Core.Latex;
using InkCanvas.Features.Board.AiObjects;
using InkCanvas.Ink.Rendering;
using Xunit;

namespace InkCanvas.Core.Tests;

public class FormulaParityTests
{
    public static IEnumerable<object[]> SharedCases()
    {
        using var file = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Shared", "formula-cases.json")));
        var limits = file.RootElement.GetProperty("limits");
        Assert.Equal(LatexToMathML.MaxLatexLength, limits.GetProperty("length").GetInt32());
        Assert.Equal(BoardFormulaObject.MaxEditableLength, limits.GetProperty("editable").GetInt32());
        foreach (var sample in file.RootElement.GetProperty("cases").EnumerateArray())
            yield return new object[] { sample.GetProperty("id").GetString(), sample.GetRawText() };
    }

    [Theory]
    [MemberData(nameof(SharedCases))]
    public void ArrangeSharedExpression(string id, string json)
    {
        using var data = JsonDocument.Parse(json);
        var sample = data.RootElement;
        string source = sample.GetProperty("latex").GetString();
        string mode = sample.GetProperty("mode").GetString();
        var result = FormulaLayout.Create(source, 30, out var error);
        var features = new HashSet<string>();
        string display;
        if (mode == "fallback")
        {
            Assert.Null(result);
            Assert.False(string.IsNullOrWhiteSpace(error));
            display = FormulaLayout.SourcePreview(source);
            Assert.Equal(source, display);
        }
        else
        {
            Assert.True(result is not null, id + " " + error);
            Assert.True(float.IsFinite(result.Width) && result.Width > 0);
            Assert.True(float.IsFinite(result.Height) && result.Height > 0);
            display = Extract(result.Root, features);
        }
        foreach (var glyph in sample.GetProperty("glyphs").EnumerateArray())
            Assert.Contains(glyph.GetString(), display, StringComparison.Ordinal);
        foreach (var name in sample.GetProperty("features").EnumerateArray())
            Assert.Contains(name.GetString(), features);
    }

    private static string Extract(FormulaBox item, HashSet<string> features)
    {
        switch (item)
        {
            case FormulaAtomBox atom:
                return atom.Text;
            case FormulaRowBox row:
                return string.Concat(row.Children.Select(child => Extract(child, features)));
            case FormulaFractionBox fraction:
                features.Add("fraction");
                return Extract(fraction.Numerator, features) + Extract(fraction.Denominator, features);
            case FormulaScriptBox script:
                if (script.Subscript is not null) features.Add("subscript");
                if (script.Superscript is not null) features.Add("superscript");
                return Extract(script.Basis, features) + Extract(script.Subscript, features) + Extract(script.Superscript, features);
            case FormulaRadicalBox root:
                features.Add("root");
                return Extract(root.Index, features) + Extract(root.Radicand, features);
            case FormulaFencedBox fence:
                features.Add("fence");
                return fence.Open + Extract(fence.Content, features) + fence.Close;
            case FormulaTableBox table:
                features.Add("matrix");
                return string.Concat(table.Cells.Select(cell => Extract(cell.Box, features)));
            case null:
                return "";
            default:
                throw new InvalidOperationException(item.GetType().Name);
        }
    }

    [Fact]
    public void PreviewExcludesHalfOfASurrogatePair()
    {
        var start = new string('a', 239);
        Assert.Equal(start + "…", FormulaLayout.SourcePreview(start + "𝔸z"));
        Assert.Equal(start + "b", FormulaLayout.SourcePreview(start + "b"));
        Assert.Null(FormulaLayout.Create(new string('x', 4097), 18, out _));
    }
}
