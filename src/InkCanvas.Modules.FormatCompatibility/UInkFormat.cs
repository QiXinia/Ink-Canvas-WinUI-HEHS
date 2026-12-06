using System.Buffers;
using System.Numerics;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using MessagePack;

namespace InkCanvas.Modules.FormatCompatibility;

internal sealed partial class UInkFormat : IBoardFormatExtension
{
    private const int MaxPages = 1000;
    private const int MaxBlocks = 500_000;
    private const int MaxPoints = 4_000_000;
    private const int MaxStrokePoints = 250_000;
    private const int MaxBytes = 128 * 1024 * 1024;
    private const int MaxImageBytes = 24 * 1024 * 1024;
    public string Extension => ".uink";
    public string Label => "UInk 1.1";
    private const string CompanionFileSuffix = ".extra";
    public string CompanionSuffix => CompanionFileSuffix;

    public Task<IReadOnlyList<BoardFormatPage>> ReadAsync(string path, CancellationToken token = default) =>
        Task.Run<IReadOnlyList<BoardFormatPage>>(() => Read(path, token), token);

    public Task WriteAsync(string path, IReadOnlyList<BoardFormatPage> pages, CancellationToken token = default) =>
        Task.Run(() => Write(path, pages, token), token);

    private readonly record struct LayerKey(Guid Workspace, Guid Device, Guid Page, int Layer);
    private sealed class Layer(LayerKey key, int index, int sequence, Matrix3x2 view, BoardBackground background)
    {
        public LayerKey Key { get; } = key;
        public int Index { get; } = index;
        public int Sequence { get; } = sequence;
        public Matrix3x2 View { get; } = view;
        public BoardBackground Background { get; } = background;
        public List<InkStroke> Strokes { get; } = [];
        public List<BoardImageAsset> Images { get; } = [];
        public List<ShapePart> Parts { get; } = [];
    }

    private static BoardFormatPage[] Read(string path, CancellationToken token)
    {
        using var file = File.OpenRead(path);
        if (file.Length is <= 0 or > MaxBytes) throw new InvalidDataException(Loc.T("modules.other.formatCompatibility.errors.fileSize"));
        var bytes = new byte[checked((int)file.Length)];
        file.ReadExactly(bytes);
        var reader = new MessagePackReader(bytes);
        if (reader.ReadArrayHeader() != 7 || reader.ReadUInt16() != 0 || reader.ReadUInt16() is < 10 or >= 20 ||
            reader.ReadStringSequence() is not { Length: 36, IsSingleSegment: true } fileIdBytes ||
            !Guid.TryParse(System.Text.Encoding.ASCII.GetString(fileIdBytes.FirstSpan), out var fileId) || fileId == Guid.Empty)
            throw new InvalidDataException(Loc.T("modules.other.formatCompatibility.errors.header"));
        _ = reader.ReadUInt32();
        _ = reader.ReadUInt32();
        _ = reader.ReadUInt32();
        _ = reader.ReadUInt64();

        using var resources = new ResourceReader(path + CompanionFileSuffix, token);
        var layers = new Dictionary<LayerKey, Layer>();
        Layer current = null;
        int blocks = 0, pointBudget = MaxPoints;
        while (!reader.End)
        {
            token.ThrowIfCancellationRequested();
            if (++blocks > MaxBlocks) throw new InvalidDataException(Loc.T("modules.other.formatCompatibility.errors.tooManyBlocks"));
            var next = reader;
            try { SkipValue(ref next, 0); }
            catch (Exception ex) when (ex is EndOfStreamException or MessagePackSerializationException or OverflowException) { break; }
            var block = reader.Clone(reader.Sequence.Slice(reader.Position, next.Position));
            reader = next;
            if (block.NextMessagePackType != MessagePackType.Map) continue;
            try
            {
                var fields = ReadMap(ref block);
                int type = Integer(fields, "type", -1);
                if (type == 2)
                {
                    current = null;
                    int layerIndex = Integer(fields, "layerIndex", 0);
                    int pageIndex = Integer(fields, "pageIndex", 0);
                    var pageId = Uuid(fields, "pageGuid");
                    if (pageId == Guid.Empty || pageIndex < 0 || layerIndex is < 0 or >= InkStroke.MaximumInkLayers) continue;
                    var key = new LayerKey(Uuid(fields, "workspaceGuid"), Uuid(fields, "deviceGuid"), pageId, layerIndex);
                    current = new Layer(key, pageIndex, blocks, ReadView(fields), ReadBackground(fields));
                    layers[key] = current;
                    continue;
                }
                if (current is null) continue;
                switch (type)
                {
                    case 3:
                        if (ReadInk(fields, current.Key.Layer, blocks, ref pointBudget) is { } ink) current.Strokes.Add(ink);
                        break;
                    case 4:
                        if (resources.Read(fields, blocks) is { } image) current.Images.Add(image);
                        break;
                    case 5:
                        ReadShape(fields, current, blocks, ref pointBudget);
                        break;
                    case 6:
                        if (Integer(fields, "contentId", -1) < 0 || Integer(fields, "undoId", -1) < 0) break;
                        current.Strokes.Clear();
                        current.Images.Clear();
                        current.Parts.Clear();
                        break;
                }
            }
            catch (Exception ex) when (ex is EndOfStreamException or MessagePackSerializationException or OverflowException)
            {
                // The object boundary is known. Isolate malformed fields to this block.
            }
        }

        var pages = layers.Values.GroupBy(layer => (layer.Key.Workspace, layer.Key.Page))
            .OrderBy(group => group.Min(layer => layer.Sequence))
            .GroupBy(group => group.Key.Workspace)
            .SelectMany(workspace => workspace.OrderBy(group => group.MaxBy(layer => layer.Sequence).Index)
                .ThenBy(group => group.Max(layer => layer.Sequence)))
            .Take(MaxPages + 1)
            .Select(group =>
            {
                var ordered = group.OrderBy(layer => layer.Key.Layer).ThenBy(layer => layer.Sequence).ToArray();
                foreach (var layer in ordered) CompleteShapeGroups(layer);
                return new BoardFormatPage(group.Key.Page, ordered[0].View, ordered[0].Background,
                    ordered[^1].Key.Layer + 1, ordered.SelectMany(layer => layer.Strokes).ToArray(),
                    ordered.SelectMany(layer => layer.Images).ToArray());
            }).ToArray();
        if (pages.Length is 0 or > MaxPages) throw new InvalidDataException(Loc.T("modules.other.formatCompatibility.errors.noPages"));
        return pages;
    }

