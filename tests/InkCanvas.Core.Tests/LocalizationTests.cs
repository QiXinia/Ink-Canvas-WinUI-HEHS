using System.Globalization;
using InkCanvas.Controls.Theming;
using InkCanvas.Core.Localization;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class LocalizationTests : IDisposable
{
    public void Dispose() => LocalizationTestSetup.Reset();

    // The 23 locale tags from parity/i18n/locales.json, in metadata order.
    private static readonly string[] Available =
    [
        "en-US", "en-GB", "zh-Hans", "es-ES", "es-419", "fr-FR", "de-DE",
        "ru-RU", "pt-BR", "tr-TR", "hi-IN", "vi-VN", "ja-JP", "it-IT",
        "th-TH", "ko-KR", "id-ID", "ar", "zh-Hant-HK", "zh-Hant-TW",
        "da-DK", "sv-SE", "nl-NL",
    ];

    [Fact]
    public void AutoUsesSystemLanguageAndAliasesSimplifiedChinese()
    {
        Assert.Equal("zh-Hans", LocaleResolver.Resolve("auto", Available, "zh-CN"));
        Assert.Equal("zh-Hans", LocaleResolver.Resolve("AUTO", Available, "zh-SG"));
    }

    [Fact]
    public void AutoWithUnknownSystemLanguageFallsBack()
    {
        Assert.Equal("en-US", LocaleResolver.Resolve("auto", Available, "xx-YY"));
    }

    [Fact]
    public void EmptyOrWhitespaceRequestedUsesSystemLanguage()
    {
        Assert.Equal("zh-Hans", LocaleResolver.Resolve("", Available, "zh-CN"));
        Assert.Equal("zh-Hans", LocaleResolver.Resolve("   ", Available, "zh-CN"));
    }

    [Fact]
    public void ExplicitAvailableLocaleIsHonored()
    {
        Assert.Equal("de-DE", LocaleResolver.Resolve("de-DE", Available, "en-US"));
    }

    [Fact]
    public void ExplicitUnavailableLocaleFallsBackToDefault()
    {
        Assert.Equal("en-US", LocaleResolver.Resolve("de-DE", ["en-US", "zh-Hans"], "zh-Hans"));
    }

    [Fact]
    public void TaiwanAliasesToTraditionalTaiwan()
    {
        Assert.Equal("zh-Hant-TW", LocaleResolver.Resolve("zh-TW", Available, "en-US"));
    }

    [Fact]
    public void HongKongAndMacauAliasToTraditionalHongKong()
    {
        Assert.Equal("zh-Hant-HK", LocaleResolver.Resolve("zh-HK", Available, "en-US"));
        Assert.Equal("zh-Hant-HK", LocaleResolver.Resolve("zh-MO", Available, "en-US"));
    }

    [Fact]
    public void ExactMatchIsCaseInsensitive()
    {
        Assert.Equal("en-GB", LocaleResolver.Resolve("EN-gb", Available, "en-US"));
    }

    [Fact]
    public void LanguageMatchUsesPrimaryLanguage()
    {
        Assert.Equal("fr-FR", LocaleResolver.Resolve("fr-CA", Available, "en-US"));
    }

    [Fact]
    public void SpanishLatinAmericaOnlyMatchesExactly()
    {
        Assert.Equal("es-419", LocaleResolver.Resolve("es-419", Available, "en-US"));
        Assert.Equal("en-US", LocaleResolver.Resolve("es-419", ["en-US", "es-ES"], "en-US"));
    }

    [Fact]
    public void SpanishRegionalLocaleMatchesPrimaryLanguage()
    {
        Assert.Equal("es-ES", LocaleResolver.Resolve("es-MX", Available, "en-US"));
    }

    [Fact]
    public void CustomFallbackIsReturnedWhenNothingMatches()
    {
        Assert.Equal("zh-Hans", LocaleResolver.Resolve("xx-YY", ["en-US", "zh-Hans"], "en-US", "zh-Hans"));
    }

    [Fact]
    public void SinglePlaceholderIsReplaced()
    {
        Assert.Equal("Hello, World!", MessageFormatter.Format("Hello, {0}!", ["World"]));
    }

    [Fact]
    public void MultiplePlaceholdersAreReplacedInOrder()
    {
        Assert.Equal("B then A", MessageFormatter.Format("{1} then {0}", ["A", "B"]));
    }

    [Fact]
    public void OutOfRangePlaceholderStaysLiteral()
    {
        Assert.Equal("A {1}", MessageFormatter.Format("{0} {1}", ["A"]));
    }

    [Fact]
    public void MissingArgumentsLeaveAllPlaceholdersLiteral()
    {
        Assert.Equal("{0} of {1}", MessageFormatter.Format("{0} of {1}", []));
    }

    [Fact]
    public void DoubleBracesAreNotSpecial()
    {
        Assert.Equal("{A}", MessageFormatter.Format("{{0}}", ["A"]));
    }

    [Fact]
    public void TwoDigitPlaceholderUsesFullIndex()
    {
        Assert.Equal("K", MessageFormatter.Format("{10}", ["A", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K"]));
    }

    [Fact]
    public void TemplateWithoutPlaceholdersIsUnchanged()
    {
        Assert.Equal("plain text", MessageFormatter.Format("plain text", []));
    }

    [Fact]
    public void ServiceFallsBackToEnglishBaselineForMissingKeys()
    {
        // LocalizationService receives the effective table: the en-US baseline overlaid
        // with the active locale (design 4.3: current language -> en-US -> key).
        var baseline = new Dictionary<string, string>
        {
            ["greeting"] = "Hello",
            ["only.english"] = "English only",
        };
        var german = new Dictionary<string, string>
        {
            ["greeting"] = "Hallo",
        };

        var service = new LocalizationService("de-DE", Merge(baseline, german), false);

        Assert.Equal("Hallo", service.T("greeting"));
        Assert.Equal("English only", service.T("only.english"));
    }

    [Fact]
    public void ServiceReturnsKeyWhenMissingFromEveryLanguage()
    {
        var service = new LocalizationService(
            "de-DE",
            new Dictionary<string, string> { ["known"] = "Bekannt" },
            false);

        Assert.Equal("unknown.key", service.T("unknown.key"));
        Assert.Equal("unknown.key", service.T("unknown.key", 1, 2));
    }

    [Fact]
    public void ServiceFormatsArgumentsWithInvariantCulture()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            // A comma-decimal culture must not change placeholder formatting.
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var service = new LocalizationService(
                "de-DE",
                new Dictionary<string, string> { ["ratio"] = "{0} of {1}" },
                false);

            Assert.Equal("1.5 of total", service.T("ratio", 1.5, "total"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void ServiceExposesTagAndDirection()
    {
        var service = new LocalizationService("ar", new Dictionary<string, string>(), true);

        Assert.Equal("ar", service.CurrentTag);
        Assert.True(service.IsRightToLeft);
    }

    [Fact]
    public void LocWithoutInitializationReturnsKeyAndDoesNotThrow()
    {
        Loc.Initialize(null);

        Assert.Equal("missing.key", Loc.T("missing.key"));
        Assert.Equal("missing.key", Loc.T("missing.key", 1, 2));
        Assert.False(Loc.IsRightToLeft);
        Assert.Equal("en-US", Loc.CurrentTag);
    }

    [Fact]
    public void LocDelegatesToInitializedService()
    {
        try
        {
            var service = new LocalizationService(
                "ar",
                new Dictionary<string, string> { ["greeting"] = "marhaba {0}" },
                true);
            Loc.Initialize(service);

            Assert.Equal("ar", Loc.CurrentTag);
            Assert.True(Loc.IsRightToLeft);
            Assert.Equal("marhaba Ada", Loc.T("greeting", "Ada"));
            Assert.Equal("other.key", Loc.T("other.key"));
        }
        finally
        {
            Loc.Initialize(null);
        }
    }

    [Theory]
    [InlineData("zh-Hans", "Microsoft YaHei UI")]
    [InlineData("zh-Hant-HK", "Microsoft JhengHei UI")]
    [InlineData("zh-Hant-TW", "Microsoft JhengHei UI")]
    [InlineData("ja-JP", "Yu Gothic UI")]
    [InlineData("ko-KR", "Malgun Gothic")]
    [InlineData("hi-IN", "Nirmala UI")]
    [InlineData("th-TH", "Leelawadee UI")]
    [InlineData("en-US", "Segoe UI")]
    [InlineData("ar", "Segoe UI")]
    public void InkFontDefaultsFollowsCurrentTag(string tag, string expected)
    {
        try
        {
            Loc.Initialize(new LocalizationService(tag, new Dictionary<string, string>(), false));
            Assert.Equal(expected, InkFontDefaults.TextFontFamily);
        }
        finally
        {
            Loc.Initialize(null);
        }
    }

    [Fact]
    public void InkFontDefaultsUsesSegoeUiWhenUninitialized()
    {
        Loc.Initialize(null);
        Assert.Equal("Segoe UI", InkFontDefaults.TextFontFamily);
    }

    [Theory]
    [InlineData("ja-JP", "Yu Gothic UI")]
    [InlineData("zh-Hant-TW", "Microsoft JhengHei UI")]
    [InlineData("zh-Hans", "Microsoft YaHei UI")]
    [InlineData("ar", "Segoe UI")]
    public void LocalizedTypographyResolvesFontFamily(string tag, string expected)
    {
        Assert.Equal(expected, LocalizedTypography.ResolveFontFamily(tag));
    }

    private static Dictionary<string, string> Merge(
        IReadOnlyDictionary<string, string> baseline,
        IReadOnlyDictionary<string, string> overrides)
    {
        var merged = new Dictionary<string, string>(baseline, StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> pair in overrides)
        {
            merged[pair.Key] = pair.Value;
        }
        return merged;
    }
}
