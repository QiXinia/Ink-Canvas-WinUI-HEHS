using System.Numerics;
using InkCanvas.Core.Localization;

namespace InkCanvas.Modules.Visualizer;

internal sealed record ScanImage(int Width, int Height, byte[] Pixels);
internal enum ScanLook { Original, Color, Monochrome, Inverted }

internal readonly record struct ScanProjection(Vector2 Origin, Vector2 Horizontal, Vector2 Vertical, Vector2 Perspective)
{
    public static ScanProjection FromCorners(IReadOnlyList<Vector2> points)
    {
        var ab = points[1] - points[2];
        var cb = points[3] - points[2];
        var bend = points[0] - points[1] + points[2] - points[3];
        var perspective = new Vector2(Cross(bend, cb), Cross(ab, bend)) / Cross(ab, cb);
        return new(points[0], points[1] * (1 + perspective.X) - points[0],
            points[3] * (1 + perspective.Y) - points[0], perspective);
    }

    public Vector2 FromSource(Vector2 point)
    {
        var horizontal = Horizontal - point * Perspective.X;
        var vertical = Vertical - point * Perspective.Y;
        var delta = point - Origin;
        return new Vector2(Cross(delta, vertical), Cross(horizontal, delta)) / Cross(horizontal, vertical);
    }

    public Vector2 ToSource(Vector2 point) =>
        (Origin + Horizontal * point.X + Vertical * point.Y) / (1 + Vector2.Dot(Perspective, point));

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
}

internal static class PaperScan
{
    private static readonly float[] Linear = Enumerable.Range(0, 256).Select(value =>
    {
        float c = value / 255f;
        return c <= .04045f ? c / 12.92f : MathF.Pow((c + .055f) / 1.055f, 2.4f);
    }).ToArray();

    public static Vector2[] FullImage => [Vector2.Zero, Vector2.UnitX, Vector2.One, Vector2.UnitY];

