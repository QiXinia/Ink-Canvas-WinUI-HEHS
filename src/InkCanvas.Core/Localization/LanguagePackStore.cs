using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace InkCanvas.Core.Localization;

/// <summary>
/// Discovers, validates, imports and removes data-only language packs.
/// <para>
/// Bundled packs live in <c>appDirectory</c> (read-only); user packs live in
/// <c>userDirectory</c> and are keyed by manifest id. Import accepts a directory or a
/// <c>.iclang</c>/<c>.zip</c> archive, extracts only <c>langpack.json</c> and the strings file
/// declared by that manifest, validates them, and moves the result into the user directory.
/// </para>
/// </summary>
public sealed class LanguagePackStore
{
    private readonly string _appDirectory;
    private readonly string _userDirectory;
    private readonly IReadOnlySet<string> _supportedLocales;
    private readonly IReadOnlyDictionary<string, string> _baseline;

    /// <summary>
    /// Creates a store without locale membership or baseline enforcement. Prefer the overload
    /// that supplies both; the host wires the real locale set and en-US baseline here.
    /// </summary>
    public LanguagePackStore(string appDirectory, string userDirectory)
        : this(appDirectory, userDirectory, null, null)
    {
    }

    /// <summary>
    /// Creates a store with the host's supported locale tags and en-US baseline.
    /// </summary>
    /// <param name="supportedLocales">Locale tags accepted by the host; <c>null</c> skips membership checking.</param>
    /// <param name="baseline">en-US string table used to validate key sets and placeholders; <c>null</c> skips it.</param>
    public LanguagePackStore(
        string appDirectory,
        string userDirectory,
        IReadOnlySet<string> supportedLocales,
        IReadOnlyDictionary<string, string> baseline = null)
    {
        if (string.IsNullOrWhiteSpace(userDirectory))
        {
            throw new ArgumentException("User language pack directory is required.", nameof(userDirectory));
        }

        _appDirectory = Path.GetFullPath(string.IsNullOrWhiteSpace(appDirectory) ? AppContext.BaseDirectory : appDirectory);
        _userDirectory = Path.GetFullPath(userDirectory);
        _supportedLocales = supportedLocales;
        _baseline = baseline;
    }

    /// <summary>
    /// Scans the bundled directory first, then the user directory. For the same locale the
    /// higher version wins (user wins a tie). The result is ordered by locale for stable UI.
    /// </summary>
    public IReadOnlyList<LanguagePack> Discover()
    {
        var byLocale = new Dictionary<string, LanguagePack>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in new[] { _appDirectory, _userDirectory })
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            string[] directories;
            try
            {
                directories = Directory.GetDirectories(root);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (string directory in directories)
            {
                if (ShouldSkipDirectory(directory) || IsReparsePoint(directory))
                {
                    continue;
                }

                LanguagePack pack = TryReadPack(directory);
                if (pack is null)
                {
                    continue;
                }

                string manifestError;
                try
                {
                    manifestError = LanguagePackValidator.ValidateManifest(pack, _supportedLocales);
                }
                catch (Exception ex) when (IsExpected(ex))
                {
                    // The manifest may disappear or become unreadable between the first read
                    // in TryReadPack and the validation re-read. A single unreadable pack must
                    // not abort discovery (or startup), so treat it as absent and keep scanning.
                    continue;
                }

                if (manifestError is not null)
                {
                    continue;
                }

                if (!byLocale.TryGetValue(pack.Locale, out LanguagePack existing)
                    || CompareVersions(pack.Version, existing.Version) >= 0)
                {
                    byLocale[pack.Locale] = pack;
                }
            }
        }

