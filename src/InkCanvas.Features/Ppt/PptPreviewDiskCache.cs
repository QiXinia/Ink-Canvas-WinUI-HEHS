using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace InkCanvas.Features.Ppt;

internal sealed class PptPreviewDiskCache(string directory)
{
    private const int MaxImageBytes = 2 * 1024 * 1024;
    private const int HeaderBytes = 4 + 32;
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);
    private int _writesUntilTrim;

    public static string Revision(PptPresentationInfo presentation)
    {
        if (!presentation.IsSavedForPreview || !presentation.HasSavedPath) return null;
        try
        {
            string path = presentation.FullName;
            if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
                return null;
            if (new DriveInfo(Path.GetPathRoot(path)!).DriveType != DriveType.Fixed) return null;
            var file = new FileInfo(path);
            if (!file.Exists) return null;
            string identity = FormattableString.Invariant(
                $"png-v1\n{file.FullName}\n{file.Length}\n{file.LastWriteTimeUtc.Ticks}\n{presentation.ApplicationProgId}\n{presentation.SlideCount}");
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        }
        catch (Exception ex) when (IsCacheError(ex)) { return null; }
    }

    private string PagePath(string revision, int index) => Path.Combine(directory, $"{revision}-{index}.preview");

    public PptSlidePreviewPage Read(string revision, int index, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string path = PagePath(revision, index);
        try
        {
            if (File.GetLastWriteTimeUtc(path) < DateTime.UtcNow - MaxAge) return null;
            using var stream = File.OpenRead(path);
            if (stream.Length is <= HeaderBytes or > HeaderBytes + MaxImageBytes) return null;
            Span<byte> header = stackalloc byte[HeaderBytes];
            stream.ReadExactly(header);
            byte[] png = new byte[stream.Length - HeaderBytes];
            stream.ReadExactly(png);
            int slideId = BinaryPrimitives.ReadInt32LittleEndian(header);
            if (slideId <= 0 || !IsPreviewPng(png) || !SHA256.HashData(png).AsSpan().SequenceEqual(header[4..])) return null;
            return new(new(slideId, index, "", null, null, null), png) { IsSavedRevision = true };
        }
        catch (Exception ex) when (IsCacheError(ex)) { return null; }
    }

    public void Write(string revision, PptSlidePreviewPage page, CancellationToken token)
    {
        if (!page.IsSavedRevision || !IsPreviewPng(page.Image)) return;
        string path = PagePath(revision, page.Slide.Index);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(directory);
            Span<byte> header = stackalloc byte[HeaderBytes];
            BinaryPrimitives.WriteInt32LittleEndian(header, page.Slide.SlideId);
            SHA256.HashData(page.Image, header[4..]);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(header);
                stream.Write(page.Image);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
            if (_writesUntilTrim-- <= 0)
            {
                _writesUntilTrim = 15;
                Trim();
            }
        }
        catch (Exception ex) when (IsCacheError(ex)) { }
        finally { DeleteIfPossible(temporary); }
    }

    private void Trim()
    {
        long bytes = 0;
        DateTime cutoff = DateTime.UtcNow - MaxAge;
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.preview").OrderByDescending(file => file.LastWriteTimeUtc))
        {
            bytes += file.Length;
            if (file.LastWriteTimeUtc < cutoff || bytes > 256L * 1024 * 1024) DeleteIfPossible(file.FullName);
        }
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.preview.*.tmp"))
            if (file.LastWriteTimeUtc < cutoff) DeleteIfPossible(file.FullName);
    }

    private static bool IsPreviewPng(ReadOnlySpan<byte> image)
        => image.Length is >= 57 and <= MaxImageBytes
            && image[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
            && image.Slice(8, 4).SequenceEqual("\0\0\0\r"u8) && image.Slice(12, 4).SequenceEqual("IHDR"u8)
            && BinaryPrimitives.ReadUInt32BigEndian(image[16..]) is > 0 and <= 1024
            && BinaryPrimitives.ReadUInt32BigEndian(image[20..]) is > 0 and <= 1024
            && image.Slice(image.Length - 12, 8).SequenceEqual("\0\0\0\0IEND"u8);

    private static bool IsCacheError(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    private static void DeleteIfPossible(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (IsCacheError(ex)) { }
    }
}
