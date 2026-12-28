using System.Buffers.Binary;
using System.Text;
using InkCanvas.Core.Presentation;

namespace InkCanvas.Modules.InkCast;

internal enum InkCastContent : byte { Jpeg = 1, Png = 2, Pdf = 3, LiveJpeg = 4, ScreenJpeg = 5, Experiment = 6 }
internal enum InkCastLiveMode { None, Screen, Project, Lab }

internal sealed record InkCastPresentation(InkCastContent Kind, string Name, byte[] Bytes, ExperimentFrame Experiment = null)
{
    internal const int MaxFileBytes = 24 * 1024 * 1024;
    internal const int MaxFrameBytes = 512 * 1024;
    private static readonly UTF8Encoding FileNameEncoding = new(false, true);

    internal static async Task<InkCastPresentation> ReadAsync(Stream input, bool live, CancellationToken token)
    {
        byte[] header = new byte[7];
        await input.ReadExactlyAsync(header, token).ConfigureAwait(false);
        var kind = (InkCastContent)header[0];
        int length = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(1, 4));
        int nameLength = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(5, 2));
        if ((live ? kind != InkCastContent.LiveJpeg || nameLength != 0
                  : kind is not (InkCastContent.Jpeg or InkCastContent.Png or InkCastContent.Pdf) || nameLength is < 1 or > 192) ||
            length <= 0 || length > (live ? MaxFrameBytes : MaxFileBytes))
            throw new InvalidDataException("Invalid InkCast presentation header.");

        byte[] nameBytes = new byte[nameLength];
        await input.ReadExactlyAsync(nameBytes, token).ConfigureAwait(false);
        string name;
        try { name = FileNameEncoding.GetString(nameBytes); }
        catch (DecoderFallbackException error) { throw new InvalidDataException("Invalid file name.", error); }
        if (!live && (string.IsNullOrWhiteSpace(name) || name is "." or ".." ||
            name.Any(character => char.IsControl(character) || character is '/' or '\\' or ':' ||
                character is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069')))
            throw new InvalidDataException("Invalid file name.");
        byte[] bytes = new byte[length];
        await input.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        if (!MatchesContent(kind, bytes)) throw new InvalidDataException("File does not match its declared content.");
        return new(kind, name, bytes);
    }

    private static bool MatchesContent(InkCastContent kind, ReadOnlySpan<byte> bytes) => kind switch
    {
        InkCastContent.Pdf => bytes.StartsWith("%PDF-"u8),
        InkCastContent.Png => bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
        _ => bytes.StartsWith(new byte[] { 255, 216, 255 })
    };

    internal static async Task<InkCastPresentation> ReadLiveAsync(Stream input, InkCastLiveMode mode, CancellationToken token)
    {
        byte[] header = new byte[7];
        if (await input.ReadAsync(header.AsMemory(0, 1), token).ConfigureAwait(false) == 0) return null;
        try
        {
            await input.ReadExactlyAsync(header.AsMemory(1), token).ConfigureAwait(false);
            var kind = (InkCastContent)header[0];
            int length = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(1));
            var expected = mode == InkCastLiveMode.Lab ? InkCastContent.Experiment : InkCastContent.ScreenJpeg;
            int maximum = expected == InkCastContent.Experiment ? ExperimentFrame.MaxBytes : PresentationScreen.MaxBytes;
            if (kind != expected || length <= 0 || length > maximum || header[5] != 0 || header[6] != 0)
                throw new InvalidDataException("Invalid InkCast presentation header.");

            byte[] bytes = new byte[length];
            await input.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
            if (kind == InkCastContent.Experiment) return new(kind, "", bytes, ExperimentFrame.Parse(bytes));
            PresentationScreen.ValidateJpeg(bytes);
            return new(kind, "", bytes);
        }
        catch (EndOfStreamException error) { throw new InvalidDataException("Incomplete InkCast presentation frame.", error); }
    }

    internal static async Task WriteScreenAsync(Stream output, byte[] jpeg, CancellationToken token)
    {
        PresentationScreen.ValidateJpeg(jpeg);
        byte[] header = new byte[7];
        header[0] = (byte)InkCastContent.ScreenJpeg;
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(1), jpeg.Length);
        await output.WriteAsync(header, token).ConfigureAwait(false);
        await output.WriteAsync(jpeg, token).ConfigureAwait(false);
    }
}