    private static void SkipValue(ref MessagePackReader reader, int depth)
    {
        if (depth >= 24) throw new MessagePackSerializationException(Loc.T("modules.other.formatCompatibility.errors.nested"));
        int children = reader.NextMessagePackType switch
        {
            MessagePackType.Array => reader.ReadArrayHeader(),
            MessagePackType.Map => checked(reader.ReadMapHeader() * 2),
            _ => -1
        };
        if (children < 0) reader.Skip();
        else for (int i = 0; i < children; i++) SkipValue(ref reader, depth + 1);
    }

    private static Dictionary<string, ReadOnlySequence<byte>> ReadMap(ref MessagePackReader reader)
    {
        int count = reader.ReadMapHeader();
        if (count > 256) throw new MessagePackSerializationException(Loc.T("modules.other.formatCompatibility.errors.tooManyFields"));
        var fields = new Dictionary<string, ReadOnlySequence<byte>>(count, StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            var key = reader.ReadStringSequence();
            var value = reader.ReadRaw();
            if (key is { Length: > 0 and <= 64 } name)
            {
                string decoded = name.IsSingleSegment ? System.Text.Encoding.UTF8.GetString(name.FirstSpan) :
                    System.Text.Encoding.UTF8.GetString(name.ToArray());
                if (!fields.TryAdd(decoded, value)) throw new MessagePackSerializationException(Loc.T("modules.other.formatCompatibility.errors.duplicateField"));
            }
        }
        return fields;
    }

    private static int Integer(Dictionary<string, ReadOnlySequence<byte>> fields, string key, int fallback = 0) =>
        fields.TryGetValue(key, out var value) ? new MessagePackReader(value).ReadInt32() : fallback;

    private static float Number(Dictionary<string, ReadOnlySequence<byte>> fields, string key, float fallback = 0)
    {
        float value = fields.TryGetValue(key, out var data) ? new MessagePackReader(data).ReadSingle() : fallback;
        return float.IsFinite(value) && MathF.Abs(value) <= 1e8f ? value : fallback;
    }

    private static string String(Dictionary<string, ReadOnlySequence<byte>> fields, string key) =>
        fields.TryGetValue(key, out var value) && value.Length <= 1024 ? new MessagePackReader(value).ReadString() : null;

    private static Guid Uuid(Dictionary<string, ReadOnlySequence<byte>> fields, string key) =>
        Guid.TryParse(String(fields, key), out var guid) ? guid : Guid.Empty;

