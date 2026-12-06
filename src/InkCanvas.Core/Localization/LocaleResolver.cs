namespace InkCanvas.Core.Localization;

/// <summary>
/// Resolves the requested UI language tag against the locales that are actually available.
/// <para>
/// Order: <c>auto</c> → system language, exact tag match (case-insensitive), language
/// match (Chinese script aliases, otherwise primary language), then the fallback tag.
/// Mirrors the HarmonyOS implementation in <c>harmony/core/src/main/ets/i18n/LocaleResolver.ts</c>.
/// </para>
/// </summary>
public static class LocaleResolver
{
    private const string AutoTag = "auto";
    private const string DefaultFallback = "en-US";

    // Region to script aliases for Chinese. Simplified and traditional tables must not
    // silently substitute for one another, so these are resolved before primary matching.
    private static readonly Dictionary<string, string> ChineseAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["zh-CN"] = "zh-Hans",
        ["zh-SG"] = "zh-Hans",
        ["zh-TW"] = "zh-Hant-TW",
        ["zh-HK"] = "zh-Hant-HK",
        ["zh-MO"] = "zh-Hant-HK",
    };

    /// <summary>
    /// Returns one of <paramref name="available"/> (preserving its casing) or
    /// <paramref name="fallback"/> when nothing matches.
    /// </summary>
    /// <param name="requested">A stored setting tag such as <c>auto</c> or <c>de-DE</c>.</param>
    /// <param name="available">Supported locale tags.</param>
    /// <param name="systemLanguage">The OS UI language, used when <paramref name="requested"/> is <c>auto</c>.</param>
    /// <param name="fallback">Tag returned when no language matches (default <c>en-US</c>).</param>
    public static string Resolve(
        string requested,
        IReadOnlyList<string> available,
        string systemLanguage,
        string fallback = DefaultFallback)
    {
        string resolvedFallback = string.IsNullOrWhiteSpace(fallback) ? DefaultFallback : fallback;

        bool useSystem = string.IsNullOrWhiteSpace(requested) ||
                         string.Equals(requested.Trim(), AutoTag, StringComparison.OrdinalIgnoreCase);
        string wanted = useSystem ? systemLanguage : requested;
        if (string.IsNullOrWhiteSpace(wanted))
        {
            return resolvedFallback;
        }

        wanted = wanted.Trim();

        // 1. Exact tag match, case-insensitive.
        string exact = FindTag(available, wanted);
        if (exact != null)
        {
            return exact;
        }

        // 2. Chinese script matching; never cross simplified/traditional scripts.
        string script = ChineseScript(wanted);
        if (script != null)
        {
            if (ChineseAliases.TryGetValue(wanted, out string aliasedTag))
            {
                exact = FindTag(available, aliasedTag);
                if (exact != null)
                {
                    return exact;
                }
            }

            return FindChineseScript(available, script) ?? resolvedFallback;
        }

        // 3. Latin American Spanish is exact-only; it must not collapse to es-ES.
        if (wanted.Equals("es-419", StringComparison.OrdinalIgnoreCase))
        {
            return resolvedFallback;
        }

        // 4. Primary-language match (for example fr-CA -> fr-FR, en-AU -> en-US).
        string primary = PrimaryLanguage(wanted);
        if (primary != null && available != null)
        {
            foreach (string candidate in available)
            {
                if (candidate != null &&
                    string.Equals(PrimaryLanguage(candidate), primary, StringComparison.OrdinalIgnoreCase))
                {
                    return candidate;
                }
            }
        }

        return resolvedFallback;
    }

    private static string FindTag(IReadOnlyList<string> available, string tag)
    {
        if (available == null)
        {
            return null;
        }

        foreach (string candidate in available)
        {
            if (candidate != null && string.Equals(candidate, tag, StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string ChineseScript(string tag)
    {
        if (tag.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase))
        {
            return "Hans";
        }

        if (tag.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase))
        {
            return "Hant";
        }

        foreach (KeyValuePair<string, string> alias in ChineseAliases)
        {
            if (string.Equals(tag, alias.Key, StringComparison.OrdinalIgnoreCase) ||
                tag.StartsWith(alias.Key + "-", StringComparison.OrdinalIgnoreCase))
            {
                return ChineseScript(alias.Value);
            }
        }

        return null;
    }

    private static string FindChineseScript(IReadOnlyList<string> available, string script)
    {
        if (available == null)
        {
            return null;
        }

        string prefix = "zh-" + script;
        foreach (string candidate in available)
        {
            if (candidate != null && candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string PrimaryLanguage(string tag)
    {
        if (string.IsNullOrEmpty(tag))
        {
            return null;
        }

        int separator = tag.IndexOf('-');
        return separator <= 0 ? tag : tag.Substring(0, separator);
    }
}
