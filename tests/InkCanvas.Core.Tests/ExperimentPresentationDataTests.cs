using System.Globalization;
using System.Text;
using InkCanvas.Core.Presentation;
using InkCanvas.Modules.InkCast;
using Windows.Storage;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class ExperimentPresentationDataTests
{
    private static readonly ExperimentFrame Frame = new(1, 7, "Pendulum", true, "Time", "s", [0, .125],
        [new("Rotation, \"x\"", "°", [-0.25, 0.125]), new(" =SUM(1,2)", "", [1, -2]), new("＠score", "", [4, 8])]);

    [Fact]
    public void CsvUsesInvariantNumbersAndTreatsRemoteHeadersAsText()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.Equal(new[] { "Time (s)", "Rotation, \"x\" (°)", " =SUM(1,2)", "＠score" }, ExperimentTable.Headers(Frame));
            Assert.Equal("\"Time (s)\",\"Rotation, \"\"x\"\" (°)\",\"' =SUM(1,2)\",\"'＠score\"\r\n"
                + "0,-0.25,1,4\r\n0.125,0.125,-2,8\r\n", ExperimentTable.Csv(Frame));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Fact]
    public async Task CsvStorageTransactionReplacesTheCompleteFileAndHonorsCancellation()
    {
        var directory = Directory.CreateTempSubdirectory("inkcanvas-experiment-csv-");
        try
        {
            string path = Path.Combine(directory.FullName, "synthetic.csv");
            const string existing = "existing data that must be replaced when a different CSV is exported";
            await File.WriteAllTextAsync(path, existing);
            var file = await StorageFile.GetFileFromPathAsync(path);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ExperimentTable.SaveAsync(file, Frame, new CancellationToken(true)));
            Assert.Equal(existing, await File.ReadAllTextAsync(path));

            await ExperimentTable.SaveAsync(file, Frame, CancellationToken.None);
            byte[] bytes = await File.ReadAllBytesAsync(path);
            Assert.True(bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()));
            Assert.Equal(ExperimentTable.Csv(Frame), await File.ReadAllTextAsync(path));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void ChartInspectionUsesActualCoordinatesAndRetainsDuplicateSamples()
    {
        var model = new ExperimentPlotModel();
        model.Show(new(1, 1, "Motion", true, "Time", "s", [10, 99, 13, 13, 100],
            [new("Acceleration", "m/s²", [1, 2, 3, 4, 5]), new("Angle", "°", [-15, 60, 23, 24, 30])]));

        Assert.True(model.SelectAt(.04));
        Assert.Equal(2, model.Selected);
        Assert.Equal(13, model.Frame.X[model.Selected]);
        Assert.True(model.Step(1));
        Assert.Equal(3, model.Selected);
        Assert.Equal(24, model.Frame.Channels[1].Values[model.Selected]);
        Assert.True(model.SelectEdge(last: true));
        Assert.Equal(4, model.Selected);
        Assert.False(model.Step(1));
        Assert.True(model.SelectEdge(last: false));
        Assert.Equal(0, model.Selected);
    }

    [Fact]
    public void ChartZoomKeepsUnitsIndependentAndDoesNotSliceTheExportFrame()
    {
        var frame = new ExperimentFrame(1, 3, "Motion", false, "Time", "s", [0, 1, 2, 90, 100],
            [new("Acceleration", "m/s²", [-1, 0, 1, -3, 4]), new("Angle", "°", [150, 155, 202, 90, 360])]);
        var model = new ExperimentPlotModel();
        model.Show(frame);
        string fullCsv = ExperimentTable.Csv(frame);
        Assert.True(model.SelectAt(.01));
        Assert.True(model.Zoom(inward: true));

        Assert.True(model.IsZoomed);
        Assert.Equal(new[] { 0, 1, 2 }, model.Visible.ToArray());
        Assert.Equal(new ExperimentAxis(-1, 1), model.ChannelRange(0));
        Assert.Equal(new ExperimentAxis(150, 202), model.ChannelRange(1));
        Assert.Equal(fullCsv, ExperimentTable.Csv(model.Frame));
        Assert.Contains("100,4,360", fullCsv);

        model.Restore();
        Assert.False(model.IsZoomed);
        Assert.Equal(5, model.Visible.Length);
        Assert.Equal(1, model.Selected);
    }

    [Fact]
    public void ChartRangeRemainsFiniteAtConstantAndLargeCoordinatesAndClearsOnRevocation()
    {
        var model = new ExperimentPlotModel();
        const double far = 999_999_999_999;
        model.Show(new(1, 1, "Motion", true, "Time", "s", [far, far], [new("Angle", "°", [15, 15])]));
        Assert.False(model.Zoom(inward: true));
        Assert.True(double.IsFinite(model.Range.Fraction(far)));
        Assert.True(model.SelectAt(.5));
        Assert.True(model.Step(1));
        Assert.Equal(1, model.Selected);

        model.Show(new(1, 2, "Motion", true, "Time", "s", [far - .1, far], [new("Angle", "°", [15, 16])]));
        Assert.True(model.SelectEdge(last: true));
        for (int step = 0; step < 20 && model.Zoom(inward: true); step++)
        {
            Assert.True(model.Range.Contains(far));
            Assert.Equal(1, model.Selected);
            Assert.True(model.Visible.Length > 0);
        }
        Assert.False(model.CanZoomIn);
        model.Clear();
        Assert.Null(model.Frame);
        Assert.Equal(-1, model.Selected);
        Assert.True(model.Visible.IsEmpty);
        Assert.False(model.IsZoomed);
        Assert.False(model.SelectAt(.5));
    }
}
