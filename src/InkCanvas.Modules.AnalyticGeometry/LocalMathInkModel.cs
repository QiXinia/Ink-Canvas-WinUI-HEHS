using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using InkCanvas.AnalyticGeometry.Handwriting;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace InkCanvas.Modules.AnalyticGeometry;

internal sealed class LocalMathInkModel : IDisposable
{
    private const int BeamWidth = 5;
    private const int MaximumTokens = 200;
    private const int ArchiveBytes = 7_710_675;
    private const string ArchiveSha256 = "634359FD937B491678F0DD78F6589C4A6FF5BC388C86BCBB8C911FCD67E92B41";
    private static readonly string ArchivePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "InkCanvas", "MathInk", "math-reader-m6.zip");
    private static readonly object Gate = new();
    private static LocalMathInkModel _activeModel;
    private static bool _loadAttempted;

    private readonly InferenceSession _encoder;
    private readonly InferenceSession _decoder;
    private readonly string[] _vocabulary;

    private LocalMathInkModel(byte[] archive)
    {
        if (Convert.ToHexString(SHA256.HashData(archive)) != ArchiveSha256)
            throw new InvalidDataException("请选择 Professor Euler m6 的原始 ZIP 模型。");

        using var stream = new MemoryStream(archive, writable: false);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        _vocabulary = JsonSerializer.Deserialize<string[]>(ReadEntry(zip, "vocab.json"));
        using var options = new SessionOptions
        {
            IntraOpNumThreads = 1,
            InterOpNumThreads = 1,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
        };
        _encoder = new InferenceSession(ReadEntry(zip, "encoder.onnx"), options);
        try { _decoder = new InferenceSession(ReadEntry(zip, "step.onnx"), options); }
        catch { _encoder.Dispose(); throw; }
    }

    public static bool IsInstalled => File.Exists(ArchivePath);

    public static void Uninstall()
    {
        lock (Gate)
        {
            File.Delete(ArchivePath);
            _activeModel?.Dispose();
            _activeModel = null;
            _loadAttempted = false;
        }
    }

    public static void Install(string path)
    {
        if (new FileInfo(path).Length != ArchiveBytes)
            throw new InvalidDataException("请选择 Professor Euler m6 的原始 ZIP 模型。");
        byte[] archive = File.ReadAllBytes(path);
        lock (Gate)
        {
            var replacement = new LocalMathInkModel(archive);
            string temporaryPath = ArchivePath + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ArchivePath));
                File.WriteAllBytes(temporaryPath, archive);
                File.Move(temporaryPath, ArchivePath, overwrite: true);
            }
            catch
            {
                replacement.Dispose();
                File.Delete(temporaryPath);
                throw;
            }
            _activeModel?.Dispose();
            _activeModel = replacement;
            _loadAttempted = true;
        }
    }

    public static IReadOnlyList<string> Recognize(IReadOnlyList<MathInkStroke> strokes, CancellationToken cancellationToken)
    {
        lock (Gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_loadAttempted && IsInstalled)
            {
                _loadAttempted = true;
                try
                {
                    if (new FileInfo(ArchivePath).Length != ArchiveBytes)
                        throw new InvalidDataException("本地模型 ZIP 的大小不匹配。");
                    _activeModel = new LocalMathInkModel(File.ReadAllBytes(ArchivePath));
                }
                catch (Exception ex) when (IsModelError(ex))
                {
                    System.Diagnostics.Trace.TraceWarning("Math ink model could not load: {0}", ex.Message);
                }
            }
            if (_activeModel is null) return [];
            try { return _activeModel.Decode(strokes, cancellationToken); }
            catch (Exception ex) when (IsModelError(ex))
            {
                System.Diagnostics.Trace.TraceWarning("Math ink inference failed: {0}", ex.Message);
                return [];
            }
        }
    }

    private static bool IsModelError(Exception exception)
        => exception is IOException or UnauthorizedAccessException or OnnxRuntimeException
            or DllNotFoundException or BadImageFormatException or TypeInitializationException;

    private static byte[] ReadEntry(ZipArchive archive, string name)
    {
        using var source = archive.Entries.Single(entry => entry.Name == name).Open();
        using var destination = new MemoryStream();
        source.CopyTo(destination);
        return destination.ToArray();
    }

    private sealed record Beam(int[] Tokens, double Score, int Parent = 0)
    {
        public double AverageScore => Score / Math.Max(1, Tokens.Length - (Tokens[^1] == 2 ? 1 : 0));
    }

    private IReadOnlyList<string> Decode(IReadOnlyList<MathInkStroke> strokes, CancellationToken cancellationToken)
    {
        using var encoded = _encoder.Run(new[] { NamedOnnxValue.CreateFromTensor("pixels", Render(strokes)) });
        var cross = encoded.First(result => result.Name == "cross").AsTensor<float>();
        int layers = cross.Dimensions[0], heads = cross.Dimensions[3], headSize = cross.Dimensions[5];
        var past = new DenseTensor<float>([layers, 2, 1, heads, 0, headSize]);
        List<Beam> alive = [new([1], 0)];
        var completed = new List<Beam>();

        for (int step = 0; step < MaximumTokens; step++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var decoded = _decoder.Run(new NamedOnnxValue[] {
                NamedOnnxValue.CreateFromTensor("tokens", new DenseTensor<long>(
                    alive.Select(beam => (long)beam.Tokens[^1]).ToArray(), [alive.Count, 1])),
                NamedOnnxValue.CreateFromTensor("position", new DenseTensor<long>(new long[] { step }, [])),
                NamedOnnxValue.CreateFromTensor("cross", cross),
                NamedOnnxValue.CreateFromTensor("past", past),
            });
            var probabilities = decoded.First(result => result.Name == "logp").AsTensor<float>();
            var candidates = new List<Beam>(alive.Count * BeamWidth);
            for (int parent = 0; parent < alive.Count; parent++)
            {
                int beamIndex = parent;
                var source = alive[parent];
                var best = Enumerable.Range(2, _vocabulary.Length - 2)
                    .Where(token => token != 3)
                    .Select(token => (Token: token, Score: probabilities[beamIndex, token]))
                    .OrderByDescending(candidate => candidate.Score).Take(BeamWidth);
                foreach (var candidate in best)
                    candidates.Add(new([.. source.Tokens, candidate.Token], source.Score + candidate.Score, parent));
            }

            int previousCount = alive.Count;
            alive.Clear();
            foreach (var beam in candidates.OrderByDescending(candidate => candidate.Score))
            {
                if (beam.Tokens[^1] == 2) completed.Add(beam);
                else alive.Add(beam);
                if (alive.Count == BeamWidth) break;
            }
            if (alive.Count == 0 || (completed.Count >= BeamWidth &&
                completed.Max(beam => beam.AverageScore) > alive[0].AverageScore)) break;
            if (step + 1 == MaximumTokens) break;

            var expanded = decoded.First(result => result.Name == "past_out").AsTensor<float>().ToDenseTensor();
            int stride = heads * (step + 1) * headSize;
            past = new DenseTensor<float>([layers, 2, alive.Count, heads, step + 1, headSize]);
            for (int layer = 0; layer < layers * 2; layer++)
            for (int beam = 0; beam < alive.Count; beam++)
            {
                int sourceOffset = (layer * previousCount + alive[beam].Parent) * stride;
                int destinationOffset = (layer * alive.Count + beam) * stride;
                expanded.Buffer.Span.Slice(sourceOffset, stride)
                    .CopyTo(past.Buffer.Span.Slice(destinationOffset, stride));
            }
        }

        return completed.Concat(alive).OrderByDescending(beam => beam.AverageScore)
            .Select(beam => Serialize(beam.Tokens.Skip(1).Where(token => token != 2).Select(token => _vocabulary[token])))
            .Where(latex => latex.Length > 0).Distinct().Take(BeamWidth).ToArray();
    }

    private static string Serialize(IEnumerable<string> tokens)
    {
        var latex = new StringBuilder();
        bool previousWasControlWord = false;
        foreach (string token in tokens)
        {
            if (previousWasControlWord && char.IsAsciiLetter(token[0])) latex.Append(' ');
            latex.Append(token);
            previousWasControlWord = token.Length > 1 && token[0] == '\\' && token.Skip(1).All(char.IsAsciiLetter);
        }
        return latex.ToString();
    }

    private static DenseTensor<float> Render(IReadOnlyList<MathInkStroke> strokes)
    {
        const int margin = 6;
        const double radius = 1.2;
        InkBounds bounds = strokes.Aggregate(InkBounds.Empty, (combined, stroke) => combined.Union(stroke.Bounds));
        double[] sizes = strokes.Where(stroke => stroke.Points.Count > 1)
            .Select(stroke => Math.Max(stroke.Bounds.Width, stroke.Bounds.Height)).Order().ToArray();
        double median = sizes.Length == 0 ? 1 : (sizes[(sizes.Length - 1) / 2] + sizes[sizes.Length / 2]) / 2;
        double width = Math.Max(bounds.Width, 1e-6), height = Math.Max(bounds.Height, 1e-6);
        double scale = Math.Min(28 / Math.Max(median, 1e-6), Math.Min(1268 / width, 244 / height));
        int columns = (int)Math.Ceiling(width * scale) + 2 * margin;
        int rows = Math.Max(32, (int)Math.Ceiling(height * scale) + 2 * margin);
        double yOffset = (rows - height * scale) / 2;
        var pixels = new float[rows * columns];
        foreach (var stroke in strokes)
        {
            var previous = Project(stroke.Start);
            for (int index = Math.Min(1, stroke.Points.Count - 1); index < stroke.Points.Count; index++)
            {
                var current = Project(stroke.Points[index]);
                double dx = current.X - previous.X, dy = current.Y - previous.Y;
                double lengthSquared = dx * dx + dy * dy;
                int left = Math.Max(0, (int)Math.Floor(Math.Min(previous.X, current.X) - radius - 1));
                int right = Math.Min(columns - 1, (int)Math.Ceiling(Math.Max(previous.X, current.X) + radius + 1));
                int top = Math.Max(0, (int)Math.Floor(Math.Min(previous.Y, current.Y) - radius - 1));
                int bottom = Math.Min(rows - 1, (int)Math.Ceiling(Math.Max(previous.Y, current.Y) + radius + 1));
                for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                {
                    double px = x + .5 - previous.X, py = y + .5 - previous.Y;
                    double fraction = lengthSquared == 0 ? 0 : Math.Clamp((px * dx + py * dy) / lengthSquared, 0, 1);
                    double ex = px - fraction * dx, ey = py - fraction * dy;
                    float coverage = (float)Math.Min(1, radius + .5 - Math.Sqrt(ex * ex + ey * ey));
                    int pixel = y * columns + x;
                    if (coverage > pixels[pixel]) pixels[pixel] = coverage;
                }
                previous = current;
            }
        }
        return new DenseTensor<float>(pixels, [1, 1, rows, columns]);

        InkSample Project(InkSample point) =>
            new((point.X - bounds.Left) * scale + margin, (point.Y - bounds.Top) * scale + yOffset);
    }

    public void Dispose()
    {
        _decoder.Dispose();
        _encoder.Dispose();
    }
}