        return byLocale.Values
            .OrderBy(pack => pack.Locale, StringComparer.OrdinalIgnoreCase)
            .ThenBy(pack => pack.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// Imports a directory or <c>.iclang</c>/<c>.zip</c> archive into the user directory.
    /// Returns <c>null</c> on success, otherwise a human-readable reason.
    /// </summary>
    public string Import(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return "Language pack source path is empty.";
        }

        string full;
        try
        {
            full = Path.GetFullPath(sourcePath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "Language pack source path is invalid.";
        }

        string staging = null;
        try
        {
            if (Directory.Exists(full))
            {
                staging = CreateStagingDirectory();
                CopyPackFromDirectory(full, staging);
            }
            else if (File.Exists(full))
            {
                string extension = Path.GetExtension(full);
                if (!extension.Equals(".iclang", StringComparison.OrdinalIgnoreCase)
                    && !extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    return "Language pack archive must use the .iclang or .zip extension.";
                }

                staging = CreateStagingDirectory();
                ExtractPackFromArchive(full, staging);
            }
            else
            {
                return "Language pack source does not exist.";
            }

            string error = ValidateStaged(staging);
            if (error is not null)
            {
                return error;
            }

            LanguagePackManifest manifest = LanguagePackValidator.ReadManifest(staging);
            Install(staging, manifest.Id);
            staging = null;
            return null;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return ex.Message;
        }
        finally
        {
            if (staging is not null)
            {
                TryDelete(staging);
            }
        }
    }

    /// <summary>
    /// Removes a user-installed pack by manifest id. Bundled app packs are never touched.
    /// </summary>
    public void Remove(string packId)
    {
        if (!LanguagePackValidator.IsValidPackId(packId))
        {
            throw new ArgumentException("Invalid language pack id.", nameof(packId));
        }

        if (!Directory.Exists(_userDirectory))
        {
            return;
        }

        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string direct = Path.GetFullPath(Path.Combine(_userDirectory, packId));
        if (IsInsideUserDirectory(direct) && Directory.Exists(direct))
        {
            targets.Add(direct);
        }

        string[] children;
        try
        {
            children = Directory.GetDirectories(_userDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            children = Array.Empty<string>();
        }

        foreach (string child in children)
        {
            if (IsReparsePoint(child))
            {
                continue;
            }

            try
            {
                LanguagePackManifest manifest = LanguagePackValidator.ReadManifest(child);
                if (string.Equals(manifest.Id, packId, StringComparison.Ordinal))
                {
                    targets.Add(Path.GetFullPath(child));
                }
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                // A corrupt user pack cannot be matched by manifest id; leave it for diagnostics.
            }
        }

        foreach (string target in targets)
        {
            if (IsInsideUserDirectory(target)
                && !target.Equals(_appDirectory, StringComparison.OrdinalIgnoreCase)
                && !IsReparsePoint(target)
                && Directory.Exists(target))
            {
                Directory.Delete(target, true);
            }
        }
    }

    /// <summary>Loads the flat string table declared by <paramref name="pack"/>'s manifest.</summary>
    public IReadOnlyDictionary<string, string> LoadStrings(LanguagePack pack)
    {
        if (pack is null)
        {
            throw new ArgumentNullException(nameof(pack));
        }

        string directory = Path.GetFullPath(pack.Directory);
        LanguagePackManifest manifest = LanguagePackValidator.ReadManifest(directory);
        string path = LanguagePackValidator.ResolveInside(directory, manifest.Strings, ".json");
        return LanguagePackValidator.ReadStringsFile(path);
    }

    private void CopyPackFromDirectory(string source, string staging)
    {
        if (IsReparsePoint(source))
        {
            throw new InvalidDataException("Language pack directory cannot be a reparse point.");
        }

        LanguagePackManifest manifest = LanguagePackValidator.ReadManifest(source);
        string manifestSource = LanguagePackValidator.ResolveInside(source, LanguagePackValidator.ManifestFileName);
        string stringsSource = LanguagePackValidator.ResolveInside(source, manifest.Strings, ".json");

        string manifestTarget = LanguagePackValidator.ResolveInside(staging, LanguagePackValidator.ManifestFileName);
        string stringsTarget = LanguagePackValidator.ResolveInside(staging, manifest.Strings, ".json");

        long total = CopyFileLimited(manifestSource, manifestTarget);
        total += CopyFileLimited(stringsSource, stringsTarget);
        if (total > LanguagePackValidator.MaxPackBytes)
        {
            throw new InvalidDataException("Language pack files exceed 4 MiB.");
        }
    }

    private static void ExtractPackFromArchive(string archivePath, string staging)
    {
        using ZipArchive archive = ZipFile.OpenRead(archivePath);
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string name = entry.FullName.Replace('\\', '/');
            if (name.EndsWith('/'))
            {
                continue;
            }

            if (!entries.TryAdd(name, entry))
            {
                throw new InvalidDataException("Language pack archive contains duplicate paths.");
            }
        }

        string[] manifests = entries.Keys
            .Where(name => string.Equals(Path.GetFileName(name), LanguagePackValidator.ManifestFileName, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (manifests.Length == 0)
        {
            throw new InvalidDataException("Language pack archive is missing langpack.json.");
        }

        if (manifests.Length > 1)
        {
            throw new InvalidDataException("Language pack archive contains multiple langpack.json files.");
        }

        string manifestEntryName = manifests[0];
        int separator = manifestEntryName.LastIndexOf('/');
        string prefix = separator < 0 ? string.Empty : manifestEntryName[..(separator + 1)];

        ZipArchiveEntry manifestEntry = entries[manifestEntryName];
        LanguagePackManifest manifest = LanguagePackValidator.ParseManifest(ReadEntryText(manifestEntry));

        // Resolve the declared strings target before touching the archive, so a path escape
        // is rejected before any other entry is considered.
        string stringsTarget = LanguagePackValidator.ResolveInside(staging, manifest.Strings, ".json");
        string stringsEntryName = prefix + manifest.Strings.Replace('\\', '/');
        if (!entries.TryGetValue(stringsEntryName, out ZipArchiveEntry stringsEntry))
        {
            throw new InvalidDataException("Language pack archive is missing the declared strings file.");
        }

        string manifestTarget = LanguagePackValidator.ResolveInside(staging, LanguagePackValidator.ManifestFileName);
        long total = WriteEntry(manifestEntry, manifestTarget);
        total += WriteEntry(stringsEntry, stringsTarget);
        if (total > LanguagePackValidator.MaxPackBytes)
        {
            throw new InvalidDataException("Language pack files exceed 4 MiB.");
        }
    }

    private string ValidateStaged(string staging)
    {
        LanguagePackManifest manifest;
        try
        {
            manifest = LanguagePackValidator.ReadManifest(staging);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return ex.Message;
        }

        var pack = new LanguagePack(
            manifest.Id,
            manifest.Name,
            manifest.Locale,
            manifest.Version,
            manifest.ApiVersion,
            Path.GetFullPath(staging));

        string error = LanguagePackValidator.ValidateManifest(pack, _supportedLocales);
        if (error is not null)
        {
            return error;
        }

        try
        {
            long total = 0;
            foreach (string file in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
            {
                total += new FileInfo(file).Length;
                if (total > LanguagePackValidator.MaxPackBytes)
                {
                    return "Language pack files exceed 4 MiB.";
                }
            }
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return ex.Message;
        }

        IReadOnlyDictionary<string, string> strings;
        try
        {
            strings = LanguagePackValidator.ReadStringsFile(
                LanguagePackValidator.ResolveInside(staging, manifest.Strings, ".json"));
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return ex.Message;
        }

        if (_baseline is not null)
        {
            IReadOnlyList<string> errors = LanguagePackValidator.ValidateStrings(strings, _baseline);
            if (errors.Count > 0)
            {
                return "Language pack strings do not match the baseline: " + string.Join(", ", errors);
            }
        }

        return null;
    }

    private void Install(string staging, string packId)
    {
        if (!LanguagePackValidator.IsValidPackId(packId))
        {
            throw new InvalidDataException("Language pack id is invalid.");
        }

        Directory.CreateDirectory(_userDirectory);
        string target = Path.GetFullPath(Path.Combine(_userDirectory, packId));
        if (!IsInsideUserDirectory(target))
        {
            throw new InvalidDataException("Language pack id escapes the user directory.");
        }

        string backup = null;
        if (Directory.Exists(target))
        {
            backup = Path.Combine(_userDirectory, ".backup-" + Guid.NewGuid().ToString("N"));
            Directory.Move(target, backup);
        }

        try
        {
            // Same volume as the staging directory, so this move is atomic.
            Directory.Move(staging, target);
        }
        catch
        {
            if (backup is not null && Directory.Exists(backup))
            {
                try { Directory.Move(backup, target); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }

            throw;
        }

        if (backup is not null)
        {
            TryDelete(backup);
        }
    }

    private string CreateStagingDirectory()
    {
        Directory.CreateDirectory(_userDirectory);
        string staging = Path.Combine(_userDirectory, ".staging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        return staging;
    }

    private bool IsInsideUserDirectory(string path)
    {
        string prefix = _userDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? _userDirectory
            : _userDirectory + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static LanguagePack TryReadPack(string directory)
    {
        try
        {
            LanguagePackManifest manifest = LanguagePackValidator.ReadManifest(directory);
            return new LanguagePack(
                manifest.Id,
                manifest.Name,
                manifest.Locale,
                manifest.Version,
                manifest.ApiVersion,
                Path.GetFullPath(directory));
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return null;
        }
    }

    private static int CompareVersions(string left, string right)
    {
        if (Version.TryParse(left, out Version leftVersion) && Version.TryParse(right, out Version rightVersion))
        {
            return leftVersion.CompareTo(rightVersion);
        }

        return string.CompareOrdinal(left, right);
    }

    /// <summary>
    /// Leftover staging and backup directories (and any dot-prefixed directory) can hold a
    /// partial or duplicate pack after a crashed import; never surface them as installed packs.
    /// </summary>
    private static bool ShouldSkipDirectory(string path)
    {
        string name = Path.GetFileName(path);
        return name.StartsWith('.')
            || name.StartsWith("staging-", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("backup-", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            return Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static long CopyFileLimited(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        return Pump(input, output);
    }

    private static long WriteEntry(ZipArchiveEntry entry, string target)
    {
        if (entry.Length > LanguagePackValidator.MaxPackBytes)
        {
            throw new InvalidDataException("Language pack files exceed 4 MiB.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target));
        using Stream input = entry.Open();
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        return Pump(input, output);
    }

    private static long Pump(Stream input, Stream output)
    {
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > LanguagePackValidator.MaxPackBytes)
            {
                throw new InvalidDataException("Language pack files exceed 4 MiB.");
            }

            output.Write(buffer, 0, read);
        }

        return total;
    }

    private static string ReadEntryText(ZipArchiveEntry entry)
    {
        using Stream input = entry.Open();
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        long total = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > LanguagePackValidator.MaxPackBytes)
            {
                throw new InvalidDataException("langpack.json is larger than 4 MiB.");
            }

            memory.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(memory.ToArray()).TrimStart('﻿');
    }

    private static bool IsExpected(Exception ex)
    {
        return ex is InvalidDataException
            or IOException
            or UnauthorizedAccessException
            or JsonException
            or ArgumentException
            or NotSupportedException
            or System.Security.SecurityException;
    }

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
