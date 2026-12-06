namespace InkCanvas.Core.Localization;

/// <summary>
/// Metadata for one supported UI locale, mirroring an entry of <c>parity/i18n/locales.json</c>.
/// Populated by the Task 7 generator into <c>BuiltinLocales.cs</c>.
/// </summary>
/// <param name="Tag">Locale tag as stored in the metadata, for example <c>zh-Hant-TW</c>.</param>
/// <param name="DisplayName">English name shown in the settings language list.</param>
/// <param name="NativeName">Name in the locale itself.</param>
/// <param name="Platforms">Platforms the locale ships on: <c>windows</c>, <c>harmony</c>.</param>
/// <param name="IsRightToLeft">Whether the locale uses a right-to-left script.</param>
/// <param name="WindowsFont">Preferred Windows UI font family.</param>
/// <param name="HarmonyFont">Preferred HarmonyOS UI font family.</param>
/// <param name="PackId">Language-pack id, or <c>null</c> for the built-in en-US baseline.</param>
public sealed record LocaleInfo(
    string Tag,
    string DisplayName,
    string NativeName,
    IReadOnlyList<string> Platforms,
    bool IsRightToLeft,
    string WindowsFont,
    string HarmonyFont,
    string PackId);
