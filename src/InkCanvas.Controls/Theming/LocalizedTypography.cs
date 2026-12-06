using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.Controls.Theming;

/// <summary>
/// Applies the active UI language's typography and reading direction to a window root.
/// <para>
/// Font choices come from <see cref="BuiltinLocales"/>, the same table that drives the
/// HarmonyOS port, so both platforms pick the same family per locale (DIP↔vp parity).
/// Nothing is cached statically: <see cref="Loc"/> may change only at startup, but keeping
/// this helper stateless avoids freezing a WinUI object before the UI thread is ready.
/// </para>
/// </summary>
public static class LocalizedTypography
{
    private const string DefaultFontFamily = "Segoe UI";

    /// <summary>
    /// Returns the Windows UI font family for <paramref name="tag"/>: an exact locale match,
    /// then the primary-language match (<c>ja-JP</c> → <c>ja</c>), otherwise
    /// <see cref="DefaultFontFamily"/>.
    /// </summary>
    public static string ResolveFontFamily(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return DefaultFontFamily;
        }

        string wanted = tag.Trim();

        BuiltinLocale exact = BuiltinLocales.All.FirstOrDefault(locale =>
            string.Equals(locale.Tag, wanted, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return string.IsNullOrWhiteSpace(exact.WindowsFont) ? DefaultFontFamily : exact.WindowsFont;
        }

        int separator = wanted.IndexOf('-');
        string primary = separator > 0 ? wanted[..separator] : wanted;
        foreach (BuiltinLocale locale in BuiltinLocales.All)
        {
            if (string.Equals(PrimaryLanguage(locale.Tag), primary, StringComparison.OrdinalIgnoreCase))
            {
                return string.IsNullOrWhiteSpace(locale.WindowsFont) ? DefaultFontFamily : locale.WindowsFont;
            }
        }

        return DefaultFontFamily;
    }

    /// <summary>
    /// Sets the root's font family and flow direction from <see cref="Loc"/>. The font family
    /// lives on <see cref="Control"/> (and <see cref="TextBlock"/>) rather than on every
    /// <see cref="FrameworkElement"/>, so it is assigned when the root is one of those; a plain
    /// panel still receives the correct <see cref="FrameworkElement.FlowDirection"/>.
    /// </summary>
    public static void Apply(FrameworkElement root)
    {
        if (root is null)
        {
            return;
        }

        var family = new FontFamily(ResolveFontFamily(Loc.CurrentTag));
        switch (root)
        {
            case Control control:
                control.FontFamily = family;
                break;
            case TextBlock text:
                text.FontFamily = family;
                break;
        }

        root.FlowDirection = Loc.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    }

    private static string PrimaryLanguage(string tag)
    {
        if (string.IsNullOrEmpty(tag))
        {
            return string.Empty;
        }

        int separator = tag.IndexOf('-');
        return separator <= 0 ? tag : tag[..separator];
    }
}
