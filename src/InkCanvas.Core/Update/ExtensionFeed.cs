using System.Text.Json;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using InkCanvas.Core.Versioning;

namespace InkCanvas.Core.Update;

public sealed record RepositoryAsset(string Name, string Url, long Size, string Sha256, string ChecksumsUrl);
public enum RepositoryExtensionKind { Module, Plugin, Explorer }
public sealed record ExtensionRelease(string Id, string Name, string Description, string Version,
    RepositoryExtensionKind Kind, AppVersion HostVersion, string ReleaseTag, RepositoryAsset Asset);

public static partial class ExtensionFeed
{
    public static readonly IReadOnlyDictionary<string, (string Name, string Description, RepositoryExtensionKind Kind)> Known =
        new Dictionary<string, (string, string, RepositoryExtensionKind)>(StringComparer.Ordinal)
        {
            ["inkcanvas.ai-assistant"] = ("AI 助手", "教师通用助手、附件、多会话与工具调用", RepositoryExtensionKind.Module),
            ["inkcanvas.mcp"] = ("MCP 工具连接", "连接外部 MCP 服务并共享应用与插件工具", RepositoryExtensionKind.Module),
            ["inkcanvas.cloud-sync"] = ("云同步", "账号登录、白板云端备份和个人偏好同步", RepositoryExtensionKind.Module),
            ["inkcanvas.pdf"] = ("PDF 阅读与批注", "原生 PDF 阅读、搜索与墨迹保存", RepositoryExtensionKind.Module),
            ["inkcanvas.analytic-geometry"] = ("解析几何", "代数计算与二维、三维几何作图", RepositoryExtensionKind.Module),
            ["inkcanvas.library"] = ("文稿库", "文件夹导航、预览与白板文稿管理", RepositoryExtensionKind.Module),
            ["inkcanvas.screen-tracking"] = ("屏幕内容跟随", "滚动、缩放和页面批注记忆", RepositoryExtensionKind.Module),
            ["inkcanvas.stylus"] = ("手写笔与数位板", "手写笔侧键、笔尾和数位板快捷键映射", RepositoryExtensionKind.Module),
            ["inkcanvas.inkcast"] = ("跨端笔迹插件", "与手机和平板交换笔迹，单独授权控制白板翻页", RepositoryExtensionKind.Module),
            ["inkcanvas.easytier"] = ("EasyTier 异地互联", "通过已配置的 EasyTier 私有网络和指定设备远程配对", RepositoryExtensionKind.Module),
            ["inkcanvas.ink-layers"] = ("书写图层", "在选择工具中创建和切换独立的透明笔迹图层", RepositoryExtensionKind.Module),
            ["inkcanvas.floating-window-interceptor"] = ("浮窗拦截器", "按规则隐藏和恢复第三方教学浮窗", RepositoryExtensionKind.Module),
            ["inkcanvas.interaction-hints"] = ("交互提醒", "提醒批注误点与白板边缘空间不足", RepositoryExtensionKind.Module),
            ["inkcanvas.render-hud"] = ("调试浮窗", "显示实时渲染帧率与绘制耗时", RepositoryExtensionKind.Module),
            ["inkcanvas.tool-profiles"] = ("工具方案", "保存和热切换书写配置", RepositoryExtensionKind.Module),
            ["inkcanvas.format-compatibility"] = ("格式兼容", "读写 UInk 1.1 画板文件", RepositoryExtensionKind.Module),
            ["inkcanvas.visualizer"] = ("视频展台", "摄像头预览与讲义扫描", RepositoryExtensionKind.Module),
            ["inkcanvas.shape-expansion"] = ("图形拓展包", "数学与物理教学图形、网格、多边形识别和高级选区变换", RepositoryExtensionKind.Module),
            ["inkcanvas.infinite-board"] = ("无边画布", "在连续白板上书写、平移和缩放，保存可继续编辑的画布", RepositoryExtensionKind.Module),
            ["inkcanvas.math-ink-labeler"] = ("手写公式数据标注器", "采集、标注、合并和导出数学公式矢量手写样本", RepositoryExtensionKind.Module),
            ["inkcanvas.legacy-import"] = ("旧版文稿导入", "导入历史版本的笔迹文件", RepositoryExtensionKind.Plugin),
            ["sample.guide-lines"] = ("参考线示例", "在画布中插入参考线", RepositoryExtensionKind.Plugin),
            ["inkcanvas.shell-preview"] = ("资源管理器预览", "白板文件缩略图与资源管理器预览", RepositoryExtensionKind.Explorer),
        };
    private static readonly HashSet<string> DeveloperOnlyIds = new(StringComparer.Ordinal)
    {
        "inkcanvas.math-ink-labeler",
    };

    public static bool IsDeveloperOnly(string id) => DeveloperOnlyIds.Contains(id ?? "");

