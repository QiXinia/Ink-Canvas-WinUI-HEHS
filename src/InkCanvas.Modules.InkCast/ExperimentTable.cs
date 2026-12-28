using System.Globalization;
using System.Text;
using InkCanvas.Core.Presentation;
using Windows.Storage;
using Windows.Storage.Streams;

namespace InkCanvas.Modules.InkCast;

internal static class ExperimentTable
{
    internal static string[] Headers(ExperimentFrame frame) =>
        [AxisName(frame.XName, frame.XUnit), .. frame.Channels.Select(channel => AxisName(channel.Name, channel.Unit))];

    internal static string AxisName(string name, string unit) => string.IsNullOrWhiteSpace(unit) ? name : $"{name} ({unit})";

    internal static (string Label, double Min, double Max, double Mean)[] Statistics(ExperimentFrame frame) =>
        [Summarize(AxisName(frame.XName, frame.XUnit), frame.X), .. frame.Channels.Select(channel =>
            Summarize(AxisName(channel.Name, channel.Unit), channel.Values))];

    private static (string, double, double, double) Summarize(string label, double[] values) =>
        (label, values.Min(), values.Max(), values.Average());

    internal static string Csv(ExperimentFrame frame)
    {
        var csv = new StringBuilder();
        csv.AppendJoin(',', Headers(frame).Select(EscapeHeader)).Append("\r\n");
        for (int row = 0; row < frame.X.Length; row++)
        {
            csv.Append(frame.X[row].ToString("R", CultureInfo.InvariantCulture));
            foreach (var channel in frame.Channels)
                csv.Append(',').Append(channel.Values[row].ToString("R", CultureInfo.InvariantCulture));
            csv.Append("\r\n");
        }
        return csv.ToString();
    }

    internal static async Task SaveAsync(StorageFile file, ExperimentFrame frame, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var transaction = await file.OpenTransactedWriteAsync().AsTask(token);
        transaction.Stream.Size = 0;
        using var writer = new DataWriter(transaction.Stream);
        writer.WriteBytes(Encoding.UTF8.GetPreamble());
        writer.WriteBytes(Encoding.UTF8.GetBytes(Csv(frame)));
        await writer.StoreAsync().AsTask(token);
        await writer.FlushAsync().AsTask(token);
        writer.DetachStream();
        token.ThrowIfCancellationRequested();
        await transaction.CommitAsync().AsTask(token);
    }

    private static string EscapeHeader(string text)
    {
        // Spreadsheet software can execute a formula in a quoted header cell.
        var first = text.AsSpan();
        while (!first.IsEmpty && (char.IsWhiteSpace(first[0]) || char.GetUnicodeCategory(first[0]) == UnicodeCategory.Format))
            first = first[1..];
        if (!first.IsEmpty && first[0] is '=' or '+' or '-' or '@' or '\uff1d' or '\uff0b' or '\uff0d' or '\uff20')
            text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
