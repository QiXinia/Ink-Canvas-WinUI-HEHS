using System.Text.Json;
using InkCanvas.Core.Ink;
using InkCanvas.Features.Board;

namespace InkCanvas.Modules.InfiniteBoard;

internal sealed record PaperColors(uint? Background = null, uint? Pattern = null);

internal sealed record CanvasPaper(BoardBackground Background = BoardBackground.Grid, float Spacing = 36, PaperColors Colors = null)
{
    internal CanvasPaper Normalize() => new(
        Enum.IsDefined(Background) ? Background : BoardBackground.Grid,
        float.IsFinite(Spacing) ? Math.Clamp(Spacing, 12, 160) : 36,
        Colors is { } colors && (colors.Background.HasValue || colors.Pattern.HasValue)
            ? new(colors.Background is uint background ? background | 0xff000000 : null,
                colors.Pattern is uint pattern ? pattern | 0xff000000 : null)
            : null);
}

internal sealed record CanvasBrush(uint? Color, float Width, PenNib Nib, TaperKind Taper, byte Opacity,
    float Rotation, InkWashBrushOptions InkWash)
{
    internal CanvasBrush Normalize(bool highlighter) => this with
    {
        Color = Color.HasValue ? Color.Value | 0xff000000 : null,
        Width = float.IsFinite(Width) ? Math.Clamp(Width, .5f, MaxWidth(highlighter, Taper)) : 2.5f,
        Nib = Enum.IsDefined(Nib) ? Nib : PenNib.Round,
        Taper = highlighter ? TaperKind.None : Enum.IsDefined(Taper) ? Taper : TaperKind.Tail,
        Opacity = highlighter ? Math.Max((byte)1, Opacity) : (byte)255,
        Rotation = float.IsFinite(Rotation) ? Rotation : 0,
        InkWash = InkWash.Normalize(),
    };

    internal static float MaxWidth(bool highlighter, TaperKind taper) => !highlighter && taper == TaperKind.InkWash ? 120 : 60;

    internal StrokeAttributes ToAttributes(bool highlighter) => new()
    {
        Color = InkColor.FromPackedArgb(Color ?? InkColor.Black.PackedArgb),
        BaseWidth = Width, Nib = Nib, TaperKind = Taper, HighlighterAlpha = Opacity,
        IsHighlighter = highlighter, NibRotation = Rotation, InkWash = InkWash,
    };
}

internal sealed record FavoritePen(Guid Id, string Name, bool Highlighter, CanvasBrush Brush);

internal sealed record InfiniteBoardOptions
{
    public CanvasPaper NewCanvasPaper { get; init; } = new();
    public bool ShowMinimap { get; init; }
    public bool TransparentPng { get; init; }
    public int WheelZoomPercent { get; init; } = 20;
    public bool TouchPan { get; init; } = true;
    public bool TouchZoom { get; init; } = true;
    public bool TouchRotation { get; init; }
    public Guid? StartupPen { get; init; }
    public FavoritePen[] Pens { get; init; } = [];
}

internal sealed class InfiniteBoardPreferences
{
    internal const int MaxPens = 24, MaxPenName = 40;
    private const int MaxFileBytes = 64 * 1024;
    private readonly string _path;
    internal InfiniteBoardOptions Options { get; private set; } = new();

    internal InfiniteBoardPreferences(string dataDirectory)
    {
        _path = Path.Combine(dataDirectory, "PluginData", "inkcanvas.infinite-board", "settings.json");
        try
        {
            if (new FileInfo(_path) is { Exists: true, Length: > 0 and <= MaxFileBytes }
                && JsonSerializer.Deserialize<InfiniteBoardOptions>(File.ReadAllBytes(_path)) is { } saved)
            {
                var pens = (saved.Pens ?? []).Where(pen => pen is { Brush: not null } && pen.Id != Guid.Empty
                    && !string.IsNullOrWhiteSpace(pen.Name) && pen.Name.Trim().Length <= MaxPenName)
                    .DistinctBy(pen => pen.Id).Take(MaxPens)
                    .Select(pen => pen with { Name = pen.Name.Trim(), Brush = pen.Brush.Normalize(pen.Highlighter) }).ToArray();
                Options = saved with
                {
                    NewCanvasPaper = (saved.NewCanvasPaper ?? new()).Normalize(),
                    WheelZoomPercent = Math.Clamp(saved.WheelZoomPercent, 5, 60),
                    Pens = pens,
                    StartupPen = pens.Any(pen => pen.Id == saved.StartupPen) ? saved.StartupPen : null,
                };
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Core.Diagnostics.FileLog.WriteLogToFile("无边画布设置读取失败 " + error.Message);
        }
    }

    internal void Save(InfiniteBoardOptions options)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        string temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(options));
            File.Move(temporary, _path, overwrite: true);
            Options = options;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
