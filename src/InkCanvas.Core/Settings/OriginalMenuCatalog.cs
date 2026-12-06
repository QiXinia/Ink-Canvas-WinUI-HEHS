using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;

namespace InkCanvas.Core.Settings;

/// <summary>
/// Menu labels, palette colours, and control ranges transcribed from the WPF menu at
/// commit 8b2c95b. Keep persistence values in the owning settings model.
/// </summary>
public static class OriginalMenuCatalog
{
    public readonly record struct Swatch(string Name, InkColor DarkTheme, InkColor LightTheme);

    // These labels are resolved lazily so they reflect the active locale even though the
    // catalog is declared before Loc.Initialize runs.
    public static IReadOnlyList<Swatch> PenColors => Array.AsReadOnly(new[]
    {
        new Swatch(Loc.T("settings.inkOptions.color.black"), InkColor.Opaque(0, 0, 0), InkColor.Opaque(0, 0, 0)),
        new Swatch(Loc.T("settings.inkOptions.color.white"), InkColor.Opaque(255, 255, 255), InkColor.Opaque(255, 255, 255)),
        new Swatch(Loc.T("settings.inkOptions.color.red"), InkColor.Opaque(220, 38, 38), InkColor.Opaque(239, 68, 68)),
        new Swatch(Loc.T("settings.inkOptions.color.pink"), InkColor.Opaque(147, 51, 234), InkColor.Opaque(236, 72, 153)),
        new Swatch(Loc.T("settings.inkOptions.color.orange"), InkColor.Opaque(234, 88, 12), InkColor.Opaque(249, 115, 22)),
        new Swatch(Loc.T("settings.inkOptions.color.yellow"), InkColor.Opaque(234, 179, 8), InkColor.Opaque(250, 204, 21)),
        new Swatch(Loc.T("settings.inkOptions.color.green"), InkColor.Opaque(22, 163, 74), InkColor.Opaque(34, 197, 94)),
        new Swatch(Loc.T("settings.inkOptions.color.cyan"), InkColor.Opaque(13, 148, 136), InkColor.Opaque(20, 184, 166)),
        new Swatch(Loc.T("settings.inkOptions.color.blue"), InkColor.Opaque(37, 99, 235), InkColor.Opaque(59, 130, 246)),
    });

    public static IReadOnlyList<Swatch> HighlighterColors => Array.AsReadOnly(new[]
    {
        new Swatch(Loc.T("settings.inkOptions.highlighterColor.red"), InkColor.Opaque(220, 38, 38), InkColor.Opaque(220, 38, 38)),
        new Swatch(Loc.T("settings.inkOptions.highlighterColor.orange"), InkColor.Opaque(234, 88, 12), InkColor.Opaque(234, 88, 12)),
        new Swatch(Loc.T("settings.inkOptions.highlighterColor.yellow"), InkColor.Opaque(234, 179, 8), InkColor.Opaque(234, 179, 8)),
        new Swatch(Loc.T("settings.inkOptions.highlighterColor.green"), InkColor.Opaque(22, 163, 74), InkColor.Opaque(22, 163, 74)),
        new Swatch(Loc.T("settings.inkOptions.highlighterColor.cyan"), InkColor.Opaque(13, 148, 136), InkColor.Opaque(13, 148, 136)),
        new Swatch(Loc.T("settings.inkOptions.highlighterColor.blue"), InkColor.Opaque(37, 99, 235), InkColor.Opaque(37, 99, 235)),
        new Swatch(Loc.T("settings.inkOptions.highlighterColor.purple"), InkColor.Opaque(147, 51, 234), InkColor.Opaque(147, 51, 234)),
    });

    public static IReadOnlyList<string> PenNibs => Array.AsReadOnly(new[]
    {
        Loc.T("settings.inkOptions.nib.round"), Loc.T("settings.inkOptions.nib.ellipse"),
    });

