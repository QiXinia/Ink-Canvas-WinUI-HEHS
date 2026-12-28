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
}