    public static Vector2[] Detect(ScanImage image)
    {
        float shrink = Math.Min(1, 300f / Math.Max(image.Width, image.Height));
        int width = Math.Max(1, (int)(image.Width * shrink)), height = Math.Max(1, (int)(image.Height * shrink));
        var brightness = new byte[width * height];
        Span<int> histogram = stackalloc int[256];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int p = ((y * image.Height / height) * image.Width + x * image.Width / width) * 4;
            int luma = (image.Pixels[p] * 19 + image.Pixels[p + 1] * 183 + image.Pixels[p + 2] * 54) >> 8;
            brightness[y * width + x] = (byte)luma;
            histogram[luma]++;
        }
        int threshold = Math.Clamp(Otsu(histogram, brightness.Length) + 8, 62, 218);
        var queue = new int[brightness.Length];
        var bestBounds = Array.Empty<Vector2>();
        int largest = 0;
        for (int i = 0; i < brightness.Length; i++)
        {
            if (brightness[i] < threshold) continue;
            int write = 1;
            queue[0] = i; brightness[i] = 0;
            for (int read = 0; read < write; read++)
            {
                int p = queue[read], x = p % width;
                if (x > 0) Enqueue(p - 1);
                if (x + 1 < width) Enqueue(p + 1);
                if (p >= width) Enqueue(p - width);
                if (p + width < brightness.Length) Enqueue(p + width);
            }
            if (write <= largest || write < brightness.Length * .12) continue;
            var corners = new Vector2[4];
            var scores = new float[4];
            Array.Fill(scores, float.NegativeInfinity);
            for (int j = 0; j < write; j++)
            {
                int p = queue[j];
                var point = new Vector2(p % width, p / width);
                Record(0, -point.X - point.Y, point);
                Record(1, point.X - point.Y, point);
                Record(2, point.X + point.Y, point);
                Record(3, -point.X + point.Y, point);
            }
            for (int j = 0; j < corners.Length; j++) corners[j] /= new Vector2(Math.Max(1, width - 1), Math.Max(1, height - 1));
            if (!IsValid(corners)) continue;
            largest = write;
            bestBounds = corners;

            void Enqueue(int p)
            {
                if (brightness[p] < threshold) return;
                queue[write++] = p;
                brightness[p] = 0;
            }
            void Record(int corner, float score, Vector2 point)
            {
                if (score <= scores[corner]) return;
                scores[corner] = score;
                corners[corner] = point;
            }
        }
        return bestBounds.Length == 4 ? bestBounds : FullImage;
    }

    private static int Otsu(ReadOnlySpan<int> histogram, int count)
    {
        double total = 0;
        for (int i = 0; i < histogram.Length; i++) total += (double)histogram[i] * i;
        double sum = 0, best = -1;
        int weight = 0, threshold = 128;
        for (int i = 0; i < histogram.Length - 1; i++)
        {
            weight += histogram[i];
            sum += (double)histogram[i] * i;
            if (weight == 0 || weight == count) continue;
            double distance = sum / weight - (total - sum) / (count - weight);
            double score = (double)weight * (count - weight) * distance * distance;
            if (score <= best) continue;
            best = score;
            threshold = i;
        }
        return threshold;
    }

    public static bool IsValid(IReadOnlyList<Vector2> bounds)
    {
        if (bounds.Count != 4) return false;
        for (int i = 0; i < 4; i++)
        {
            var a = bounds[(i + 1) % 4] - bounds[i];
            var b = bounds[(i + 2) % 4] - bounds[(i + 1) % 4];
            if (a.X * b.Y - a.Y * b.X < .002f) return false;
        }
        return true;
    }

    public static ScanImage Render(ScanImage source, Vector2[] bounds, ScanLook look, int maximum, CancellationToken token)
    {
        if (!IsValid(bounds)) throw new ArgumentException(Loc.T("modules.other.visualizer.paperScan.invalidCorners"));
        var scale = new Vector2(source.Width - 1, source.Height - 1);
        var p = bounds.Select(point => point * scale).ToArray();
        float width = Math.Max(Vector2.Distance(p[0], p[1]), Vector2.Distance(p[3], p[2]));
        float height = Math.Max(Vector2.Distance(p[0], p[3]), Vector2.Distance(p[1], p[2]));
        float shrink = Math.Min(1, maximum / Math.Max(width, height));
        int w = Math.Max(2, (int)MathF.Round(width * shrink) + 1), h = Math.Max(2, (int)MathF.Round(height * shrink) + 1);
        var output = new ScanImage(w, h, new byte[w * h * 4]);

        var projection = ScanProjection.FromCorners(p);
        var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) };
        Parallel.For(0, h, options, y =>
        {
            float v = (float)y / (h - 1);
            var origin = projection.Origin + v * projection.Vertical;
            for (int x = 0; x < w; x++)
            {
                float u = (float)x / (w - 1);
                var point = (origin + u * projection.Horizontal) / (1 + u * projection.Perspective.X + v * projection.Perspective.Y);
                Sample(source, output.Pixels, (y * w + x) * 4, point);
            }
        });
        if (look != ScanLook.Original) Enhance(output, look, options);
        return output;
    }

    private static void Sample(ScanImage source, byte[] output, int offset, Vector2 point)
    {
        float x = Math.Clamp(point.X, 0, source.Width - 1), y = Math.Clamp(point.Y, 0, source.Height - 1);
        int left = (int)x, top = (int)y;
        int right = Math.Min(left + 1, source.Width - 1), bottom = Math.Min(top + 1, source.Height - 1);
        int a = (top * source.Width + left) * 4, b = (top * source.Width + right) * 4;
        int c = (bottom * source.Width + left) * 4, d = (bottom * source.Width + right) * 4;
        float fx = x - left, fy = y - top;
        var pixels = source.Pixels;
        for (int channel = 0; channel < 4; channel++)
        {
            float upper = pixels[a + channel] + (pixels[b + channel] - pixels[a + channel]) * fx;
            float lower = pixels[c + channel] + (pixels[d + channel] - pixels[c + channel]) * fx;
            output[offset + channel] = (byte)MathF.Round(upper + (lower - upper) * fy);
        }
    }

    private static void Enhance(ScanImage image, ScanLook look, ParallelOptions options)
    {
        const int tiles = 12, buckets = 32;
        var hist = new int[tiles * tiles * buckets];
        int stride = Math.Max(1, Math.Min(image.Width, image.Height) / 250);
        for (int y = 0; y < image.Height; y += stride)
        for (int x = 0; x < image.Width; x += stride)
        {
            int p = (y * image.Width + x) * 4;
            int tile = y * tiles / image.Height * tiles + x * tiles / image.Width;
            int luma = Math.Clamp((int)(ReadLab(image.Pixels, p).X * .31f), 0, buckets - 1);
            hist[tile * buckets + luma]++;
        }
        var white = new float[tiles * tiles];
        for (int tile = 0; tile < white.Length; tile++)
        {
            var bins = hist.AsSpan(tile * buckets, buckets);
            int count = 0;
            foreach (int n in bins) count += n;
            int above = 0, bucket = buckets - 1;
            while (bucket > 0 && (above += bins[bucket]) < Math.Max(1, count * .22f)) bucket--;
            white[tile] = count == 0 ? 94 : Math.Clamp((bucket + .5f) * 100 / buckets, 62, 98);
        }
        Parallel.For(0, image.Height, options, y =>
        {
            float ty = Math.Clamp((y + .5f) * tiles / image.Height - .5f, 0, tiles - 1);
            int y0 = (int)ty, y1 = Math.Min(y0 + 1, tiles - 1);
            for (int x = 0; x < image.Width; x++)
            {
                float tx = Math.Clamp((x + .5f) * tiles / image.Width - .5f, 0, tiles - 1);
                int x0 = (int)tx, x1 = Math.Min(x0 + 1, tiles - 1);
                float top = float.Lerp(white[y0 * tiles + x0], white[y0 * tiles + x1], tx - x0);
                float bottom = float.Lerp(white[y1 * tiles + x0], white[y1 * tiles + x1], tx - x0);
                float whitePoint = float.Lerp(top, bottom, ty - y0);
                int p = (y * image.Width + x) * 4;
                var lab = ReadLab(image.Pixels, p);
                float chroma = MathF.Sqrt(lab.Y * lab.Y + lab.Z * lab.Z);
                float localLift = Math.Min(22, 100 - whitePoint);
                lab.X = Math.Clamp((lab.X + localLift * Math.Clamp((lab.X - 15) / 70, 0, 1) - 12) * 1.13f, 0, 100);
                if (look == ScanLook.Monochrome) { lab.Y = 0; lab.Z = 0; }
                else
                {
                    float preserveInkColor = Math.Clamp(chroma / 32, .18f, 1);
                    lab.Y *= preserveInkColor; lab.Z *= preserveInkColor;
                }
                WriteLab(image.Pixels, p, lab);
                if (look == ScanLook.Inverted)
                {
                    image.Pixels[p] = (byte)(255 - image.Pixels[p]);
                    image.Pixels[p + 1] = (byte)(255 - image.Pixels[p + 1]);
                    image.Pixels[p + 2] = (byte)(255 - image.Pixels[p + 2]);
                }
            }
        });
    }

    private static Vector3 ReadLab(byte[] pixels, int p)
    {
        float r = Linear[pixels[p + 2]], g = Linear[pixels[p + 1]], b = Linear[pixels[p]];
        float x = LabCurve((r * .4124564f + g * .3575761f + b * .1804375f) / .95047f);
        float y = LabCurve(r * .2126729f + g * .7151522f + b * .0721750f);
        float z = LabCurve((r * .0193339f + g * .1191920f + b * .9503041f) / 1.08883f);
        return new(116 * y - 16, 500 * (x - y), 200 * (y - z));
    }

    private static void WriteLab(byte[] pixels, int p, Vector3 lab)
    {
        float y = (lab.X + 16) / 116f;
        float x = LabInverse(y + lab.Y / 500f) * .95047f;
        float z = LabInverse(y - lab.Z / 200f) * 1.08883f;
        y = LabInverse(y);
        pixels[p + 2] = Srgb(3.2404542f * x - 1.5371385f * y - .4985314f * z);
        pixels[p + 1] = Srgb(-.9692660f * x + 1.8760108f * y + .0415560f * z);
        pixels[p] = Srgb(.0556434f * x - .2040259f * y + 1.0572252f * z);
    }

    private static float LabCurve(float value) => value > .00885645f ? MathF.Cbrt(value) : 7.787037f * value + 16 / 116f;
    private static float LabInverse(float value) => value > .20689655f ? value * value * value : (value - 16 / 116f) / 7.787037f;
    private static byte Srgb(float value)
    {
        value = Math.Clamp(value, 0, 1);
        return (byte)MathF.Round(255 * (value <= .0031308f ? value * 12.92f : 1.055f * MathF.Pow(value, 1 / 2.4f) - .055f));
    }
}
