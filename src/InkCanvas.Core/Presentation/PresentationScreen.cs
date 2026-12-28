using System.Buffers.Binary;

namespace InkCanvas.Core.Presentation;

public static class PresentationScreen
{
    public const int MaxBytes = 512 * 1024;
    public const int MaxEdge = 4096;
    public const int MaxPixels = 8 * 1024 * 1024;

    public static void ValidateJpeg(ReadOnlySpan<byte> jpeg)
    {
        if (jpeg.Length is < 4 or > MaxBytes || !jpeg.StartsWith<byte>([0xff, 0xd8]) || !jpeg.EndsWith<byte>([0xff, 0xd9]))
            throw new InvalidDataException("Invalid presentation JPEG.");

        // Read the start-of-frame dimensions before asking a platform decoder to allocate a bitmap.
        var remaining = jpeg[2..];
        while (remaining.Length >= 4 && remaining[0] == 0xff)
        {
            int markerOffset = 1;
            while (markerOffset < remaining.Length && remaining[markerOffset] == 0xff) markerOffset++;
            if (remaining.Length < markerOffset + 3) break;
            byte marker = remaining[markerOffset];
            if (marker is 0xda or 0xd9 or 0x00) break;
            var segment = remaining[(markerOffset + 1)..];
            int length = BinaryPrimitives.ReadUInt16BigEndian(segment);
            if (length < 2 || length > segment.Length) break;
            if (marker is 0xc0 or 0xc1 or 0xc2 or 0xc3 or 0xc5 or 0xc6 or 0xc7 or 0xc9 or 0xca or 0xcb or 0xcd or 0xce or 0xcf)
            {
                if (length < 8) break;
                int height = BinaryPrimitives.ReadUInt16BigEndian(segment[3..]);
                int width = BinaryPrimitives.ReadUInt16BigEndian(segment[5..]);
                if (width is > 0 and <= MaxEdge && height is > 0 and <= MaxEdge && width * height <= MaxPixels) return;
                break;
            }
            remaining = segment[length..];
        }
        throw new InvalidDataException("Invalid presentation JPEG dimensions.");
    }
}