    public static IReadOnlyList<string> PenStyles => Array.AsReadOnly(new[]
    {
        Loc.T("settings.inkOptions.style.tail"), Loc.T("settings.inkOptions.style.velocity"), Loc.T("settings.inkOptions.style.none"),
        Loc.T("settings.inkOptions.style.smooth"), Loc.T("settings.inkOptions.style.soft"), Loc.T("settings.inkOptions.style.natural"),
        Loc.T("settings.inkOptions.style.calligraphy"), Loc.T("settings.inkOptions.style.inkWash"),
    });

    public static TaperKind ToTaperKind(int style) => style switch
    {
        1 => TaperKind.Velocity,
        2 => TaperKind.None,
        3 => TaperKind.SmoothPen,
        4 => TaperKind.SoftPen,
        5 => TaperKind.Natural,
        6 => TaperKind.Calligraphy,
        7 => TaperKind.InkWash,
        _ => TaperKind.Tail,
    };

    public static int ToPenStyle(TaperKind kind) => kind switch
    {
        TaperKind.Velocity => 1,
        TaperKind.None => 2,
        TaperKind.SmoothPen => 3,
        TaperKind.SoftPen => 4,
        TaperKind.Natural => 5,
        TaperKind.Calligraphy => 6,
        TaperKind.InkWash => 7,
        _ => 0,
    };

    private static readonly float[] EraserFactors = { .5f, .8f, 1f, 1.25f, 1.8f };
    public static float ToEraserRadius(int size) => 45 * EraserFactors[Math.Clamp(size, 0, EraserFactors.Length - 1)];

    public const double EraserDiameterMinimum = 10;
    public const double EraserDiameterMaximum = 200;

    public static double GetEraserDiameter(CanvasSettings settings) => settings.EraserDiameter is double diameter && double.IsFinite(diameter)
        ? Math.Clamp(diameter, EraserDiameterMinimum, EraserDiameterMaximum)
        : ToEraserRadius(settings.EraserSize) * 2;

    public static float ToEraserRadius(CanvasSettings settings) => (float)(GetEraserDiameter(settings) / 2);

    public static IReadOnlyList<string> EraserSizes => Array.AsReadOnly(new[]
    {
        Loc.T("settings.inkOptions.eraserSize.small"), Loc.T("settings.inkOptions.eraserSize.smaller"), Loc.T("settings.inkOptions.eraserSize.medium"),
        Loc.T("settings.inkOptions.eraserSize.larger"), Loc.T("settings.inkOptions.eraserSize.large"),
    });

    public static IReadOnlyList<string> EraserModes => Array.AsReadOnly(new[]
    {
        Loc.T("settings.inkOptions.eraserMode.icon"), Loc.T("settings.inkOptions.eraserMode.area"), Loc.T("settings.inkOptions.eraserMode.stroke"),
        Loc.T("settings.inkOptions.eraserMode.lasso"), Loc.T("settings.inkOptions.eraserMode.smart"),
    });

    public static IReadOnlyList<int> AutoDeleteDays { get; } = Array.AsReadOnly(new[]
    {
        1, 3, 5, 7, 15, 30, 60, 100, 365,
    });

    public static IReadOnlyList<string> ThemeOptions => Array.AsReadOnly(new[]
    {
        Loc.T("settings.inkOptions.theme.light"), Loc.T("settings.inkOptions.theme.dark"), Loc.T("settings.inkOptions.theme.system"),
    });

    public const double PenWidthMinimum = 1;
    public const double PenWidthMaximum = 30;
    public const double HighlighterWidthMaximum = 120;
    public const double PenWidthStep = 1;
    public const double HighlighterOpacityMinimum = 0;
    public const double HighlighterOpacityMaximum = 100;
    public const double HighlighterOpacityStep = 1;

    public static double ToHighlighterOpacityPercent(int alpha) =>
        Math.Round(Math.Clamp(alpha, 0, 255) * 100d / 255, MidpointRounding.AwayFromZero);

    public static int ToStoredHighlighterAlpha(double percent) =>
        (int)Math.Round(Math.Clamp(percent, 0, 100) * 255 / 100, MidpointRounding.AwayFromZero);

    public static double ToStoredPenWidth(double menuWidth) => menuWidth / 2;

    public static double ToMenuPenWidth(double storedWidth) => storedWidth * 2;
}
