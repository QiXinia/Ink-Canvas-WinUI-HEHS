using System.Numerics;

namespace InkCanvas.Core.Imaging;

/// <summary>Premultiplied-BGRA pixel helpers. Pure buffer maths, no graphics dependency.</summary>
public static class PixelCompositing
{
    /// <summary>
    /// Composites a premultiplied-BGRA source rectangle over a premultiplied-BGRA destination
    /// at (<paramref name="dstX"/>, <paramref name="dstY"/>), clipping to the destination.
    /// <para>
    /// Both buffers are premultiplied, so "source over" is <c>out = src + dst * (1 - srcA)</c>
    /// applied to all four channels including alpha.
    /// </para>
    /// </summary>
    public static void BlendOver(Span<byte> dst, int dstWidth, int dstHeight, int dstX, int dstY,
                                 ReadOnlySpan<byte> src, int srcWidth, int srcHeight)
    {
        if (srcWidth <= 0 || srcHeight <= 0 || dstWidth <= 0 || dstHeight <= 0) return;
        if (src.Length / 4 / srcWidth < srcHeight || dst.Length / 4 / dstWidth < dstHeight) return;
        if (dstX <= -srcWidth || dstY <= -srcHeight || dstX >= dstWidth || dstY >= dstHeight) return;

        int srcStartX = Math.Max(0, -dstX);
        int srcStartY = Math.Max(0, -dstY);
        int dstOriginX = Math.Max(0, dstX);
        int dstOriginY = Math.Max(0, dstY);

        int copyWidth = Math.Min(srcWidth - srcStartX, dstWidth - dstOriginX);
        int copyHeight = Math.Min(srcHeight - srcStartY, dstHeight - dstOriginY);
        if (copyWidth <= 0 || copyHeight <= 0) return;

        for (int y = 0; y < copyHeight; y++)
        {
            int srcRow = ((srcStartY + y) * srcWidth + srcStartX) * 4;
            int dstRow = ((dstOriginY + y) * dstWidth + dstOriginX) * 4;
            int bytes = copyWidth * 4;
            int offset = 0;
            if (Vector.IsHardwareAccelerated && BitConverter.IsLittleEndian)
            {
                int count = Vector<byte>.Count;
                for (; offset <= bytes - count; offset += count)
                {
                    var source = new Vector<byte>(src.Slice(srcRow + offset, count));
                    var alpha = Vector.AsVectorUInt32(source) >> 24;
                    if (Vector.EqualsAll(alpha, Vector<uint>.Zero)) continue;
                    source &= Vector.AsVectorByte(~Vector.Equals(alpha, Vector<uint>.Zero));
                    var inverse = ~Vector.AsVectorByte(alpha * new Vector<uint>(0x01010101));
                    var destination = new Vector<byte>(dst.Slice(dstRow + offset, count));
                    Vector.Widen(destination, out var dstLow, out var dstHigh);
                    Vector.Widen(inverse, out var invLow, out var invHigh);
                    var low = dstLow * invLow;
                    var high = dstHigh * invHigh;
                    // Exact floor division by 255 for channel products in [0, 65025].
                    var one = Vector<ushort>.One;
                    var scaled = Vector.Narrow((low + one + (low >> 8)) >> 8, (high + one + (high >> 8)) >> 8);
                    (source + scaled).CopyTo(dst.Slice(dstRow + offset, count));
                }
            }
            for (; offset < bytes; offset += 4)
            {
                int si = srcRow + offset;
                int di = dstRow + offset;
                byte alpha = src[si + 3];

                if (alpha == 0) continue;
                if (alpha == 255)
                {
                    dst[di] = src[si];
                    dst[di + 1] = src[si + 1];
                    dst[di + 2] = src[si + 2];
                    dst[di + 3] = 255;
                    continue;
                }

                int inv = 255 - alpha;
                dst[di] = (byte)(src[si] + ScaleChannel(dst[di] * inv));
                dst[di + 1] = (byte)(src[si + 1] + ScaleChannel(dst[di + 1] * inv));
                dst[di + 2] = (byte)(src[si + 2] + ScaleChannel(dst[di + 2] * inv));
                dst[di + 3] = (byte)(alpha + ScaleChannel(dst[di + 3] * inv));
            }
        }
    }

    private static int ScaleChannel(int value) => (value + 1 + (value >> 8)) >> 8;
}
