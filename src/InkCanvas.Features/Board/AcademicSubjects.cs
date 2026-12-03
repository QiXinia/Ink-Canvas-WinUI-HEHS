namespace InkCanvas.Features.Board;

public static class AcademicSubjects
{
    public const string DefaultLevel = "高中";
    public static IReadOnlyList<string> Levels { get; } = Array.AsReadOnly(new[] { "小学", "初中", "高中", "大学" });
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
}
