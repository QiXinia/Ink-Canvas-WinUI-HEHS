using System.Buffers.Binary;
using System.Numerics;
using InkCanvas.AnalyticGeometry.Algebra;

namespace InkCanvas.AnalyticGeometry.Construction;

public readonly record struct ImageCrop(double X, double Y, double Width, double Height)
{
    public static ImageCrop Full => new(0, 0, 1, 1);
    public bool Contains(Vector2 point) => point.X >= X && point.Y >= Y && point.X <= X + Width && point.Y <= Y + Height;
}

public sealed record ConstructionImage(byte[] Data, string MediaType, int Width, int Height, bool Background = false,
    ImageCrop? Crop = null, double? ScreenX = null, double? ScreenY = null)
{
    public const int MaximumBytes = 4 * 1024 * 1024;
    public const int MaximumPixels = 16_000_000;
    private static ReadOnlySpan<byte> PngSignature => [137, 80, 78, 71, 13, 10, 26, 10];

    public Matrix3x2 Transform(ImageCorners corners, GeometryProjection projection) =>
        (ScreenX, ScreenY) is (double x, double y)
            ? new(Width, 0, 0, Height, (float)x, (float)(y - Height)) : corners.Transform(projection);

    public static ConstructionImage Read(byte[] data, bool background = false)
    {
        if (data is null || data.Length > MaximumBytes) throw new FormatException("图片超过 4 MiB。");
        var bytes = data.AsSpan();
        int width, height;
        string type;
        if (bytes.Length >= 33 && bytes[..8].SequenceEqual(PngSignature) && bytes[12..16].SequenceEqual("IHDR"u8))
        {
            width = BinaryPrimitives.ReadInt32BigEndian(bytes[16..20]);
            height = BinaryPrimitives.ReadInt32BigEndian(bytes[20..24]);
            type = "image/png";
        }
        else if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xD8)
        {
            (width, height) = JpegDimensions(bytes);
            type = "image/jpeg";
        }
        else throw new FormatException("图片需要 PNG 或 JPEG 数据。");
        if (width < 1 || height < 1 || (long)width * height > MaximumPixels)
            throw new FormatException("图片尺寸超出 1600 万像素。");
        return new(data, type, width, height, background);
    }

    private static (int Width, int Height) JpegDimensions(ReadOnlySpan<byte> bytes)
    {
        for (int position = 2; position < bytes.Length - 3;)
        {
            if (bytes[position++] != 0xFF) break;
            while (position < bytes.Length && bytes[position] == 0xFF) position++;
            if (position > bytes.Length - 3) break;
            byte marker = bytes[position++];
            int length = BinaryPrimitives.ReadUInt16BigEndian(bytes[position..]);
            if (length < 2 || length > bytes.Length - position) break;
            if (marker is 0xC0 or 0xC1 or 0xC2 && length >= 8)
                return (BinaryPrimitives.ReadUInt16BigEndian(bytes[(position + 5)..]),
                    BinaryPrimitives.ReadUInt16BigEndian(bytes[(position + 3)..]));
            if (marker is 0xD9 or 0xDA) break;
            position += length;
        }
        throw new FormatException("无法读取 JPEG 尺寸。");
    }
}

public readonly record struct ImageCorners(GeoVector BottomLeft, GeoVector BottomRight, GeoVector TopLeft)
{
    public Matrix3x2 Transform(GeometryProjection projection)
    {
        var topLeft = projection.Project(TopLeft);
        var bottomLeft = projection.Project(BottomLeft);
        var topRight = projection.Project(TopLeft + BottomRight - BottomLeft);
        var u = topRight - topLeft;
        var v = bottomLeft - topLeft;
        return new(u.X, u.Y, v.X, v.Y, topLeft.X, topLeft.Y);
    }
}

internal sealed partial class GeometryEvaluator
{
    private GeometryValue EvaluateImage(string[] args)
    {
        if (args.Length is not (5 or 6)) throw new FormatException("图片需要左下角、右下角、左上角、宽高比和默认宽度。");
        var bottomLeft = Point(Evaluate(args[0]));
        bool hasRight = args[1] != "false", hasTop = args[2] != "false";
        double ratio = N(args[3]), width = N(args[4]);
        var horizontal = hasRight ? Point(Evaluate(args[1])) - bottomLeft : new GeoVector(width, 0);
        var vertical = hasTop ? Point(Evaluate(args[2])) - bottomLeft : new GeoVector(-horizontal.Y, horizontal.X) / ratio;
        if (!hasRight && hasTop) horizontal = new GeoVector(vertical.Y, -vertical.X) * ratio;
        if (args.Length == 6 && Condition(args[5])) bottomLeft -= (horizontal + vertical) / 2;
        if (!horizontal.Finite || !vertical.Finite || Math.Abs(horizontal.Cross(vertical).Z) < 1e-12
            || Math.Abs(bottomLeft.Z) > 1e-10 || Math.Abs(horizontal.Z) > 1e-10 || Math.Abs(vertical.Z) > 1e-10)
            throw new FormatException("图片需要同一平面内三个不共线的角点。");
        var corners = new ImageCorners(bottomLeft, bottomLeft + horizontal, bottomLeft + vertical);
        return Polygon([bottomLeft, corners.BottomRight, bottomLeft + horizontal + vertical, corners.TopLeft]) with
        {
            Kind = GeometryKind.Image, ImageCorners = corners, Origin = corners.TopLeft, Points = [], Display = "图片",
        };
    }
}
