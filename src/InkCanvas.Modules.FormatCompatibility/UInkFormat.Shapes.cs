using System.Buffers;
using System.Numerics;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using MessagePack;

namespace InkCanvas.Modules.FormatCompatibility;

internal sealed partial class UInkFormat
{
    private readonly record struct ShapePart(Guid Group, int PartIndex, int PartCount, int ContentId, int UndoId, long Order);

    private static void CompleteShapeGroups(Layer layer)
    {
        Dictionary<long, Guid> independent = null;
        foreach (var parts in layer.Parts.GroupBy(part => part.Group))
        {
            var ordered = parts.ToArray();
            var first = ordered[0];
            if (first.PartIndex == 0 && first.PartCount == ordered.Length && first.UndoId >= 0 && first.ContentId >= 0 &&
                ordered.Select((part, index) => part.PartIndex == index && part.UndoId == first.UndoId &&
                    part.ContentId == first.ContentId + index).All(matches => matches)) continue;
            independent ??= new();
            foreach (var part in ordered) independent[part.Order] = Guid.NewGuid();
        }
        if (independent is null) return;
        foreach (var stroke in layer.Strokes)
            if (stroke.LayerOrder is long order && independent.TryGetValue(order, out var id))
                stroke.ShapeSource = stroke.ShapeSource with { GroupId = id };
    }

    private static void ReadShape(Dictionary<string, ReadOnlySequence<byte>> fields, Layer layer, long order, ref int budget)
    {
        int type = Integer(fields, "shapeType", -1);
        if (type is < 0 or > 6 || Map(fields, "geometry") is not { } geometry) return;
        var outline = ReadOutline(type, geometry, ref budget);
        if (outline.Length < 2) return;
        bool closed = type >= 2;
        var part = Map(fields, "object");
        Guid group = part is null ? Guid.Empty : Uuid(part, "id");
        if (part is not null)
        {
            bool first = group != Guid.Empty;
            if (!first) group = Uuid(part, "ref");
            if (group != Guid.Empty) layer.Parts.Add(new(group, first ? 0 : Integer(part, "partIndex", -1),
                first ? Integer(part, "partCount", -1) : -1, Integer(fields, "contentId", -1), Integer(fields, "undoId", -1), order));
        }
        if (group == Guid.Empty) group = Guid.NewGuid();

        if (closed && Map(fields, "fill") is { } fill)
            Add(outline, Color(fill), 1, filled: true);
        if (Map(fields, "stroke") is not { } style || Number(style, "width") is not (> 0 and <= 100000)) return;
        float width = Number(style, "width");
        var color = Color(style);
        var path = closed ? outline.Append(outline[0]).ToArray() : outline;
        var dashes = ReadDashes(style);
        if (dashes.Length == 0) Add(path, color, width);
        else
        {
            var segments = SplitDashes(path, dashes, Number(style, "dashOffset"), budget).ToArray();
            if (segments.Length == 0) Add(path, color, width);
            else foreach (var segment in segments)
            {
                budget -= segment.Length;
                Add(segment, color, width);
            }
        }
        if (closed) return;
        if (Integer(style, "startMarker") == 1) AddArrow(outline[0], outline[1]);
        if (Integer(style, "endMarker") == 1) AddArrow(outline[^1], outline[^2]);

        void AddArrow(Vector2 tip, Vector2 other)
        {
            var axis = other - tip;
            if (axis.LengthSquared() < 1e-6f) return;
            axis = Vector2.Normalize(axis);
            float length = Math.Clamp(width * 4, 6, 80);
            var basePoint = tip + axis * length;
            var side = new Vector2(-axis.Y, axis.X) * length * .48f;
            Add([basePoint + side, tip, basePoint - side], color, width);
        }

        void Add(Vector2[] points, InkColor color, float width, bool filled = false)
        {
            var stroke = MakeStroke(points.Select((point, i) => new InkPoint(point.X, point.Y, .5f, width, i)).ToArray(),
                color, width, false, layer.Key.Layer, order);
            stroke.ShapeSource = new ShapeSource(group, "uink-shape", null)
                { FilledContourLengths = filled ? [points.Length] : null };
            layer.Strokes.Add(stroke);
        }
    }

