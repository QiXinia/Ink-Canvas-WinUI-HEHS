namespace InkCanvas.Core.Localization;

/// <summary>
/// Static facade bound by <c>AppServices</c> before the UI is built.
/// Every member is safe to call before initialization: text falls back to the key and
/// direction falls back to left-to-right, so startup ordering can never throw here.
/// </summary>
public static class Loc
{
    private static volatile LocalizationService _service;

    /// <summary>Binds the active service. Passing <c>null</c> restores the uninitialized state.</summary>
    public static void Initialize(LocalizationService service)
    {
        _service = service;
    }

    /// <summary>Locale tag of the active table, or <c>en-US</c> before initialization.</summary>
    public static string CurrentTag => _service?.CurrentTag ?? "en-US";

    /// <summary>Whether the active locale is right-to-left (false before initialization).</summary>
    public static bool IsRightToLeft => _service?.IsRightToLeft ?? false;

    /// <summary>Returns the localized string, or <paramref name="key"/> when unbound or missing.</summary>
    public static string T(string key)
    {
        return _service != null ? _service.T(key) : key;
    }

    /// <summary>Returns the localized string with placeholders replaced, or the key when unbound.</summary>
    public static string T(string key, params object[] args)
    {
        return _service != null ? _service.T(key, args) : key;
    }
}
