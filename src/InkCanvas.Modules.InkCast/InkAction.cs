using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using InkCanvas.Core.Ink;

namespace InkCanvas.Modules.InkCast;

/// <summary>
/// A data-only plugin command. The payload is a whitelist of .icink rendering fields.
/// Never include the original document, object IDs, embedded media, provider definitions or file paths.
/// </summary>
internal sealed record InkAction
{
    internal const int MaxBytes = 1 << 20;
    internal const string Insert = "ink.insert";
    private static readonly JsonSerializerOptions Options = new()
    {
        MaxDepth = 6,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public required int Version { get; init; }
    public required string Action { get; init; }
    public required Stroke[] Strokes { get; init; }

    internal sealed record Stroke
    {
        public required uint Color { get; init; }
        public required float Width { get; init; }
        public bool Highlighter { get; init; }
        public byte HighlighterAlpha { get; init; } = 96;
        public int Taper { get; init; }
        public int Nib { get; init; }
        public float NibRotation { get; init; }
        public bool Shape { get; init; }
        public int InkWashSeed { get; init; }
        public Brush InkWash { get; init; } = Brush.From(InkWashBrushOptions.Default);
        public required float[][] Points { get; init; }
    }

    internal sealed record Brush
    {
        public required float Dryness { get; init; }
        public required float Angle { get; init; }
        public required float Flatness { get; init; }

        internal InkWashBrushOptions ToOptions() => new(Dryness, Angle, Flatness);
        internal static Brush From(InkWashBrushOptions value) =>
            new() { Dryness = value.Dryness, Angle = value.Angle, Flatness = value.Flatness };
    }

    internal int PointCount => Strokes.Sum(s => s.Points.Length);

    internal static InkAction Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is 0 or > MaxBytes) throw new InvalidDataException();
        foreach (byte value in bytes)
            if (value >= 128 || value == '\\') throw new InvalidDataException();
        try
        {
            var action = JsonSerializer.Deserialize<InkAction>(bytes, Options) ?? throw new InvalidDataException();
            action.Validate();
            return action;
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid InkCast template.", ex); }
    }

    internal byte[] Encode()
    {
        Validate();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(this, Options);
        return bytes.Length <= MaxBytes ? bytes : throw new InvalidDataException();
    }

    private void Validate()
    {
        if (Version != 1 || Action != Insert || Strokes is not { Length: > 0 and <= 256 }) throw new InvalidDataException();
        int count = 0;
        foreach (var stroke in Strokes)
        {
            if (stroke?.Points is not { Length: > 0 and <= 4096 } || (count += stroke.Points.Length) > 16384 ||
                !(stroke.Width is >= .5f and <= 120) || stroke.Nib is < 0 or > 1 || stroke.Taper is < 0 or > 7 ||
                !(Math.Abs(stroke.NibRotation) <= 10000) || stroke.InkWash is null ||
                stroke.InkWash.ToOptions() != stroke.InkWash.ToOptions().Normalize())
                throw new InvalidDataException();
            foreach (var p in stroke.Points)
            {
                if (p is not { Length: 5 or 8 } ||
                    !(Math.Abs(p[0]) <= 100000 && Math.Abs(p[1]) <= 100000 &&
                      p[2] is >= 0 and <= 1 && p[3] is >= 0 and <= 512 && p[4] is >= 0 and <= 86400000) ||
                    p.Length == 8 && !(Math.Abs(p[5]) <= 90 && Math.Abs(p[6]) <= 90 && p[7] is 0 or 1))
                    throw new InvalidDataException();
            }
        }
    }

    internal static InkAction Capture(IEnumerable<InkStroke> source)
    {
        List<Stroke> strokes = [];
        int total = 0;
        foreach (var stroke in source)
        {
            if (stroke.Count is 0 or > 4096 || strokes.Count == 256 || (total += stroke.Count) > 16384)
                throw new InvalidDataException();
            var a = stroke.Attributes;
            strokes.Add(new()
            {
                Color = a.Color.PackedArgb, Width = a.BaseWidth, Highlighter = a.IsHighlighter,
                HighlighterAlpha = a.HighlighterAlpha, Taper = (int)a.TaperKind, Nib = (int)a.Nib,
                NibRotation = a.NibRotation, Shape = stroke.IsRecognizedShape, InkWash = Brush.From(a.InkWash.Normalize()),
                InkWashSeed = a.InkWashSeed,
                Points = stroke.Points.Select(p => p.HasPressure || p.TiltX != 0 || p.TiltY != 0
                    ? new[] { p.X, p.Y, p.Pressure, p.Width, p.TimeMs, p.TiltX, p.TiltY, p.HasPressure ? 1f : 0f }
                    : new[] { p.X, p.Y, p.Pressure, p.Width, p.TimeMs }).ToArray()
            });
        }
        var result = new InkAction { Version = 1, Action = Insert, Strokes = strokes.ToArray() };
        result.Validate();
        return result;
    }

    /// <summary>Fit in screen coordinates first. The view may contain pan, zoom and rotation.</summary>
    internal InkStroke[] Place(Vector2 viewCentre, Matrix3x2 view)
    {
        Validate();
        if (!Matrix3x2.Invert(view, out var inverse) || !(viewCentre.X > 0 && viewCentre.Y > 0))
            throw new InvalidDataException();
        Vector2 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
        foreach (var p in Strokes.SelectMany(s => s.Points))
        {
            Vector2 pos = new(p[0], p[1]), radius = new(p[3] / 2);
            min = Vector2.Min(min, pos - radius);
            max = Vector2.Max(max, pos + radius);
        }
        Vector2 extent = Vector2.Max(Vector2.One, max - min);
        float scale = Math.Min(1f, 1.6f * Math.Min(viewCentre.X / extent.X, viewCentre.Y / extent.Y));
        var placement = Matrix3x2.CreateTranslation(-(min + max) / 2) * Matrix3x2.CreateScale(scale)
            * Matrix3x2.CreateTranslation(viewCentre) * inverse;
        return Strokes.Select(stroke =>
        {
            var result = new InkStroke(new()
            {
                Color = InkColor.FromPackedArgb(stroke.Color), BaseWidth = stroke.Width,
                IsHighlighter = stroke.Highlighter, HighlighterAlpha = stroke.HighlighterAlpha,
                TaperKind = (TaperKind)stroke.Taper, Nib = (PenNib)stroke.Nib, NibRotation = stroke.NibRotation,
                InkWash = stroke.InkWash.ToOptions(), InkWashSeed = stroke.InkWashSeed
            }) { IsRecognizedShape = stroke.Shape };
            result.RestorePoints(stroke.Points.Select(p => new InkPoint(p[0], p[1], p[2], p[3], p[4],
                p.Length == 8 && p[7] == 1, p.Length == 8 ? p[5] : 0, p.Length == 8 ? p[6] : 0)));
            result.Transform(placement);
            result.Complete();
            return result;
        }).ToArray();
    }
}
