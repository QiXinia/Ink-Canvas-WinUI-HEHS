using System.Buffers;
using System.IO.Compression;
using System.Text;
using InkCanvas.Core.Localization;
using InkCanvas.Features.Board;
using MessagePack;
using Windows.Graphics.Imaging;

namespace InkCanvas.Modules.FormatCompatibility;

internal sealed partial class UInkFormat
{
    private const int MaxResources = 2048;
    private static readonly object SaveGate = new();

    private static void Publish(string path, string temporary, Dictionary<string, byte[]> resources, CancellationToken token)
    {
        lock (SaveGate)
        {
            string sidecar = path + CompanionFileSuffix;
            string staging = temporary + CompanionFileSuffix;
            try
            {
                if (resources.Count > 0)
                {
                    using (var existing = new ResourceReader(sidecar, token))
                    using (var merged = ZipFile.Open(staging, ZipArchiveMode.Create))
                    {
                        long bytes = resources.Values.Sum(data => (long)data.Length);
                        int files = resources.Count;
                        foreach (var (name, data) in resources) AddEntry(merged, name, data);
                        foreach (var name in existing.Paths)
                        {
                            if (resources.ContainsKey(name) || existing.ReadBytes(name) is not { } data) continue;
                            if (++files > MaxResources || (bytes += data.Length) > MaxBytes)
                                throw new InvalidDataException(Loc.T("modules.other.formatCompatibility.errors.mediaBudget"));
                            AddEntry(merged, name, data);
                        }
                    }
                    token.ThrowIfCancellationRequested();
                    File.Move(staging, sidecar, overwrite: true);
                }
                token.ThrowIfCancellationRequested();
                File.Move(temporary, path, overwrite: true);
            }
            finally { File.Delete(staging); }
        }
    }

    private static void AddEntry(ZipArchive archive, string path, byte[] data)
    {
        using var target = archive.CreateEntry(path, CompressionLevel.NoCompression).Open();
        target.Write(data);
    }

