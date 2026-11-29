using InkCanvas.Core.Versioning;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace InkCanvas.Core.Update;

public sealed record ReleaseInfo(string Tag, AppVersion Version, string Name, string Notes,
    string PageUrl, string InstallerUrl, long InstallerSize)
{
    public string AssetName { get; init; }
    public string Sha256 { get; init; }
    public string ChecksumsUrl { get; init; }
    public bool IsPortable => AssetName?.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) == true;
    public bool IsMsi => AssetName?.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) == true;
    public bool IsNewerThan(AppVersion current) => Version > current;
}

public static partial class ReleaseFeed
{
    public static string ChecksumsFileName(Architecture architecture) =>
        architecture == Architecture.Arm64 ? "SHA256SUMS-win-arm64.txt" : "SHA256SUMS.txt";

    public static bool MatchesArchitecture(string name, Architecture architecture) => architecture switch
    {
        Architecture.Arm64 => name?.EndsWith("-win-arm64.zip", StringComparison.OrdinalIgnoreCase) == true
            || name?.EndsWith("-win-arm64.msi", StringComparison.OrdinalIgnoreCase) == true,
        Architecture.X64 => name is not null && !name.Contains("arm64", StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    /// <summary>Release attachments remain available through mirrors that cannot proxy GitHub's API or HTML.</summary>
    public static ReleaseInfo ParseLatestChecksums(string text, string repository, bool preferMsi = false,
        Architecture architecture = Architecture.X64)
    {
        var releases = new List<ReleaseInfo>();
        foreach (string line in text.Split('\n'))
        {
            var parts = line.Trim().Split((char[])null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || parts[0].Length != 64 || !parts[0].All(Uri.IsHexDigit)) continue;
            string name = parts[1].TrimStart('*', ' ');
            var match = PackageFileName().Match(name);
            if (!match.Success || !MatchesArchitecture(name, architecture)
                || !name.EndsWith(preferMsi ? ".msi" : ".zip", StringComparison.OrdinalIgnoreCase)
                || !AppVersion.TryParse(match.Groups[1].Value, out var version)) continue;
            string latest = $"https://github.com/{repository}/releases/latest";
            releases.Add(new("v" + version, version, "Ink Canvas WinUI 3 v" + version,
                "版本 API 暂不可用，已通过最新稳定版的校验清单获取更新信息。", latest,
                latest + "/download/" + Uri.EscapeDataString(name), 0)
            { AssetName = name, Sha256 = parts[0].ToLowerInvariant(), ChecksumsUrl = latest + "/download/" + ChecksumsFileName(architecture) });
        }
        return releases.OrderByDescending(release => release.Version).FirstOrDefault();
    }

    [GeneratedRegex("^InkCanvas-WinUI3-([vV]?[0-9]+\\.[0-9]+(?:\\.[0-9]+){0,2})-win-(?:x64|arm64)\\.(?:zip|msi)$", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex PackageFileName();

    public static ReleaseInfo ParseLatest(string json, bool preferMsi = false, Architecture architecture = Architecture.X64)
    {
        using var document = Read(json);
        return document?.RootElement.ValueKind == JsonValueKind.Object ? Parse(document.RootElement, preferMsi, architecture) : null;
    }

    public static IReadOnlyList<ReleaseInfo> ParseStableList(string json, bool preferMsi = false, Architecture architecture = Architecture.X64)
    {
        using var document = Read(json);
        if (document?.RootElement.ValueKind != JsonValueKind.Array) return Array.Empty<ReleaseInfo>();
        return document.RootElement.EnumerateArray().Select(element => Parse(element, preferMsi, architecture)).Where(release => release is not null)
            .OrderByDescending(release => release.Version).ToArray();
    }

    public static ReleaseInfo ParseNewestStable(string json) => ParseStableList(json).FirstOrDefault();

    private static JsonDocument Read(string json)
    {
        try { return string.IsNullOrWhiteSpace(json) ? null : JsonDocument.Parse(json); }
        catch (JsonException) { return null; }
    }

    private static ReleaseInfo Parse(JsonElement element, bool preferMsi, Architecture architecture)
    {
        if (element.ValueKind != JsonValueKind.Object || Bool(element, "draft") || Bool(element, "prerelease")) return null;
        string tag = Text(element, "tag_name");
        if (!AppVersion.TryParse(tag, out var version) || !element.TryGetProperty("assets", out var assets)
            || assets.ValueKind != JsonValueKind.Array) return null;
        var candidates = assets.EnumerateArray().Where(asset => asset.ValueKind == JsonValueKind.Object)
            .Select(asset => new { Asset = asset, Name = Text(asset, "name") }).ToArray();
        var package = candidates.Where(item => item.Name.EndsWith(preferMsi ? ".msi" : ".zip", StringComparison.OrdinalIgnoreCase)
                && item.Name.Contains("InkCanvas", StringComparison.OrdinalIgnoreCase)
                && item.Name.Contains("WinUI", StringComparison.OrdinalIgnoreCase)
                && MatchesArchitecture(item.Name, architecture)
                && (architecture == Architecture.Arm64 ? PackageFileName().IsMatch(item.Name) : item.Name.Contains("x64", StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault() ?? candidates.Where(item => !preferMsi && architecture == Architecture.X64 && item.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                && MatchesArchitecture(item.Name, architecture))
                .OrderByDescending(item => item.Name.Contains("setup", StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
        if (package is null || string.IsNullOrEmpty(Text(package.Asset, "browser_download_url"))) return null;
        string digest = Text(package.Asset, "digest");
        string hash = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : null;
        return new(tag, version, Text(element, "name"), Text(element, "body"), Text(element, "html_url"),
            Text(package.Asset, "browser_download_url"), package.Asset.TryGetProperty("size", out var size)
                && size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out long length) ? length : 0)
        {
            AssetName = package.Name,
            Sha256 = hash is { Length: 64 } && hash.All(Uri.IsHexDigit) ? hash.ToLowerInvariant() : null,
            ChecksumsUrl = candidates.Where(item => item.Name.Equals(ChecksumsFileName(architecture), StringComparison.OrdinalIgnoreCase))
                .Select(item => Text(item.Asset, "browser_download_url")).FirstOrDefault(),
        };
    }

    private static string Text(JsonElement element, string name) => element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String ? value.GetString() : "";
    private static bool Bool(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
