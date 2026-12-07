using InkCanvas.Core.Localization;

namespace InkCanvas.Features.Board;

public static class AcademicSubjects
{
    public const string DefaultLevel = "高中";
    public static IReadOnlyList<string> Levels { get; } = Array.AsReadOnly(new[] { "小学", "初中", "高中", "大学" });
    private static readonly IReadOnlyDictionary<string, string> LevelSlugs = new Dictionary<string, string>
    {
        ["小学"] = "primary",
        ["初中"] = "junior",
        ["高中"] = "senior",
        ["大学"] = "university",
    };
    private static readonly IReadOnlyDictionary<string, string> SubjectSlugs = new Dictionary<string, string>
    {
        ["语文"] = "chinese",
        ["数学"] = "mathematics",
        ["外语"] = "foreignLanguage",
        ["道德与法治"] = "moralityAndRuleOfLaw",
        ["科学"] = "science",
        ["信息科技"] = "informationScience",
        ["体育与健康"] = "physicalEducationAndHealth",
        ["艺术"] = "art",
        ["音乐"] = "music",
        ["美术"] = "fineArts",
        ["劳动"] = "labor",
        ["综合实践活动"] = "comprehensivePractice",
        ["历史"] = "history",
        ["地理"] = "geography",
        ["物理"] = "physics",
        ["化学"] = "chemistry",
        ["生物学"] = "biology",
        ["英语"] = "english",
        ["日语"] = "japanese",
        ["俄语"] = "russian",
        ["德语"] = "german",
        ["法语"] = "french",
        ["西班牙语"] = "spanish",
        ["思想政治"] = "ideologyAndPolitics",
        ["信息技术"] = "informationTechnology",
        ["通用技术"] = "generalTechnology",
        ["哲学"] = "philosophy",
        ["经济学"] = "economics",
        ["法学"] = "law",
        ["教育学"] = "education",
        ["文学"] = "literature",
        ["历史学"] = "historyStudies",
        ["理学"] = "naturalSciences",
        ["工学"] = "engineering",
        ["农学"] = "agriculture",
        ["医学"] = "medicine",
        ["管理学"] = "management",
        ["艺术学"] = "artStudies",
        ["交叉学科"] = "interdisciplinaryStudies",
    };
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Catalog =
        new Dictionary<string, IReadOnlyList<string>>
        {
            ["小学"] = Array.AsReadOnly(new[] { "语文", "数学", "外语", "道德与法治", "科学", "信息科技", "体育与健康", "艺术", "音乐", "美术", "劳动", "综合实践活动" }),
            ["初中"] = Array.AsReadOnly(new[] { "语文", "数学", "外语", "道德与法治", "历史", "地理", "科学", "物理", "化学", "生物学", "信息科技", "体育与健康", "艺术", "音乐", "美术", "劳动", "综合实践活动" }),
            ["高中"] = Array.AsReadOnly(new[] { "语文", "数学", "外语", "英语", "日语", "俄语", "德语", "法语", "西班牙语", "思想政治", "历史", "地理", "物理", "化学", "生物学", "信息技术", "通用技术", "艺术", "音乐", "美术", "体育与健康", "劳动", "综合实践活动" }),
            ["大学"] = Array.AsReadOnly(new[] { "哲学", "经济学", "法学", "教育学", "文学", "历史学", "理学", "工学", "农学", "医学", "管理学", "艺术学", "交叉学科" }),
        };

    public static IReadOnlyList<string> For(string level) => Catalog.GetValueOrDefault(level ?? DefaultLevel) ?? Catalog[DefaultLevel];
    public static bool IsValid(string level, string subject) => Levels.Contains(level) && For(level).Contains(subject);

    /// <summary>Localized display label for a persisted education-level value.</summary>
    public static string LevelLabel(string level)
        => level is null ? string.Empty : Localize("modules.library.academic.level.", LevelSlugs.GetValueOrDefault(level), level);

    /// <summary>Localized display label for a persisted subject value.</summary>
    public static string SubjectLabel(string subject)
        => subject is null ? string.Empty : Localize("modules.library.academic.subject.", SubjectSlugs.GetValueOrDefault(subject), subject);

    private static string Localize(string prefix, string slug, string fallback)
    {
        if (slug is null) return fallback;
        string key = prefix + slug;
        string text = Loc.T(key);
        return string.Equals(text, key, StringComparison.Ordinal) ? fallback : text;
    }
}
