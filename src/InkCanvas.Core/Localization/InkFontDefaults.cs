namespace InkCanvas.Core.Localization;

/// <summary>
/// Default UI/ink-text font family for the active locale (design §4.6).
/// This is a pure mapping and deliberately does not reference WinUI, so it stays testable
/// and usable while the UI layer is not loaded.
/// </summary>
public static class InkFontDefaults
{
    private const string DefaultFont = "Segoe UI";
    private const string SimplifiedChineseFont = "Microsoft YaHei UI";
    private const string TraditionalChineseFont = "Microsoft JhengHei UI";
    private const string JapaneseFont = "Yu Gothic UI";
    private const string KoreanFont = "Malgun Gothic";
    private const string HindiFont = "Nirmala UI";
    private const string ThaiFont = "Leelawadee UI";

    /// <summary>Font family for <see cref="Loc.CurrentTag"/>.</summary>
    public static string TextFontFamily => ForTag(Loc.CurrentTag);

    /// <summary>Font family for an explicit tag; unknown or empty tags use Segoe UI.</summary>
    public static string ForTag(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return DefaultFont;
        }

        tag = tag.Trim();

        if (tag.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase) ||
            TagEquals(tag, "zh-TW") ||
            TagEquals(tag, "zh-HK") ||
            TagEquals(tag, "zh-MO"))
        {
            return TraditionalChineseFont;
        }

        if (tag.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase) ||
            TagEquals(tag, "zh-CN") ||
            TagEquals(tag, "zh-SG") ||
            TagEquals(tag, "zh"))
        {
            return SimplifiedChineseFont;
        }

        if (TagEquals(tag, "ja-JP")) return JapaneseFont;
        if (TagEquals(tag, "ko-KR")) return KoreanFont;
        if (TagEquals(tag, "hi-IN")) return HindiFont;
        if (TagEquals(tag, "th-TH")) return ThaiFont;

        return DefaultFont;
    }

    private static bool TagEquals(string tag, string value)
    {
        return string.Equals(tag, value, StringComparison.OrdinalIgnoreCase);
    }
}
