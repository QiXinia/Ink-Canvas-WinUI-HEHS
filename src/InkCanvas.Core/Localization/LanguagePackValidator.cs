using System.Text.Json;
using System.Text.RegularExpressions;

namespace InkCanvas.Core.Localization;

/// <summary>Deserialized shape of <c>langpack.json</c>; property matching is case-insensitive.</summary>
internal sealed class LanguagePackManifest
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Locale { get; set; }
    public string Version { get; set; }
    public int ApiVersion { get; set; }
    public string Strings { get; set; }
}

/// <summary>
/// Validation for data-only language packs. This is the trust boundary for third-party
/// translation data: manifests may only point at a JSON file inside their own pack directory,
/// packs are capped at 4 MiB, and string tables must exactly match the en-US baseline.
/// </summary>
public static partial class LanguagePackValidator
{
    /// <summary>Maximum total size of the files that make up one pack.</summary>
    internal const long MaxPackBytes = 4L * 1024 * 1024;

    /// <summary>Required manifest file name.</summary>
    internal const string ManifestFileName = "langpack.json";

    private static readonly JsonSerializerOptions ManifestJson = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    [GeneratedRegex("^[a-z0-9][a-z0-9.-]{2,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex PackIdPattern();

    [GeneratedRegex(@"\{(\d+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderPattern();

    /// <summary>
    /// Validates a pack's identity and manifest rules. Returns <c>null</c> when the pack is
    /// acceptable, otherwise a human-readable reason.
    /// </summary>
    /// <param name="pack">Pack metadata; <see cref="LanguagePack.Directory"/> must exist.</param>
    /// <param name="supportedLocales">
    /// Locale tags the host supports. When <c>null</c> the membership check is skipped but the
    /// locale must still be non-empty; production callers always supply the real set.
    /// </param>
    public static string ValidateManifest(LanguagePack pack, IReadOnlySet<string> supportedLocales)
    {
        if (pack is null)
        {
            return "Language pack is null.";
        }

        if (string.IsNullOrWhiteSpace(pack.Directory))
        {
            return "Language pack directory is empty.";
        }

        string directory;
        try
        {
            directory = Path.GetFullPath(pack.Directory);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "Language pack directory is invalid.";
        }

        if (!System.IO.Directory.Exists(directory))
        {
            return "Language pack directory does not exist.";
        }

        if (!IsValidPackId(pack.Id))
        {
            return "Language pack id must be lowercase dotted text between 3 and 64 characters.";
        }

        if (string.IsNullOrWhiteSpace(pack.Name) || pack.Name.Length > 100)
        {
            return "Language pack name must be non-empty and at most 100 characters.";
        }

        if (string.IsNullOrWhiteSpace(pack.Locale))
        {
            return "Language pack locale is empty.";
        }

        if (supportedLocales is not null && !ContainsLocale(supportedLocales, pack.Locale))
        {
            return $"Locale '{pack.Locale}' is not in the supported locale list.";
        }

        if (!Version.TryParse(pack.Version, out _))
        {
            return "Language pack version is not a valid version number.";
        }

        if (pack.ApiVersion != 1)
        {
            return $"Language pack requires API version {pack.ApiVersion}, but the host supports 1.";
        }

        // The lightweight LanguagePack record deliberately carries no Strings field, so the
        // declared strings path comes from the manifest on disk. Reading it here also validates
        // that langpack.json exists, is well-formed and lives inside the pack directory.
        LanguagePackManifest manifest;
        try
        {
            manifest = ReadManifest(directory);
        }
        catch (InvalidDataException ex)
        {
            return ex.Message;
        }

        if (string.IsNullOrWhiteSpace(manifest.Strings))
        {
            return "Language pack strings path is empty.";
        }

        if (manifest.Strings.Length > 128)
        {
            return "Language pack strings path is too long.";
        }

        if (manifest.Strings.Contains(':') || Path.IsPathRooted(manifest.Strings))
        {
            return "Language pack strings path must be relative and stay inside the pack directory.";
        }

        if (!manifest.Strings.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return "Language pack strings path must point at a .json file.";
        }

        try
        {
            // Syntactic and reparse-point checks; also enforces that the path stays inside the pack.
            ResolveInside(directory, manifest.Strings, ".json");
        }
        catch (InvalidDataException ex)
        {
            return ex.Message;
        }

        return null;
    }

    /// <summary>
    /// Compares a pack's string table with the en-US baseline.
    /// Returns the keys that are missing, unexpected, or whose placeholder sets differ.
    /// </summary>
    public static IReadOnlyList<string> ValidateStrings(
        IReadOnlyDictionary<string, string> strings,
        IReadOnlyDictionary<string, string> baseline)
    {
        var errors = new SortedSet<string>(StringComparer.Ordinal);
        if (baseline is null)
        {
            return errors.ToArray();
        }

        if (strings is null)
        {
            foreach (string key in baseline.Keys)
            {
                errors.Add(key);
            }

            return errors.ToArray();
        }

        foreach (KeyValuePair<string, string> expected in baseline)
        {
            if (!strings.TryGetValue(expected.Key, out string value) || value is null)
            {
                errors.Add(expected.Key);
                continue;
            }

            if (!Placeholders(expected.Value).SetEquals(Placeholders(value)))
            {
                errors.Add(expected.Key);
            }
        }

        foreach (string key in strings.Keys)
        {
            if (!baseline.ContainsKey(key))
            {
                errors.Add(key);
            }
        }

        return errors.ToArray();
    }

    internal static bool IsValidPackId(string id)
    {
        return !string.IsNullOrEmpty(id) && PackIdPattern().IsMatch(id);
    }

    internal static LanguagePackManifest ReadManifest(string directory)
    {
        string root = Path.GetFullPath(directory);
        string path = ResolveInside(root, ManifestFileName);
        var file = new FileInfo(path);
        if (!file.Exists)
        {
            throw new InvalidDataException("Language pack is missing langpack.json.");
        }

        if (file.Length > MaxPackBytes)
        {
            throw new InvalidDataException("Language pack is larger than 4 MiB.");
        }

        return ParseManifest(File.ReadAllText(path));
    }

    internal static LanguagePackManifest ParseManifest(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("langpack.json is empty.");
        }

        try
        {
            LanguagePackManifest manifest = JsonSerializer.Deserialize<LanguagePackManifest>(json, ManifestJson);
            return manifest ?? throw new InvalidDataException("langpack.json is empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("langpack.json is not valid JSON.", ex);
        }
    }

    internal static IReadOnlyDictionary<string, string> ReadStringsFile(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists)
        {
            throw new InvalidDataException("Language pack is missing its strings file.");
        }

        if (file.Length > MaxPackBytes)
        {
            throw new InvalidDataException("Language pack is larger than 4 MiB.");
        }

        Dictionary<string, string> strings;
        try
        {
            strings = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Strings file must be a flat JSON object of string values.", ex);
        }

        if (strings is null)
        {
            throw new InvalidDataException("Strings file is empty.");
        }

        foreach (KeyValuePair<string, string> pair in strings)
        {
            if (pair.Value is null)
            {
                throw new InvalidDataException($"Strings file value for '{pair.Key}' is null.");
            }
        }

        return strings;
    }

    /// <summary>
    /// Resolves a relative file path inside <paramref name="directory"/> and rejects rooted
    /// paths, <c>..</c> segments, drive specifiers and reparse-point escapes. Mirrors
    /// <c>ExtensionPackages.EntryPath</c>.
    /// </summary>
    internal static string ResolveInside(string directory, string relative, string requiredExtension = null)
    {
        string root = Path.GetFullPath(directory);
        if (!System.IO.Directory.Exists(root))
        {
            throw new InvalidDataException("Language pack directory does not exist.");
        }

        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
        {
            throw new InvalidDataException("Language pack paths must be relative.");
        }

        string normalized = relative.Replace('\\', '/');
        if (normalized.Contains(':'))
        {
            throw new InvalidDataException("Language pack paths cannot contain a drive specifier.");
        }

        string[] parts = normalized.Split('/');
        if (parts.Any(part => part.Length == 0 || part is "." or ".."
            || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
        {
            throw new InvalidDataException("Language pack path is invalid or escapes the pack directory.");
        }

        if (requiredExtension is not null && !normalized.EndsWith(requiredExtension, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Language pack file must end with {requiredExtension}.");
        }

        string path;
        try
        {
            path = Path.GetFullPath(Path.Combine(root, relative));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new InvalidDataException("Language pack path is invalid.", ex);
        }

        string prefix = root.EndsWith(Path.DirectorySeparatorChar) || root.EndsWith(Path.AltDirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Language pack path escapes the pack directory.");
        }

        string rootFull = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        for (FileSystemInfo item = new FileInfo(path);
            item is not null && !item.FullName.Equals(rootFull, StringComparison.OrdinalIgnoreCase);
            item = Directory.GetParent(item.FullName))
        {
            if (item.Exists && (item.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException("Language pack files cannot use reparse points.");
            }
        }

        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException("Language pack directory cannot be a reparse point.");
        }

        return path;
    }

    private static bool ContainsLocale(IReadOnlySet<string> locales, string locale)
    {
        foreach (string candidate in locales)
        {
            if (candidate is not null && string.Equals(candidate, locale, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static SortedSet<string> Placeholders(string template)
    {
        var placeholders = new SortedSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(template))
        {
            return placeholders;
        }

        foreach (Match match in PlaceholderPattern().Matches(template))
        {
            placeholders.Add(match.Groups[1].Value);
        }

        return placeholders;
    }
}
