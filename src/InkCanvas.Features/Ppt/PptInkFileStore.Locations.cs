using InkCanvas.Core.Diagnostics;
using InkCanvas.Features.Persistence;
using System.Globalization;

namespace InkCanvas.Features.Ppt;

public sealed partial class PptInkFileStore
{
    private const string SlideIndexName = "SlideIndex.json";
    private const string PresentationsFolder = "Auto Saved - Presentations";
    private static readonly string SessionId = Guid.NewGuid().ToString("N");

    /// <summary>Only persisted locations establish identity. COM handles can change or be reused.</summary>
    public static bool SameLocation(PptPresentationInfo a, PptPresentationInfo b) =>
        Location(a) is string first && first == Location(b);

    private static string Location(PptPresentationInfo presentation)
    {
        if (presentation?.HasSavedPath != true || string.IsNullOrWhiteSpace(presentation.FullName)) return null;
        string fullName = presentation.FullName.Trim();
        if (Path.IsPathFullyQualified(fullName)) return PresentationIdentity.NormalizePath(fullName);
        if (!Uri.TryCreate(fullName, UriKind.Absolute, out Uri uri)) return null;
        if (uri.IsFile && Path.IsPathFullyQualified(uri.LocalPath))
            return PresentationIdentity.NormalizePath(uri.LocalPath);
        // SharePoint/OneDrive links can have case-sensitive paths and document IDs in the
        // query string. Discard fragments (slide positions), not the whole query string.
        return uri.Scheme is "http" or "https"
            ? uri.GetComponents(UriComponents.HttpRequestUrl, UriFormat.UriEscaped)
            : null;
    }

