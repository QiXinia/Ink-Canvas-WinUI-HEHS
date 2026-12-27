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
    /// Applies localized typography and reading direction to a window's content when it has
    /// already been built. Top-level windows call this at the end of construction; the content
    /// root then propagates both properties to descendants through WinUI inheritance.
    /// </summary>
    public static void ApplyToWindow(Window window)
    {
        if (window?.Content is FrameworkElement root)
        {
            Apply(root);
        }
    }

    /// <summary>
    /// Applies the locale's reading direction to <paramref name="root"/> and its visual subtree,
    /// and the locale font family to every text-bearing element found in it. Runs at most
    /// <see cref="MaxDepth"/> levels deep and visits each element once, so a template or a
    /// pathological tree cannot recurse forever.
    /// </summary>
    public static void Apply(FrameworkElement root)
    {
        if (root is null)
        {
            return;
        }

        bool rightToLeft = Loc.IsRightToLeft;
        root.FlowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        var family = new FontFamily(ResolveFontFamily(Loc.CurrentTag));
        ApplyFonts(root, family, rightToLeft, new HashSet<DependencyObject>(), depth: 0);
    }

    private const int MaxDepth = 64;

    private static void ApplyFonts(DependencyObject node, FontFamily family, bool rightToLeft,
        HashSet<DependencyObject> visited, int depth)
    {
        if (node is null || depth > MaxDepth || !visited.Add(node))
        {
            return;
        }

        switch (node)
        {
            case Microsoft.UI.Xaml.Controls.FontIcon icon:
                // FontIcon's local FontFamily and Glyph belong to its icon contract.
                // Localization must not replace a caller's bundled or system icon face.
                break;
            case Control control:
                control.FontFamily = family;
                break;
            case TextBlock text when text.FontFamily?.Source.Contains("FluentSystemIcons", StringComparison.OrdinalIgnoreCase) == true:
                if (rightToLeft) text.TextAlignment = TextAlignment.Right;
                break;
            case TextBlock text:
                text.FontFamily = family;
                if (rightToLeft) text.TextAlignment = TextAlignment.Right;
                break;
            case RichTextBlock rich:
                rich.FontFamily = family;
                if (rightToLeft) rich.TextAlignment = TextAlignment.Right;
                break;
            case ContentPresenter presenter:
                presenter.FontFamily = family;
                break;
        }

        int count;
        try { count = VisualTreeHelper.GetChildrenCount(node); }
        catch (Exception) { return; }

        for (int index = 0; index < count; index++)
        {
            ApplyFonts(VisualTreeHelper.GetChild(node, index), family, rightToLeft, visited, depth + 1);
        }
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
