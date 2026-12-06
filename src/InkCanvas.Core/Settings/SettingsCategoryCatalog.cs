using InkCanvas.Core.Localization;

namespace InkCanvas.Core.Settings;

/// <summary>
/// One settings category: a stable semantic id for routing/search plus a glyph and the id of
/// the navigation group it belongs to. Display strings are resolved lazily from the catalog so
/// callers never route on localized text.
/// </summary>
public sealed record SettingsCategory(string Id, string Glyph, string GroupId)
{
    public string Name => Loc.T("settings.nav." + Id);
    public string Group => Loc.T("settings.nav." + GroupId);
    public string SearchTerms => Loc.T("settings.nav." + Id + ".keywords");
}

/// <summary>Settings navigation and legacy entry points resolve to stable category ids.</summary>
public static class SettingsCategoryCatalog
{
    public static IReadOnlyList<SettingsCategory> Pages { get; } = new SettingsCategory[]
    {
        new("general", "", "groupUsage"),
        new("writing", "", "groupUsage"),
        new("canvas", "", "groupUsage"),
        new("touch", "", "groupUsage"),
        new("appearance", "", "groupUsage"),
        new("shortcuts", "", "groupUsage"),
        new("presentation", "", "groupClassroom"),
        new("lottery", "", "groupClassroom"),
        new("modules", "", "groupClassroom"),
        new("archive", "", "groupData"),
        new("storage", "", "groupData"),
        new("about", "", "groupData"),
    };

    // Legacy Chinese titles and the old alias entry points still route to the same pages.
    private static readonly IReadOnlyDictionary<string, string> Aliases = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["常规"] = "general", ["书写与擦除"] = "writing", ["画布与识别"] = "canvas",
        ["触控与手势"] = "touch", ["外观与工具栏"] = "appearance", ["快捷键"] = "shortcuts",
        ["演示与课件"] = "presentation", ["抽奖与点名"] = "lottery", ["模块与插件"] = "modules",
        ["保存与备份"] = "archive", ["存储与缓存"] = "storage", ["关于与更新"] = "about",
        ["启动选项"] = "general", ["画板选项"] = "writing", ["手势选项"] = "touch",
        ["显示器"] = "touch", ["高级选项"] = "touch", ["墨迹识别选项"] = "canvas",
        ["外观选项"] = "appearance", ["自动选项"] = "appearance", ["PPT 选项"] = "presentation",
        ["实验性设置"] = "实验功能", ["关于 Ink Canvas Artistry"] = "about",
        ["操作指南"] = "guide", ["书写与选择"] = "writingGuide",
        ["Operation guide"] = "guide", ["Writing and selection"] = "writingGuide",
    };

    /// <summary>Resolves a stable id, localized page name or legacy alias to a stable id.</summary>
    public static string Resolve(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return name;
        if (Aliases.TryGetValue(name, out var aliased)) return aliased;
        foreach (var page in Pages)
        {
            if (page.Id == name || page.Name == name) return page.Id;
        }
        return name;
    }

    public static string SearchTerms(string name) => Pages.FirstOrDefault(page => page.Id == Resolve(name))?.SearchTerms ?? "";
}