    private static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 512 || path.Any(char.IsControl) ||
            path.Contains('\\') || path.Contains(':') || path.Split('/').Any(segment => segment is "" or "." or "..")) return null;
        return path.Normalize(NormalizationForm.FormC);
    }

    private static string RasterExtension(string mime) => mime?.ToLowerInvariant() switch
    {
        "image/png" => ".png",
        "image/jpeg" => ".jpg",
        "image/gif" => ".gif",
        "image/bmp" => ".bmp",
        "image/webp" => ".webp",
        _ => null
    };

    private static bool MatchesSignature(ReadOnlySpan<byte> data, string extension) => extension switch
    {
        ".png" => data.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
        ".jpg" => data.StartsWith(new byte[] { 255, 216, 255 }),
        ".gif" => data.StartsWith("GIF87a"u8) || data.StartsWith("GIF89a"u8),
        ".bmp" => data.StartsWith("BM"u8),
        ".webp" => data.Length >= 12 && data.StartsWith("RIFF"u8) && data[8..].StartsWith("WEBP"u8),
        _ => false
    };

    private sealed class ResourceReader : IDisposable
    {
        private readonly ZipArchive _archive;
        private readonly Dictionary<string, ZipArchiveEntry> _entries = new(StringComparer.Ordinal);
        private readonly Dictionary<string, byte[]> _cache = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (uint Width, uint Height)> _dimensions = new(StringComparer.Ordinal);
        private readonly CancellationToken _token;
        private long _bytes;

        public ResourceReader(string path, CancellationToken token)
        {
            _token = token;
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length > MaxBytes + 2 * 1024 * 1024) return;
                _archive = ZipFile.OpenRead(path);
                if (_archive.Entries.Count > MaxResources) return;
                foreach (var entry in _archive.Entries)
                {
                    if (NormalizePath(entry.FullName) is not { } name) continue;
                    if (!_entries.TryAdd(name, entry)) _entries[name] = null;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                _entries.Clear();
            }
        }

        public IEnumerable<string> Paths => _entries.Keys;

        public byte[] ReadBytes(string name)
        {
            if (_cache.TryGetValue(name, out var cached)) return cached;
            if (!_entries.TryGetValue(name, out var entry) || entry is null || entry.Length is <= 0 or > MaxImageBytes ||
                entry.Length + _bytes > MaxBytes || entry.CompressedLength <= 0 || entry.Length > entry.CompressedLength * 250) return null;
            try
            {
                _token.ThrowIfCancellationRequested();
                var data = new byte[(int)entry.Length];
                using var stream = entry.Open();
                stream.ReadExactly(data);
                if (stream.ReadByte() != -1) return null;
                _bytes += data.Length;
                _cache.Add(name, data);
                return data;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { return null; }
        }

        public BoardImageAsset Read(Dictionary<string, ReadOnlySequence<byte>> fields, long order)
        {
            var mime = String(fields, "mimeType");
            var extension = RasterExtension(mime);
            var name = NormalizePath(String(fields, "path"));
            float width = Number(fields, "width"), height = Number(fields, "height");
            if (width <= 0 || height <= 0 || name is null || extension is null ||
                ReadBytes(name) is not { } data || !MatchesSignature(data, extension)) return null;
            var image = new BoardImageAsset
            {
                Name = Path.GetFileName(name), ContentType = mime, Data = data,
                Width = width, Height = height, LayerOrder = order, Opacity = Math.Clamp(Number(fields, "opacity", 1), 0, 1)
            };
            if (fields.TryGetValue("transform", out var raw))
            {
                var reader = new MessagePackReader(raw);
                if (reader.ReadArrayHeader() == 6)
                {
                    var matrix = new float[6];
                    for (int i = 0; i < matrix.Length; i++) matrix[i] = reader.ReadSingle();
                    if (matrix.All(value => float.IsFinite(value) && MathF.Abs(value) <= 1e8f)) image.Transform = matrix;
                }
            }
            try
            {
                int fit = Integer(fields, "fit");
                var crop = Map(fields, "crop");
                if (fit == 0 && crop is null) return image;
                return AdjustFrame(name, image, fit, crop) ? image : null;
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidDataException or ArgumentException)
            {
                return null;
            }
        }

        private bool AdjustFrame(string name, BoardImageAsset image, int fit, Dictionary<string, ReadOnlySequence<byte>> crop)
        {
            using var input = new MemoryStream(image.Data, writable: false);
            using var stream = input.AsRandomAccessStream();
            var decoder = BitmapDecoder.CreateAsync(stream).AsTask(_token).GetAwaiter().GetResult();
            if (!_dimensions.TryGetValue(name, out var size))
            {
                size = (decoder.PixelWidth, decoder.PixelHeight);
                if (size.Width is 0 or > 16384 || size.Height is 0 or > 16384 || (long)size.Width * size.Height > 32_000_000) return false;
                _dimensions.Add(name, size);
            }
            float left = 0, top = 0, width = size.Width, height = size.Height;
            if (crop is not null)
            {
                float minX = Number(crop, "x"), minY = Number(crop, "y");
                float maxX = Math.Min(width, minX + Number(crop, "width"));
                float maxY = Math.Min(height, minY + Number(crop, "height"));
                minX = Math.Max(0, minX); minY = Math.Max(0, minY);
                if (maxX > minX && maxY > minY) (left, top, width, height) = (minX, minY, maxX - minX, maxY - minY);
            }
            if (fit == 1)
            {
                float scale = Math.Min(image.Width / width, image.Height / height);
                image.Left = (image.Width - width * scale) / 2;
                image.Top = (image.Height - height * scale) / 2;
                image.Width = width * scale; image.Height = height * scale;
            }
            else if (fit == 2)
            {
                float scale = Math.Max(image.Width / width, image.Height / height);
                float visibleWidth = image.Width / scale, visibleHeight = image.Height / scale;
                left += (width - visibleWidth) / 2; top += (height - visibleHeight) / 2;
                width = visibleWidth; height = visibleHeight;
            }
            else if (fit == 3)
            {
                width = image.Width = Math.Min(width, image.Width);
                height = image.Height = Math.Min(height, image.Height);
            }
            if (left == 0 && top == 0 && width == size.Width && height == size.Height) return true;
            uint x = Math.Min(size.Width - 1, (uint)MathF.Floor(left));
            uint y = Math.Min(size.Height - 1, (uint)MathF.Floor(top));
            uint right = Math.Clamp((uint)MathF.Ceiling(left + width), x + 1, size.Width);
            uint bottom = Math.Clamp((uint)MathF.Ceiling(top + height), y + 1, size.Height);
            if ((long)(right - x) * (bottom - y) > 8_000_000) return false;
            var transform = new BitmapTransform { Bounds = new BitmapBounds { X = x, Y = y, Width = right - x, Height = bottom - y } };
            using var bitmap = decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask(_token).GetAwaiter().GetResult();
            using var output = new MemoryStream();
            using var encoded = output.AsRandomAccessStream();
            var encoder = BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, encoded).AsTask(_token).GetAwaiter().GetResult();
            encoder.SetSoftwareBitmap(bitmap);
            encoder.FlushAsync().AsTask(_token).GetAwaiter().GetResult();
            if (output.Length is <= 0 or > MaxImageBytes || _bytes + output.Length > MaxBytes) return false;
            _bytes += output.Length;
            image.Data = output.ToArray();
            image.ContentType = "image/png";
            return true;
        }

        public void Dispose() => _archive?.Dispose();
    }
}