    private static Vector2[] ReadOutline(int type, Dictionary<string, ReadOnlySequence<byte>> geometry, ref int budget)
    {
        if (type is 0 or 1 or 6)
        {
            if (!geometry.TryGetValue("points", out var data)) return [];
            var reader = new MessagePackReader(data);
            int length = reader.ReadArrayHeader();
            if (length > Math.Min(MaxStrokePoints, budget)) throw new InvalidDataException(Loc.T("modules.other.formatCompatibility.errors.shapePoints"));
            if (length < (type == 6 ? 3 : 2) || (type == 0 && length != 2)) return [];
            budget -= length;
            var points = new Vector2[length];
            for (int i = 0; i < length; i++) points[i] = ReadPoint(ref reader, readWidth: false).Position;
            return points;
        }

        var center = new Vector2(Number(geometry, "centerX"), Number(geometry, "centerY"));
        float width = type switch
        {
            3 => Number(geometry, "size"),
            5 => Number(geometry, "radius") * 2,
            _ => Number(geometry, "width")
        };
        float height = type is 3 or 5 ? width : Number(geometry, "height");
        if (width <= 0 || height <= 0) return [];
        float rx = width * .5f, ry = height * .5f;
        float rotation = type == 5 ? 0 : Number(geometry, "rotation");
        var transform = Matrix3x2.CreateRotation(rotation) * Matrix3x2.CreateTranslation(center);
        Vector2[] outline;
        if (type is 4 or 5)
        {
            int segments = Math.Clamp((int)MathF.Ceiling(MathF.Tau * MathF.Sqrt(MathF.Max(rx, ry) * .5f)), 20, 512);
            outline = new Vector2[segments];
            for (int i = 0; i < segments; i++)
            {
                float angle = MathF.Tau * i / segments;
                outline[i] = new(rx * MathF.Cos(angle), ry * MathF.Sin(angle));
            }
        }
        else
        {
            float cornerX = Number(geometry, "cornerRadiusX"), cornerY = Number(geometry, "cornerRadiusY");
            if (type != 2 || cornerX <= 0 || cornerX > rx || cornerY <= 0 || cornerY > ry)
                outline = [new(-rx, -ry), new(rx, -ry), new(rx, ry), new(-rx, ry)];
            else
            {
                int steps = Math.Clamp((int)MathF.Ceiling(MathF.PI * .5f * MathF.Sqrt(MathF.Max(cornerX, cornerY) * .5f)), 4, 128);
                var corners = new Vector2[] { new(rx - cornerX, ry - cornerY), new(-rx + cornerX, ry - cornerY),
                    new(-rx + cornerX, -ry + cornerY), new(rx - cornerX, -ry + cornerY) };
                outline = new Vector2[4 * (steps + 1)];
                for (int i = 0; i < 4; i++)
                for (int j = 0; j <= steps; j++)
                {
                    float angle = (i + (float)j / steps) * MathF.PI * .5f;
                    outline[i * (steps + 1) + j] = corners[i] + new Vector2(cornerX * MathF.Cos(angle), cornerY * MathF.Sin(angle));
                }
            }
        }
        if (outline.Length > budget) throw new InvalidDataException(Loc.T("modules.other.formatCompatibility.errors.shapePoints"));
        budget -= outline.Length;
        for (int i = 0; i < outline.Length; i++) outline[i] = Vector2.Transform(outline[i], transform);
        return outline;
    }

    private static float[] ReadDashes(Dictionary<string, ReadOnlySequence<byte>> style)
    {
        if (!style.TryGetValue("dashArray", out var data)) return [];
        var reader = new MessagePackReader(data);
        int count = reader.ReadArrayHeader();
        if (count is < 2 or > 64 || count % 2 != 0) return [];
        var dashes = new float[count];
        for (int i = 0; i < count; i++)
        {
            float dash = reader.ReadSingle();
            if (!float.IsFinite(dash) || dash < 0 || dash > 1e7f) return [];
            dashes[i] = dash;
        }
        return dashes.Sum() >= .25f ? dashes : [];
    }

    private static IReadOnlyList<Vector2[]> SplitDashes(Vector2[] path, float[] dashes, float offset, int budget)
    {
        var result = new List<Vector2[]>();
        var active = new List<Vector2>();
        double period = dashes.Sum();
        double remaining = (offset % period + period) % period;
        int index = 0;
        while (remaining > 0 && remaining >= dashes[index])
        {
            remaining -= dashes[index];
            index = (index + 1) % dashes.Length;
        }
        remaining = dashes[index] - remaining;
        int used = 0, iterations = 0;
        for (int i = 1; i < path.Length; i++)
        {
            Vector2 a = path[i - 1], b = path[i];
            double length = Vector2.Distance(a, b), position = 0;
            while (position < length)
            {
                if (++iterations > 100_000 || used > Math.Min(40_000, budget)) return [];
                double step = Math.Min(remaining, length - position);
                if ((index & 1) == 0)
                {
                    var start = Vector2.Lerp(a, b, (float)(position / length));
                    if (active.Count == 0) { active.Add(start); used++; }
                    if (step > 0) { active.Add(Vector2.Lerp(a, b, (float)((position + step) / length))); used++; }
                }
                position += step;
                remaining -= step;
                if (remaining > 1e-7) continue;
                if (active.Count > 0) { result.Add(active.ToArray()); active.Clear(); }
                index = (index + 1) % dashes.Length;
                remaining = dashes[index];
            }
        }
        if (active.Count > 0) result.Add(active.ToArray());
        return used <= budget ? result : [];
    }
}
