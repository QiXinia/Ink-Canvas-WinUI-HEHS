using System.Globalization;

namespace InkCanvas.Core.Localization;

/// <summary>
/// Resolved string table for one UI language.
/// <para>
/// <paramref name="strings"/> is the effective table for <paramref name="currentTag"/>:
/// the en-US baseline overlaid with the active locale (design §4.3). Lookup therefore
/// implements the documented order — current language, en-US baseline, then the key.
/// </para>
/// </summary>
public sealed class LocalizationService(
    string currentTag,
    IReadOnlyDictionary<string, string> strings,
    bool isRightToLeft)
{
    private readonly IReadOnlyDictionary<string, string> _strings =
        strings ?? new Dictionary<string, string>();

    /// <summary>Locale tag of the active table (for example <c>zh-Hant-TW</c>).</summary>
    public string CurrentTag { get; } = currentTag;

    /// <summary>Whether the active locale is written right-to-left.</summary>
    public bool IsRightToLeft { get; } = isRightToLeft;

    /// <summary>Returns the localized string, or <paramref name="key"/> when it is missing.</summary>
    public string T(string key)
    {
        if (key == null)
        {
            return string.Empty;
        }

        return _strings.TryGetValue(key, out string value) ? value : key;
    }

    /// <summary>
    /// Returns the localized string with <c>{n}</c> placeholders replaced.
    /// Arguments are converted with the invariant culture; a missing key returns the key.
    /// </summary>
    public string T(string key, params object[] args)
    {
        string template = T(key);
        if (args == null || args.Length == 0)
        {
            return template;
        }

        var values = new string[args.Length];
        for (int index = 0; index < args.Length; index++)
        {
            values[index] = Convert.ToString(args[index], CultureInfo.InvariantCulture) ?? string.Empty;
        }

        return MessageFormatter.Format(template, values);
    }
}
