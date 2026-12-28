using System.Text;
using System.Text.Json;

namespace InkCanvas.Core.Presentation;

/// <summary>Local PNG attachment. Only Frame may travel over presentation transports.</summary>
public sealed record ExperimentChartMetadata(ExperimentFrame Frame, ExperimentFrame Dataset = null)
{
    public const string FramePrefix = "inkcanvas.physics.v1:";
    public const string DatasetPrefix = "inkcanvas.physics.v2:";
    public const int MaxDataBytes = 4 * 1024 * 1024;
    public const int MaxDataPoints = 65_536;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public ExperimentFrame Samples => Dataset ?? Frame;
    public static int MaxMetadataLength => MaxDataBytes + ExperimentFrame.MaxBytes + 24 + DatasetPrefix.Length;

    public static bool HasChartPrefix(string metadata) => metadata is not null &&
        (metadata.StartsWith(FramePrefix, StringComparison.Ordinal) || metadata.StartsWith(DatasetPrefix, StringComparison.Ordinal));

    public static ExperimentChartMetadata TryParse(string metadata)
    {
        if (metadata is null || metadata.Length > MaxMetadataLength) return null;
        try
        {
            if (metadata.StartsWith(FramePrefix, StringComparison.Ordinal))
            {
                var body = metadata.AsSpan(FramePrefix.Length);
                if (Utf8.GetByteCount(body) > ExperimentFrame.MaxBytes) return null;
                return new(ExperimentFrame.Parse(Utf8.GetBytes(body.ToString())));
            }
            if (!metadata.StartsWith(DatasetPrefix, StringComparison.Ordinal)) return null;
            string envelope = metadata[DatasetPrefix.Length..];
            if (Utf8.GetByteCount(envelope) > MaxDataBytes + ExperimentFrame.MaxBytes + 24) return null;
            using var document = JsonDocument.Parse(envelope, new JsonDocumentOptions { MaxDepth = 7, AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.GetPropertyCount() != 2
                || !root.TryGetProperty("frame", out var frame) || !root.TryGetProperty("dataset", out var dataset)) return null;
            return new(ExperimentFrame.Parse(Utf8.GetBytes(frame.GetRawText())),
                ExperimentFrame.ParseSeries(Utf8.GetBytes(dataset.GetRawText()), MaxDataPoints, MaxDataBytes));
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or EncoderFallbackException) { return null; }
    }

    public string Encode()
    {
        byte[] frame = Frame.Encode();
        if (Dataset is null) return FramePrefix + Utf8.GetString(frame);
        byte[] dataset = Dataset.EncodeSeries(MaxDataPoints, MaxDataBytes);
        using var output = new MemoryStream(frame.Length + dataset.Length + 24);
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("frame");
            writer.WriteRawValue(frame);
            writer.WritePropertyName("dataset");
            writer.WriteRawValue(dataset);
            writer.WriteEndObject();
        }
        return DatasetPrefix + Utf8.GetString(output.GetBuffer(), 0, (int)output.Length);
    }
}
