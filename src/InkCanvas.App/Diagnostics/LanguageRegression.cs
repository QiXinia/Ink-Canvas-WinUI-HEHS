using InkCanvas.Controls.Theming;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.App.Diagnostics;

/// <summary>
/// Verifies the language startup path without a second process: the zh-Hans pack overlays the
/// en-US baseline, missing keys fall back to English, and the locale table drives fonts and RTL.
/// Writes <c>languagecheck.txt</c> into the requested directory and exits.
/// </summary>
internal static class LanguageRegression
{
    public static void Run(string directory)
    {
        var failures = new List<string>();
        void Check(string name, bool passed, string detail = null)
        {
            if (!passed) failures.Add(detail is null ? name : $"{name} ({detail})");
        }

        try
        {
            Directory.CreateDirectory(directory);
            string packDirectory = FindPackDirectory();
            // Mirror AppServices: Windows built-in locales plus every locale that ships a pack.
            var supportedLocales = BuiltinLocales.All
                .Where(locale => locale.Windows || locale.PackId is not null)
                .Select(locale => locale.Tag)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            Check("startup locale set includes zh-Hans", supportedLocales.Contains("zh-Hans"));
            var store = new LanguagePackStore(
                packDirectory,
                Path.Combine(directory, "user-packs"),
                supportedLocales,
                BuiltinStrings.EnUs);

            var packs = store.Discover();
            LanguagePack zhHans = packs.FirstOrDefault(pack =>
                string.Equals(pack.Locale, "zh-Hans", StringComparison.OrdinalIgnoreCase));
            Check("zh-Hans pack discovered", zhHans is not null, packDirectory);
            if (zhHans is not null)
            {
                var overlay = new Dictionary<string, string>(BuiltinStrings.EnUs, StringComparer.Ordinal);
                foreach (var pair in store.LoadStrings(zhHans))
                {
                    overlay[pair.Key] = pair.Value;
                }

                var service = new LocalizationService("zh-Hans", overlay, isRightToLeft: false);
                string title = service.T("settings.appearance.language.title");
                Check("zh-Hans title is 界面语言", title == "界面语言", title);

                // A pack that omits a key must keep the en-US value merged underneath it.
                // This mirrors AppServices: copy the baseline, then overlay only the keys the
                // pack actually provides.
                var incomplete = new Dictionary<string, string>(store.LoadStrings(zhHans), StringComparer.Ordinal);
                incomplete.Remove("settings.appearance.language.title");
                var merged = new Dictionary<string, string>(BuiltinStrings.EnUs, StringComparer.Ordinal);
                foreach (var pair in incomplete)
                {
                    merged[pair.Key] = pair.Value;
                }
                var fallback = new LocalizationService("zh-Hans", merged, isRightToLeft: false);
                string fallbackTitle = fallback.T("settings.appearance.language.title");
                Check("missing key falls back to en-US",
                    fallbackTitle == BuiltinStrings.EnUs["settings.appearance.language.title"], fallbackTitle);
            }

            string japanese = LocalizedTypography.ResolveFontFamily("ja-JP");
            Check("ja-JP font is Yu Gothic UI", japanese == "Yu Gothic UI", japanese);
            string traditional = LocalizedTypography.ResolveFontFamily("zh-Hant-TW");
            Check("zh-Hant-TW font is Microsoft JhengHei UI", traditional == "Microsoft JhengHei UI", traditional);
            string simplified = LocalizedTypography.ResolveFontFamily("zh-Hans");
            Check("zh-Hans font is Microsoft YaHei UI", simplified == "Microsoft YaHei UI", simplified);
            string arabicFont = LocalizedTypography.ResolveFontFamily("ar");
            Check("ar font is Segoe UI", arabicFont == "Segoe UI", arabicFont);

            // The ink-text defaults mirror the UI font table; keep both in sync so new board
            // text objects use the same family the rest of the UI shows.
            string japaneseInk = InkFontDefaults.ForTag("ja-JP");
            Check("ja-JP ink font is Yu Gothic UI", japaneseInk == "Yu Gothic UI", japaneseInk);
            string traditionalInk = InkFontDefaults.ForTag("zh-Hant-TW");
            Check("zh-Hant-TW ink font is Microsoft JhengHei UI", traditionalInk == "Microsoft JhengHei UI", traditionalInk);
            string defaultInk = InkFontDefaults.ForTag("en-US");
            Check("default ink font is Segoe UI", defaultInk == "Segoe UI", defaultInk);

            BuiltinLocale arabic = BuiltinLocales.All.FirstOrDefault(locale => locale.Tag == "ar");
            Check("ar is right-to-left", arabic?.Rtl == true);
            BuiltinLocale english = BuiltinLocales.All.FirstOrDefault(locale => locale.Tag == "en-US");
            Check("en-US is a Windows built-in", english?.Windows == true);

            // Exercise Apply itself: metadata alone would not prove fonts/RTL reach the UI.
            Loc.Initialize(new LocalizationService("ar", new Dictionary<string, string>(), isRightToLeft: true));
            var arabicRoot = new ContentControl();
            LocalizedTypography.Apply(arabicRoot);
            Check("Apply sets RTL for ar", arabicRoot.FlowDirection == FlowDirection.RightToLeft,
                arabicRoot.FlowDirection.ToString());
            Check("Apply sets ar font", arabicRoot.FontFamily?.Source == "Segoe UI", arabicRoot.FontFamily?.Source);

            // RTL text also right-aligns real text elements, not just the inherited direction.
            var arabicText = new TextBlock();
            LocalizedTypography.Apply(arabicText);
            Check("Apply sets RTL text alignment", arabicText.TextAlignment == TextAlignment.Right,
                arabicText.TextAlignment.ToString());

            CheckAppliedFont("ja-JP", "Yu Gothic UI");
            CheckAppliedFont("zh-Hans", "Microsoft YaHei UI");
            CheckAppliedFont("zh-Hant-TW", "Microsoft JhengHei UI");

            void CheckAppliedFont(string tag, string expected)
            {
                Loc.Initialize(new LocalizationService(tag, new Dictionary<string, string>(), isRightToLeft: false));
                var block = new TextBlock();
                LocalizedTypography.Apply(block);
                Check($"Apply sets {tag} font", block.FontFamily?.Source == expected, block.FontFamily?.Source);
            }
        }
        catch (Exception exception)
        {
            failures.Add(exception.ToString());
        }

        string result = failures.Count == 0
            ? "languagecheck: ok"
            : "languagecheck: failed: " + string.Join("; ", failures);
        try { File.WriteAllText(Path.Combine(directory, "languagecheck.txt"), result + Environment.NewLine); }
        catch { /* the process is about to exit; a write failure must not mask the result */ }
        Application.Current.Exit();
    }

    private static string FindPackDirectory()
    {
        string bundled = Path.Combine(AppContext.BaseDirectory, "LanguagePacks");
        if (Directory.Exists(bundled)) return bundled;
        string working = Path.Combine(Directory.GetCurrentDirectory(), "language-packs");
        return Directory.Exists(working) ? working : bundled;
    }
}
