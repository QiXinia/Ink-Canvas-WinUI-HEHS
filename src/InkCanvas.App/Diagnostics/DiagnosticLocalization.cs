using InkCanvas.Core.Localization;

namespace InkCanvas.App.Diagnostics;

/// <summary>
/// Pins the runtime diagnostics to the bundled zh-Hans pack so their Chinese assertions hold
/// on any host language.
/// <para>
/// Diagnostics live outside the normal <c>AppServices</c> startup path and run before the
/// UI locale is resolved, but many of them compare against Chinese strings captured from the
/// product UI. On an en-US host they would otherwise see English and fail. Only
/// <c>--*check=</c> switches are affected; <c>--languagecheck=</c> deliberately exercises the
/// real startup locale and is excluded. If the pack is missing or unreadable, <see cref="Loc"/>
/// is left untouched and the diagnostic sees the host's default state.
/// </para>
/// </summary>
internal static class DiagnosticLocalization
{
    private const string PacksFolder = "LanguagePacks";
    private const string ChinesePackId = "inkcanvas.lang.zh-hans";
    private const string ChineseTag = "zh-Hans";

    /// <summary>
    /// The service bound to <see cref="Loc"/> for diagnostics, or <c>null</c> when no
    /// diagnostic pack was installed. <see cref="AppServices"/> honors this instead of
    /// resolving the saved/system locale so the pin survives composition.
    /// </summary>
    internal static LocalizationService ForcedService { get; private set; }

    /// <summary>
    /// When <paramref name="args"/> contains a diagnostic <c>--*check=</c> switch, loads the
    /// bundled zh-Hans pack over <see cref="BuiltinStrings.EnUs"/> and binds <see cref="Loc"/>
    /// to it. No-op (including when the pack is absent) otherwise.
    /// </summary>
    public static void UseChineseForDiagnostics(string[] args)
    {
        if (args is null || !args.Any(IsDiagnosticSwitch))
        {
            return;
        }

        string packsRoot = Path.Combine(AppContext.BaseDirectory, PacksFolder);
        string packDirectory = Path.Combine(packsRoot, ChinesePackId);
        if (!Directory.Exists(packDirectory))
        {
            return;
        }

        try
        {
            // The user directory only exists for imported packs; Discover skips it when absent.
            var store = new LanguagePackStore(packsRoot, Path.Combine(AppContext.BaseDirectory, PacksFolder + ".User"));
            LanguagePack pack = store.Discover().FirstOrDefault(candidate =>
                string.Equals(candidate.Locale, ChineseTag, StringComparison.OrdinalIgnoreCase));
            if (pack is null)
            {
                return;
            }

            var strings = new Dictionary<string, string>(BuiltinStrings.EnUs, StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> pair in store.LoadStrings(pack))
            {
                strings[pair.Key] = pair.Value;
            }

            var service = new LocalizationService(ChineseTag, strings, isRightToLeft: false);
            ForcedService = service;
            Loc.Initialize(service);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or System.Text.Json.JsonException
            or InvalidDataException
            or ArgumentException
            or NotSupportedException
            or System.Security.SecurityException)
        {
            // A missing or corrupt pack must not break a diagnostic run: keep the previous Loc.
        }
    }

    private static bool IsDiagnosticSwitch(string argument)
    {
        if (string.IsNullOrEmpty(argument)
            || !argument.StartsWith("--", StringComparison.Ordinal))
        {
            return false;
        }

        int marker = argument.IndexOf("check=", StringComparison.OrdinalIgnoreCase);
        if (marker <= 2)
        {
            return false;
        }

        string name = argument[2..marker];
        if (name.Length == 0 || name.Contains('='))
        {
            return false;
        }

        // --languagecheck= must observe the real startup locale and fonts.
        return !string.Equals(name, "language", StringComparison.OrdinalIgnoreCase);
    }
}