    private static Dictionary<string, ReadOnlySequence<byte>> Map(Dictionary<string, ReadOnlySequence<byte>> fields, string key)
    {
        if (!fields.TryGetValue(key, out var data)) return null;
        var reader = new MessagePackReader(data);
        return ReadMap(ref reader);
    }

    private static InkColor Color(Dictionary<string, ReadOnlySequence<byte>> fields)
    {
        var color = Map(fields, "color");
        uint rgb = color is not null && color.TryGetValue("fallback", out var raw) ? new MessagePackReader(raw).ReadUInt32() : 0;
        var alpha = (byte)MathF.Round(Math.Clamp(Number(fields, "opacity", 1), 0, 1) * 255);
        return InkColor.FromPackedArgb((rgb & 0xffffff) | ((uint)alpha << 24));
    }

    private static Matrix3x2 ReadView(Dictionary<string, ReadOnlySequence<byte>> fields)
    {
        if (Map(fields, "viewport") is not { } view) return Matrix3x2.Identity;
        float scale = Number(view, "scale", 1);
        if (scale <= 0) return Matrix3x2.Identity;
        return new(scale, 0, 0, scale, -Number(view, "x") * scale, -Number(view, "y") * scale);
    }

    private static BoardBackground ReadBackground(Dictionary<string, ReadOnlySequence<byte>> fields)
    {
        if (Map(fields, "background") is not { } paper) return BoardBackground.White;
        if (Integer(paper, "pattern") is 1 or 2) return BoardBackground.Grid;
        var color = Color(paper);
        if (color.G > color.R * 1.3f && color.G > color.B * 1.3f) return BoardBackground.Green;
        return color.R + color.G + color.B < 384 ? BoardBackground.Black : BoardBackground.White;
    }

    private static InkStroke ReadInk(Dictionary<string, ReadOnlySequence<byte>> fields, int layer, long order, ref int budget)
    {
        int type = Integer(fields, "inkType", -1);
        if (type <= 0 || !fields.TryGetValue("points", out var data)) return null;
        var reader = new MessagePackReader(data);
        int length = reader.ReadArrayHeader();
        if (length <= 0 || length > MaxStrokePoints || length > budget) throw new InvalidDataException(Loc.T("modules.other.formatCompatibility.errors.strokePoints"));
        budget -= length;
        var points = new InkPoint[length];
        double x = 0, y = 0;
        float maxWidth = 0;
        for (int i = 0; i < length; i++)
        {
            var point = ReadPoint(ref reader, readWidth: true);
            x += point.X; y += point.Y;
            if (Math.Abs(x) > 1e8 || Math.Abs(y) > 1e8 || point.Width <= 0) return null;
            maxWidth = Math.Max(maxWidth, point.Width);
            points[i] = new((float)x, (float)y, .5f, point.Width, i);
        }
        return MakeStroke(points, Color(fields), maxWidth, type is 2 or 3, layer, order);
    }

    private static InkPoint ReadPoint(ref MessagePackReader reader, bool readWidth)
    {
        int count = reader.ReadMapHeader();
        if (count > 32) throw new MessagePackSerializationException(Loc.T("modules.other.formatCompatibility.errors.invalidCoordinates"));
        float x = float.NaN, y = float.NaN, width = readWidth ? float.NaN : 1;
        for (int i = 0; i < count; i++)
        {
            var key = reader.ReadStringSequence();
            var span = key is { IsSingleSegment: true } name ? name.FirstSpan : default;
            if (span.SequenceEqual("x"u8)) x = reader.ReadSingle();
            else if (span.SequenceEqual("y"u8)) y = reader.ReadSingle();
            else if (readWidth && span.SequenceEqual("width"u8)) width = reader.ReadSingle();
            else reader.Skip();
        }
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(width) || MathF.Abs(x) > 1e8f ||
            MathF.Abs(y) > 1e8f || width is <= 0 or > 100000)
            throw new MessagePackSerializationException(Loc.T("modules.other.formatCompatibility.errors.invalidWidth"));
        return new(x, y, .5f, width, 0);
    }

    private static InkStroke MakeStroke(IReadOnlyList<InkPoint> points, InkColor color, float width, bool highlighter, int layer, long order)
    {
        var stroke = new InkStroke(new StrokeAttributes
        {
            Color = color,
            BaseWidth = width,
            TaperKind = TaperKind.None,
            IsHighlighter = highlighter,
            HighlighterAlpha = color.A
        }) { InkLayerIndex = layer, LayerOrder = order };
        stroke.RestorePoints(points);
        stroke.Complete();
        return stroke;
    }
}