    /// <summary>Public so the shell's backups, index, thumbnails and session all use one scope.</summary>
    public string GetPresentationDirectory(PptPresentationInfo presentation)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        string location = Location(presentation);
        // BuildKey also fingerprints file size and write time, which change on an ordinary
        // save. Ink follows the *location* across edits, not a particular file revision.
        string key = PresentationIdentity.Hash(location ??
            $"{SessionId}|{presentation.ApplicationProgId}|{presentation.Identity}|{presentation.Name}");
        // COM may present a different caption (for example, with a hidden extension)
        // after reconnecting. Keep captions in the UI and derive a stable local filename.
        string leaf = SafeFilePart(location is not null && Path.IsPathFullyQualified(location)
            ? Path.GetFileName(location) : presentation.Name);
        // Leave room for a count and a backup suffix in the same NTFS file name.
        if (leaf.Length > 192) leaf = leaf[..(char.IsHighSurrogate(leaf[191]) ? 191 : 192)];
        string directory = Path.Combine(_root, PresentationsFolder, location is null ? "unsaved" : "by-location",
            key, $"{leaf}_{Math.Max(0, presentation.SlideCount)}");
        PptArchiveFiles.CheckPath(directory);
        PptArchiveFiles.CheckEntry(Path.Combine(directory, SlideIndexName));
        return directory;
    }

    private static bool TryParseSlideCount(string candidate, string prefix, out int count)
    {
        string leaf = Path.GetFileName(candidate);
        count = 0;
        return leaf.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(leaf.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out count);
    }

    /// <summary>
    /// Old flat folders carry a name/count and sometimes a connection-local COM handle, but
    /// no durable path. Only the user can attribute one to a document. Never consult these
    /// folders from automatic load, slide prefetch, clear, migration, or save.
    /// </summary>
    public IReadOnlyList<string> FindLegacyDirectories(PptPresentationInfo presentation)
    {
        var matches = new List<(string Path, int Count, DateTime LastWriteUtc)>();
        try
        {
            string location = Location(presentation);
            if (location is null) return Array.Empty<string>();
            string parent = Path.Combine(_root, PresentationsFolder);
            PptArchiveFiles.CheckPath(parent);
            if (!Directory.Exists(parent) || Directory.Exists(GetPresentationDirectory(presentation)))
                return Array.Empty<string>();
            string prefix = SafeFilePart(presentation.Name) + "_";
            string filePrefix = Path.IsPathFullyQualified(location)
                ? SafeFilePart(Path.GetFileName(location)) + "_" : prefix;
            foreach (string candidate in Directory.EnumerateDirectories(parent))
            {
                if (!TryParseSlideCount(candidate, prefix, out int count) &&
                    !TryParseSlideCount(candidate, filePrefix, out count)) continue;
                try
                {
                    PptArchiveFiles.CheckEntry(candidate);
                    if (ArchiveFiles(candidate).Length == 0) continue;
                    matches.Add((candidate, count, Directory.GetLastWriteTimeUtc(candidate)));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    FileLog.WriteLogToFile($"PPT ink legacy folder skipped: {ex.Message}", LogType.Info);
                }
            }
        }
        catch (Exception ex)
        {
            // Discovery is optional. Never prevent a scoped session from opening because
            // an obsolete archive path cannot be enumerated or its metadata is malformed.
            FileLog.WriteLogToFile($"PPT ink legacy search failed: {ex.Message}", LogType.Info);
            return Array.Empty<string>();
        }
        return matches.OrderByDescending(item => item.Count == presentation.SlideCount)
            .ThenByDescending(item => item.LastWriteUtc)
            .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .Select(item => item.Path).ToArray();
    }

    /// <summary>Imports an explicitly chosen flat archive once, preserving its original and all existing scoped data.</summary>
    public bool ImportLegacyDirectory(PptPresentationInfo presentation, string source)
    {
        using var prepared = PrepareLegacyImport(presentation, source);
        return prepared?.Commit() == true;
    }

    /// <summary>Copy on a worker. The caller commits only after confirming the same presentation is still active.</summary>
    public LegacyPresentationImport PrepareLegacyImport(PptPresentationInfo presentation, string source)
    {
        if (string.IsNullOrWhiteSpace(source) || !Path.IsPathFullyQualified(source)) return null;
        LegacyPresentationImport prepared = null;
        try
        {
            string requested = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
            string selected = FindLegacyDirectories(presentation)
                .FirstOrDefault(path => path.Equals(requested, StringComparison.OrdinalIgnoreCase));
            if (selected is null) return null;
            string target = GetPresentationDirectory(presentation);
            PptArchiveFiles.CheckPath(selected);
            string[] files = ArchiveFiles(selected);
            if (files.Length == 0) return null;
            prepared = new LegacyPresentationImport(target, () => GetPresentationDirectory(presentation));
            foreach (string file in files) CopyArchiveFile(file, prepared.Staging, target);
            if (!Directory.EnumerateFiles(prepared.Staging).Any())
            {
                prepared.Dispose();
                return null;
            }
            return prepared;
        }
        catch (Exception ex)
        {
            prepared?.Dispose();
            FileLog.WriteLogToFile($"PPT ink legacy import failed: {ex.Message}", LogType.Info);
            return null;
        }
    }

    // Materialize and check the complete set *before* copying any files. A legacy folder
    // can contain unrelated user files, backups, or directory links.
    private static string[] ArchiveFiles(string directory)
    {
        var files = new List<string>();
        foreach (FileSystemInfo item in new DirectoryInfo(directory).EnumerateFileSystemInfos())
        {
            if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"课件存档包含链接：{item.Name}");
            if (item is not FileInfo file) continue;
            if (file.Extension.Equals(InkFileStore.Extension, StringComparison.OrdinalIgnoreCase) ||
                file.Extension.Equals(".icstk", StringComparison.OrdinalIgnoreCase) ||
                file.Extension.Equals(".icart", StringComparison.OrdinalIgnoreCase) ||
                file.Name.Equals(ManifestName, StringComparison.OrdinalIgnoreCase) ||
                file.Name.Equals(PositionName, StringComparison.OrdinalIgnoreCase) ||
                file.Name.Equals(SlideIndexName, StringComparison.OrdinalIgnoreCase) ||
                (file.Name.StartsWith("thumb-", StringComparison.OrdinalIgnoreCase) &&
                    file.Extension.Equals(".png", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(Path.GetFileNameWithoutExtension(file.Name).AsSpan(6), out int id) && id > 0))
                files.Add(file.FullName);
        }
        return files.ToArray();
    }

    private static void CopyArchiveFile(string source, string directory, string publishedDirectory)
    {
        string name = Path.GetFileName(source);
        string destination = Path.Combine(directory, name);
        PptArchiveFiles.CheckEntry(source);
        if (name.Equals(SlideIndexName, StringComparison.OrdinalIgnoreCase))
        {
            // Old thumbnail paths are absolute, possibly pointing to an unrelated archive
            // or a network location. A copied index may refer only to the local copy.
            var index = SlideContentIndex.Deserialize(File.ReadAllText(source));
            if (index is null) return;
            foreach (var slide in index.Slides)
            {
                if (slide is null) continue;
                string thumbnail = $"thumb-{slide.SlideId}.png";
                slide.ThumbnailPath = slide.SlideId > 0 && File.Exists(Path.Combine(Path.GetDirectoryName(source), thumbnail))
                    ? Path.Combine(publishedDirectory, thumbnail) : "";
            }
            using var writer = new StreamWriter(new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None));
            writer.Write(index.Serialize());
            return;
        }
        // A read-only source remains untouched. The new copy must accept future annotations.
        PptArchiveFiles.CopyNew(source, destination);
    }
}

/// <summary>
/// A staged legacy archive. Commit is a single same-volume directory rename. Disposal
/// without commit discards only this operation's private copy, even after a deck switch.
/// </summary>
public sealed class LegacyPresentationImport : IDisposable
{
    private readonly string _target;
    private readonly Func<string> _resolveTarget;
    private readonly object _gate = new();
    internal string Staging { get; private set; }

    internal LegacyPresentationImport(string target, Func<string> resolveTarget)
    {
        _target = target;
        _resolveTarget = resolveTarget;
        Staging = PptArchiveFiles.CreateStage(target);
    }

    public bool Commit()
    {
        lock (_gate)
        {
            if (Staging is null) return false;
            try
            {
                if (!string.Equals(_target, _resolveTarget(), StringComparison.OrdinalIgnoreCase) ||
                    Directory.Exists(_target)) return false;
                PptArchiveFiles.CheckEntry(Staging);
                Directory.Move(Staging, _target);
                Staging = null;
                return true;
            }
            catch (Exception ex)
            {
                FileLog.WriteLogToFile($"PPT ink import publish failed: {ex.Message}", LogType.Info);
                return false;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (Staging is null) return;
            try { StorageFiles.DeleteDirectory(Staging); }
            catch (Exception ex) { FileLog.WriteLogToFile($"PPT ink staging cleanup failed: {ex.Message}", LogType.Info); }
            Staging = null;
        }
    }
}
