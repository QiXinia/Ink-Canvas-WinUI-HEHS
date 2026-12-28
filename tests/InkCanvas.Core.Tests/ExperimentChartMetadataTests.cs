using System.IO.Compression;
using System.Text.Json;
using InkCanvas.Core.Presentation;
using InkCanvas.Features.Board;
using InkCanvas.Modules.InkCast;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class ExperimentChartMetadataTests
{
    public static IEnumerable<object[]> SharedCases()
    {
        const string relative = "shared/physics/chart-fixtures.json";
        for (var path = new DirectoryInfo(AppContext.BaseDirectory); path is not null; path = path.Parent)
        {
            string fixture = Path.Combine(path.FullName, relative);
            if (!File.Exists(fixture)) continue;
            using var data = JsonDocument.Parse(File.ReadAllText(fixture));
            foreach (var sample in data.RootElement.GetProperty("cases").EnumerateArray())
                yield return [sample.GetProperty("id").GetString(), sample.GetProperty("metadata").GetString(),
                    sample.GetProperty("samples").GetInt32()];
            yield break;
        }
        throw new InvalidOperationException("Cannot locate the shared physics chart fixtures.");
    }

    [Theory]
    [MemberData(nameof(SharedCases))]
    public void DecodesSharedMetadataAndReserializesAcceptedFrames(string fixture, string metadata, int samples)
    {
        var chart = ExperimentChartMetadata.TryParse(metadata);
        if (samples == 0) { Assert.Null(chart); return; }
        Assert.NotNull(chart);
        Assert.Equal(samples, chart.Samples.X.Length);
        Assert.Equal(fixture == "editable", chart.Dataset is not null);
        Assert.NotNull(ExperimentChartMetadata.TryParse(chart.Encode()));
        Assert.Equal(4, ExperimentFrame.Parse(chart.Frame.Encode()).Seq);
    }

    [Fact]
    public async Task BoardRoundTripAndUndoPreserveDatasetWhileInvalidMetadataRemainsAnImage()
    {
        byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAGUlEQVR4nGP4b8DwX2A+QwODgMH//wxAAAA7/AWchNQhywAAAABJRU5ErkJggg==");
        ExperimentFrame data = MakeSamples(801);
        ExperimentFrame preview = MakeSamples(256);
        string portable = new ExperimentChartMetadata(preview, data).Encode();
        string invalid = ExperimentChartMetadata.DatasetPrefix + "{\"frame\":null,\"dataset\":null,\"url\":\"https://example.invalid/\"}";
        Assert.Throws<InvalidDataException>(() => data.Encode());

        var board = new BoardService();
        var restored = new BoardService();
        var image = new BoardImageAsset { Data = png, Metadata = portable, Width = 250, Height = 170, Left = 7, Top = 11 };
        Assert.True(board.AddImage(image));
        Assert.True(board.AddImage(new() { Data = png, Metadata = invalid, Width = 100, Height = 80 }));
        Assert.True(board.InsertPageAfterCurrent());
        var folder = Directory.CreateTempSubdirectory("inkcanvas-portable-chart-");
        try
        {
            string archive = Path.Combine(folder.FullName, "lesson.icink");
            await board.SaveBoardAsync(archive);
            using (var zip = ZipFile.OpenRead(archive))
            using (var content = zip.GetEntry("board.json")!.Open())
            using (var manifest = await JsonDocument.ParseAsync(content))
                Assert.Equal(portable, manifest.RootElement.GetProperty("Pages")[0].GetProperty("Images")[0].GetProperty("Metadata").GetString());

            await restored.LoadBoardAsync(archive);
            Assert.Equal(2, restored.PageCount);
            var reopened = restored.CurrentImages[0];
            var chart = ExperimentChartMetadata.TryParse(reopened.Metadata);
            Assert.NotNull(chart);
            Assert.Equal(data.X, chart.Samples.X);
            Assert.Equal(data.Channels[0].Values, chart.Samples.Channels[0].Values);
            Assert.Equal(png, restored.CurrentImages[1].Data);
            Assert.Null(ExperimentChartMetadata.TryParse(restored.CurrentImages[1].Metadata));

            string rewritten = new ExperimentChartMetadata(preview).Encode();
            Assert.True(restored.UpdateImage(reopened, png.ToArray(), rewritten));
            Assert.True(restored.Current.History.Undo());
            Assert.Equal(portable, reopened.Metadata);
            Assert.True(restored.Current.History.Redo());
            Assert.Equal(rewritten, reopened.Metadata);
            Assert.Equal((image.Id, 7f, 11f, 250f, 170f), (reopened.Id, reopened.Left, reopened.Top, reopened.Width, reopened.Height));
        }
        finally
        {
            foreach (var page in board.Pages.Concat(restored.Pages)) page.Dispose();
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void LocalDatasetRenderingRetainsExtremaWithoutDroppingExactSamplesOrStatistics()
    {
        ExperimentFrame samples = MakeSamples(5000);
        samples.Channels[0].Values[11] = -234;
        samples.Channels[0].Values[19] = 456;
        var model = new ExperimentPlotModel();
        model.Show(samples);
        var plotted = model.PlotPoints(0, 256);
        Assert.Equal(0, plotted[0]);
        Assert.Equal(4999, plotted[^1]);
        Assert.Contains(11, plotted);
        Assert.Contains(19, plotted);
        Assert.InRange(plotted.Length, 1, 256);
        Assert.Equal(5000, model.Visible.Length);
        Assert.True(model.SelectAt(11d / 4999));
        Assert.Equal(11, model.Selected);
        Assert.Equal(("角速度 (rad/s)", -234d, 456d, samples.Channels[0].Values.Average()), ExperimentTable.Statistics(samples)[1]);
    }

    private static ExperimentFrame MakeSamples(int count) => new(1, 2, "离线单摆实验", false, "时间", "s",
        Enumerable.Range(0, count).Select(i => i / 80d).ToArray(),
        [new("角速度", "rad/s", Enumerable.Range(0, count).Select(i => Math.Sin(i / 20d)).ToArray())]);
}