    [GeneratedRegex(@"\A(?<id>[a-z0-9][a-z0-9.-]{2,63})-(?<version>[0-9]+\.[0-9]+(?:\.[0-9]+){0,2})(?:-win-(?<architecture>x64|arm64))?\.zip\z", RegexOptions.CultureInvariant)]
    private static partial Regex PackageName();

    public static bool MatchesArchitecture(string name, Architecture architecture)
    {
        var match = PackageName().Match(name ?? "");
        return match.Success && PackageArchitecture(match) == architecture;
    }

    private static Architecture PackageArchitecture(Match match) =>
        match.Groups["architecture"].Value == "arm64" ? Architecture.Arm64 : Architecture.X64;

    public static IReadOnlyList<ExtensionRelease> Parse(string json, string repository, Architecture architecture = Architecture.X64,
        Architecture? explorerArchitecture = null)
        => LatestById(ParseCandidates(json, repository, architecture, explorerArchitecture));

    public static IReadOnlyList<ExtensionRelease> ParseCandidates(string json, string repository, Architecture architecture,
        Architecture? explorerArchitecture = null)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidDataException("插件版本列表无效。");
        var releases = new List<ExtensionRelease>();
        foreach (var release in document.RootElement.EnumerateArray())
        {
            if (release.ValueKind != JsonValueKind.Object || Flag(release, "draft") || Flag(release, "prerelease")
                || !AppVersion.TryParse(Text(release, "tag_name"), out var host)
                || !release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) continue;
            var checksums = assets.EnumerateArray().Where(asset => Text(asset, "name").StartsWith("SHA256SUMS", StringComparison.OrdinalIgnoreCase))
                .ToLookup(asset => Text(asset, "name"), asset => Text(asset, "browser_download_url"), StringComparer.OrdinalIgnoreCase);
            foreach (var asset in assets.EnumerateArray())
            {
                string name = Text(asset, "name"), url = Text(asset, "browser_download_url");
                var match = PackageName().Match(name);
                if (!match.Success || !Version.TryParse(match.Groups["version"].Value, out _)
                    || !Known.TryGetValue(match.Groups["id"].Value, out var metadata) || !Trusted(url, repository)) continue;
                var assetArchitecture = PackageArchitecture(match);
                var requiredArchitecture = metadata.Kind == RepositoryExtensionKind.Explorer ? explorerArchitecture ?? architecture : architecture;
                if (assetArchitecture != requiredArchitecture) continue;
                string sums = checksums[ReleaseFeed.ChecksumsFileName(assetArchitecture)].FirstOrDefault();
                string digest = Text(asset, "digest");
                string hash = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : null;
                if (hash is not { Length: 64 } || !hash.All(Uri.IsHexDigit)) hash = null;
                long size = asset.TryGetProperty("size", out var length) && length.ValueKind == JsonValueKind.Number && length.TryGetInt64(out long value) ? value : 0;
                releases.Add(new(match.Groups["id"].Value, metadata.Name, metadata.Description, match.Groups["version"].Value,
                    metadata.Kind, host, Text(release, "tag_name"), new(name, url, size, hash, Trusted(sums, repository) ? sums : null)));
            }
        }
        return releases;
    }

    public static IReadOnlyList<ExtensionRelease> LatestById(IEnumerable<ExtensionRelease> releases)
        => releases.GroupBy(item => item.Id).Select(group => group.OrderByDescending(item => Version.Parse(item.Version))
            .ThenByDescending(item => item.HostVersion).First()).OrderBy(item => item.Name, StringComparer.Ordinal).ToArray();

    public static IReadOnlyList<ExtensionRelease> ParseLatestChecksums(string text, string repository,
        Architecture architecture, ReleaseInfo latest)
    {
        var releases = new List<ExtensionRelease>();
        foreach (string line in text.Split('\n'))
        {
            var parts = line.Trim().Split((char[])null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || parts[0].Length != 64 || !parts[0].All(Uri.IsHexDigit)) continue;
            string name = parts[1].TrimStart('*', ' ');
            var match = PackageName().Match(name);
            string id = match.Groups["id"].Value, version = match.Groups["version"].Value;
            if (!match.Success || PackageArchitecture(match) != architecture || !Version.TryParse(version, out _)
                || !Known.TryGetValue(id, out var metadata) || metadata.Kind == RepositoryExtensionKind.Explorer) continue;
            string url = $"https://github.com/{repository}/releases/latest/download/{Uri.EscapeDataString(name)}";
            releases.Add(new(id, metadata.Name, metadata.Description, version, metadata.Kind, latest.Version,
                latest.Tag, new(name, url, 0, parts[0].ToLowerInvariant(), latest.ChecksumsUrl)));
        }
        return releases;
    }

    public static bool Trusted(string url, string repository) => Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == "https" && uri.Host == "github.com" && string.IsNullOrEmpty(uri.UserInfo)
        && uri.AbsolutePath.StartsWith("/" + repository + "/releases/download/", StringComparison.OrdinalIgnoreCase);
    private static string Text(JsonElement item, string name) => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String ? value.GetString() : "";
    private static bool Flag(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
