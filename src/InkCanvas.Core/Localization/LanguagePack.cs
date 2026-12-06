namespace InkCanvas.Core.Localization;

/// <summary>
/// A language pack that has been found on disk (bundled or user-installed).
/// <para>
/// Pure data: the manifest fields are denormalized here so callers can list packs without
/// re-reading <c>langpack.json</c>. <paramref name="Directory"/> is always an absolute path.
/// </para>
/// </summary>
/// <param name="Id">Unique pack id, for example <c>inkcanvas.lang.zh-hans</c>.</param>
/// <param name="Name">Display name in the language itself.</param>
/// <param name="Locale">Locale tag from <c>parity/i18n/locales.json</c>.</param>
/// <param name="Version">Pack version (parsable by <see cref="System.Version"/>).</param>
/// <param name="ApiVersion">Host loading protocol version; Task 4 supports only <c>1</c>.</param>
/// <param name="Directory">Absolute directory containing <c>langpack.json</c> and the strings file.</param>
public sealed record LanguagePack(
    string Id,
    string Name,
    string Locale,
    string Version,
    int ApiVersion,
    string Directory);
