using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InkCanvas.Core.Presentation;

public sealed record ExperimentChannel(string Name, string Unit, double[] Values);

public sealed record ExperimentFrame(int V, int Seq, string Title, bool Running, string XName, string XUnit,
    double[] X, ExperimentChannel[] Channels)
{
    public const int MaxBytes = 64 * 1024;
    public const int MaxTitle = 80;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 6,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        NumberHandling = JsonNumberHandling.Strict,
    };

    public static ExperimentFrame Parse(ReadOnlySpan<byte> data)
        => ParseSeries(data, 256, MaxBytes);

    internal static ExperimentFrame ParseSeries(ReadOnlySpan<byte> data, int maxPoints, int maxBytes)
    {
        if (data.IsEmpty || data.Length > maxBytes) throw new InvalidDataException("Invalid experiment frame size.");
        ExperimentFrame frame;
        try { frame = JsonSerializer.Deserialize<ExperimentFrame>(data, Json); }
        catch (JsonException error) { throw new InvalidDataException("Invalid experiment frame data.", error); }
        return Validate(frame, maxPoints);
    }

    public byte[] Encode()
        => EncodeSeries(256, MaxBytes);

    internal byte[] EncodeSeries(int maxPoints, int maxBytes)
    {
        Validate(this, maxPoints);
        var data = JsonSerializer.SerializeToUtf8Bytes(this, Json);
        if (data.Length > maxBytes) throw new InvalidDataException("Invalid experiment frame size.");
        return data;
    }

    private static ExperimentFrame Validate(ExperimentFrame frame, int maxPoints)
    {
        if (frame is not { V: 1, Seq: > 0, X.Length: >= 1, Channels.Length: >= 1 and <= 6 } || frame.X.Length > maxPoints
            || !ValidText(frame.Title, MaxTitle) || !ValidText(frame.XName, 32) || !ValidText(frame.XUnit, 16, allowEmpty: true)
            || !frame.X.All(ValidNumber))
            throw new InvalidDataException("Invalid experiment frame data.");

        foreach (var channel in frame.Channels)
        {
            if (channel?.Values?.Length != frame.X.Length || !ValidText(channel.Name, 32)
                || !ValidText(channel.Unit, 16, allowEmpty: true) || !channel.Values.All(ValidNumber))
                throw new InvalidDataException("Invalid experiment channel.");
        }
        return frame;
    }

    private static bool ValidNumber(double value) => double.IsFinite(value) && Math.Abs(value) <= 1e12;

    public static bool ValidText(string value, int limit, bool allowEmpty = false)
    {
        if (value is null || (!allowEmpty && string.IsNullOrWhiteSpace(value))) return false;
        int length = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            if (++length > limit || Rune.GetUnicodeCategory(rune) == UnicodeCategory.Control
                || rune.Value is 0x061c or 0x200e or 0x200f or >= 0x202a and <= 0x202e or >= 0x2066 and <= 0x2069)
                return false;
        }
        return true;
    }
}
