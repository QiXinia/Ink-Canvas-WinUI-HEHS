using System.Buffers;
using System.Numerics;
using System.Security.Cryptography;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using MessagePack;

namespace InkCanvas.Modules.FormatCompatibility;

internal sealed partial class UInkFormat
{
    private static void Write(string path, IReadOnlyList<BoardFormatPage> pages, CancellationToken token)
    {
        if (pages.Count is 0 or > MaxPages) throw new InvalidDataException(Loc.T("modules.other.formatCompatibility.errors.pageCount"));
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var resources = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var pageIds = new HashSet<Guid>();
        int blockCount = 0, pointCount = 0, resourceBytes = 0;
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buffer = new ArrayBufferWriter<byte>();
                var writer = new MessagePackWriter(buffer);
                writer.WriteArrayHeader(7);
                writer.WriteUInt16(0);
                writer.WriteUInt16(11);
                writer.Write(ReadFileId(path).ToString());
                writer.WriteUInt32(1);
                writer.WriteUInt32(1);
                writer.WriteUInt32((uint)pages.Count);
                writer.WriteUInt64((ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                FlushBlock(ref writer, buffer, output);
                for (int index = 0; index < pages.Count; index++)
                {
                    var page = pages[index];
                    var pageId = page.Id;
                    if (pageId == Guid.Empty || !pageIds.Add(pageId))
                    {
                        pageId = Guid.NewGuid();
                        pageIds.Add(pageId);
                    }
                    var strokes = page.Strokes.Where(stroke => stroke.Count > 0)
                        .ToLookup(stroke => stroke.InkLayerIndex);
                    int layerCount = Math.Clamp(Math.Max(page.LayerCount, strokes.Select(group => group.Key + 1).DefaultIfEmpty(1).Max()),
                        1, InkStroke.MaximumInkLayers);
                    for (int layer = 0; layer < layerCount; layer++)
                    {
                        CheckBlock();
                        WriteCanvas(ref writer, page, pageId, index, layer);
                        FlushBlock(ref writer, buffer, output);
                        uint id = 0, undo = 0, groupUndo = 0;
                        var elements = strokes[layer].Select(stroke => (Order: stroke.LayerOrder ?? long.MaxValue, Stroke: stroke, Image: (BoardImageAsset)null));
                        if (layer == 0) elements = elements.Concat(page.Images.Select(image =>
                            (image.LayerOrder ?? long.MaxValue, (InkStroke)null, image)));
                        var ordered = elements.OrderBy(element => element.Order).ToArray();
                        int nextGroup = 0, groupStart = 0, groupEnd = 0;
                        Guid groupId = Guid.Empty;
                        for (int elementIndex = 0; elementIndex < ordered.Length; elementIndex++)
                        {
                            var element = ordered[elementIndex];
                            CheckBlock();
                            if (element.Stroke is { } stroke)
                            {
                                pointCount += stroke.Count;
                                if (stroke.Count > MaxStrokePoints || pointCount > MaxPoints)
                                    throw new InvalidDataException(Loc.T("modules.other.formatCompatibility.errors.writeStrokePoints"));
                                if (IsShape(stroke))
                                {
                                    if (elementIndex >= nextGroup)
                                    {
                                        groupStart = elementIndex;
                                        groupEnd = elementIndex + 1;
                                        while (groupEnd < ordered.Length && IsShape(ordered[groupEnd].Stroke) &&
                                               ordered[groupEnd].Stroke.ShapeSource.GroupId == stroke.ShapeSource.GroupId)
                                            groupEnd++;
                                        nextGroup = groupEnd;
                                        groupUndo = undo++;
                                        groupId = groupEnd - groupStart > 1 ? Guid.NewGuid() : Guid.Empty;
                                    }
                                    WriteShape(ref writer, id++, groupUndo, stroke, groupId, elementIndex - groupStart, groupEnd - groupStart);
                                }
                                else WriteInk(ref writer, id++, undo++, stroke);
                            }
                            else
                            {
                                var image = element.Image;
                                string extension = RasterExtension(image.ContentType);
                                if (extension is null || image.Data.Length is 0 or > MaxImageBytes ||
                                    !MatchesSignature(image.Data, extension) || image.Width <= 0 || image.Height <= 0) continue;
                                string name = "images/" + Convert.ToHexString(SHA256.HashData(image.Data)).ToLowerInvariant() + extension;
                                if (resources.TryAdd(name, image.Data))
                                {
                                    resourceBytes += image.Data.Length;
                                    if (resourceBytes > MaxBytes || resources.Count > MaxResources)
                                        throw new InvalidDataException(Loc.T("modules.other.formatCompatibility.errors.imageResource"));
                                }
                                WriteImage(ref writer, id++, undo++, name, image);
                            }
                            FlushBlock(ref writer, buffer, output);
                        }
                    }
                }
                output.Flush(flushToDisk: true);
            }
            token.ThrowIfCancellationRequested();
            Publish(path, temporary, resources, token);
        }
        finally { File.Delete(temporary); }

        void CheckBlock()
        {
            token.ThrowIfCancellationRequested();
            if (++blockCount > MaxBlocks) throw new InvalidDataException(Loc.T("modules.other.formatCompatibility.errors.contentBudget"));
        }
    }

    private static bool IsShape(InkStroke stroke) => stroke?.ShapeSource is not null && stroke.Count >= 2;

    private static Guid ReadFileId(string path)
    {
        if (!File.Exists(path)) return Guid.NewGuid();
        try
        {
            using var input = File.OpenRead(path);
            var header = new byte[69];
            if (input.ReadAtLeast(header, header.Length, false) == header.Length &&
                header[0] == 0x97 && header[1] == 0xcd && header[2] == 0 && header[3] == 0 &&
                header[4] == 0xcd && header[7] == 0xd9 && header[8] == 36 &&
                Guid.TryParse(System.Text.Encoding.ASCII.GetString(header, 9, 36), out var id) && id != Guid.Empty)
                return id;
        }
        catch (IOException) { }
        return Guid.NewGuid();
    }

    private static void FlushBlock(ref MessagePackWriter writer, ArrayBufferWriter<byte> buffer, Stream output)
    {
        writer.Flush();
        if (output.Position + buffer.WrittenCount > MaxBytes) throw new InvalidDataException(Loc.T("modules.other.formatCompatibility.errors.writeFileSize"));
        output.Write(buffer.WrittenSpan);
        buffer.Clear();
        writer = new MessagePackWriter(buffer);
    }

    private static void WriteCanvas(ref MessagePackWriter writer, BoardFormatPage page, Guid id, int index, int layer)
    {
        writer.WriteMapHeader(layer == 0 ? 8 : 6);
        writer.Write("type"); writer.WriteUInt16(2);
        writer.Write("pageGuid"); writer.Write(id.ToString());
        writer.Write("pageIndex"); writer.WriteUInt32((uint)index);
        writer.Write("pageNumber"); writer.WriteUInt32((uint)index + 1);
        writer.Write("layerIndex"); writer.WriteUInt32((uint)layer);
        writer.Write("layerNumber"); writer.WriteUInt32((uint)layer + 1);
        if (layer != 0) return;
        writer.Write("viewport");
        writer.WriteMapHeader(3);
        float scale = MathF.Sqrt(MathF.Abs(page.View.GetDeterminant()));
        if (!float.IsFinite(scale) || scale <= 0) scale = 1;
        writer.Write("x"); writer.Write(-page.View.M31 / scale);
        writer.Write("y"); writer.Write(-page.View.M32 / scale);
        writer.Write("scale"); writer.Write(scale);
        writer.Write("background"); writer.WriteMapHeader(2);
        WriteColor(ref writer, page.Background switch
        {
            BoardBackground.Black => InkColor.Black,
            BoardBackground.Green => InkColor.Opaque(23, 63, 49),
            BoardBackground.Cream => InkColor.Opaque(250, 245, 224),
            _ => InkColor.White
        });
        writer.Write("pattern"); writer.WriteInt32(page.Background is BoardBackground.Grid or BoardBackground.Coordinate ? 2 : 0);
    }

    private static void WriteInk(ref MessagePackWriter writer, uint id, uint undo, InkStroke stroke)
    {
        writer.WriteMapHeader(8);
        WriteContent(ref writer, 3, id, undo);
        writer.Write("inkType"); writer.WriteInt32(stroke.Attributes.IsHighlighter ? 2 : 1);
        WriteColor(ref writer, stroke.Attributes.EffectiveColor);
        writer.Write("opacity"); writer.Write(stroke.Attributes.EffectiveColor.A / 255f);
        writer.Write("texture"); writer.WriteInt32(0);
        writer.Write("points"); writer.WriteArrayHeader(stroke.Count);
        Vector2 previous = Vector2.Zero;
        foreach (var point in stroke.Points)
        {
            WritePoint(ref writer, point.Position - previous, Math.Clamp(point.Width, .001f, 100000));
            previous = point.Position;
        }
    }

    private static void WriteShape(ref MessagePackWriter writer, uint id, uint undo, InkStroke stroke,
        Guid group, int partIndex, int partCount)
    {
        bool filled = stroke.ShapeSource.IsFill && stroke.Count >= 3;
        bool duplicate = stroke.Count > 3 && stroke.Points[0].Position == stroke.Points[^1].Position;
        var compound = filled ? CompoundPolygon(stroke) : null;
        int count = compound?.Count ?? (duplicate ? stroke.Count - 1 : stroke.Count);
        bool closed = filled || duplicate;
        writer.WriteMapHeader(group == Guid.Empty ? 6 : 7);
        WriteContent(ref writer, 5, id, undo);
        writer.Write("shapeType"); writer.WriteInt32(closed ? 6 : count == 2 ? 0 : 1);
        writer.Write("geometry"); writer.WriteMapHeader(1);
        writer.Write("points"); writer.WriteArrayHeader(count);
        for (int i = 0; i < count; i++) WritePoint(ref writer, compound is null ? stroke.Points[i].Position : compound[i]);
        writer.Write(filled ? "fill" : "stroke"); writer.WriteMapHeader(3);
        WriteColor(ref writer, stroke.Attributes.EffectiveColor);
        writer.Write("opacity"); writer.Write(stroke.Attributes.EffectiveColor.A / 255f);
        if (filled) { writer.Write("fillType"); writer.WriteInt32(0); }
        else { writer.Write("width"); writer.Write(Math.Clamp(stroke.Attributes.BaseWidth, .001f, 100000)); }
        if (group == Guid.Empty) return;
        writer.Write("object");
        if (partIndex == 0)
        {
            writer.WriteMapHeader(3);
            writer.Write("id"); writer.Write(group.ToString());
            writer.Write("revision"); writer.WriteUInt64(1);
            writer.Write("partCount"); writer.WriteUInt32((uint)partCount);
        }
        else
        {
            writer.WriteMapHeader(2);
            writer.Write("ref"); writer.Write(group.ToString());
            writer.Write("partIndex"); writer.WriteUInt32((uint)partIndex);
        }
    }

    // Oppositely wound inner rings preserve holes in the standard nonzero-rule Polygon.
    private static List<Vector2> CompoundPolygon(InkStroke stroke)
    {
        var ranges = stroke.FillContours().Take(257).ToArray();
        if (ranges.Length <= 1) return null;
        if (ranges.Length > 256 || stroke.Count + ranges.Length * 2 > MaxStrokePoints)
            throw new InvalidDataException(Loc.T("modules.other.formatCompatibility.errors.multiContour"));
        var vertices = new List<Vector2>(stroke.Count + ranges.Length * 2);
        var rings = ranges.Select(range =>
        {
            var ring = new Vector2[range.Count];
            for (int i = 0; i < range.Count; i++) ring[i] = stroke.Points[range.Start + i].Position;
            return ring;
        }).ToArray();
        var root = rings[0][0];
        foreach (var ring in rings)
        {
            int nesting = 0;
            foreach (var other in rings) if (!ReferenceEquals(ring, other) && Contains(other, ring[0])) nesting++;
            double area = 0;
            for (int i = 0; i < ring.Length; i++)
            {
                var a = ring[i] - ring[0]; var b = ring[(i + 1) % ring.Length] - ring[0];
                area += (double)a.X * b.Y - (double)a.Y * b.X;
            }
            // Reverse around the initial vertex so both sides of the bridge coincide.
            vertices.Add(ring[0]);
            bool forward = (area >= 0) == (nesting % 2 == 0);
            for (int i = 1; i < ring.Length; i++) vertices.Add(ring[forward ? i : ring.Length - i]);
            vertices.Add(ring[0]);
            vertices.Add(root);
        }
        vertices.RemoveAt(vertices.Count - 1);
        return vertices;

        static bool Contains(Vector2[] ring, Vector2 point)
        {
            bool inside = false;
            for (int i = 0, previous = ring.Length - 1; i < ring.Length; previous = i++)
            {
                var a = ring[previous]; var b = ring[i];
                if ((a.Y > point.Y) != (b.Y > point.Y) && point.X < a.X + (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y)) inside = !inside;
            }
            return inside;
        }
    }

    private static void WriteImage(ref MessagePackWriter writer, uint id, uint undo, string name, BoardImageAsset image)
    {
        writer.WriteMapHeader(9);
        WriteContent(ref writer, 4, id, undo);
        writer.Write("path"); writer.Write(name);
        writer.Write("mimeType"); writer.Write(image.ContentType);
        writer.Write("width"); writer.Write(image.Width);
        writer.Write("height"); writer.Write(image.Height);
        writer.Write("opacity"); writer.Write(Math.Clamp(image.Opacity, 0, 1));
        writer.Write("transform"); writer.WriteArrayHeader(6);
        var transform = Matrix3x2.CreateTranslation(image.Left, image.Top);
        if (image.Transform is [var a, var b, var c, var d, var e, var f])
            transform *= new Matrix3x2(a, b, c, d, e, f);
        writer.Write(transform.M11); writer.Write(transform.M12);
        writer.Write(transform.M21); writer.Write(transform.M22);
        writer.Write(transform.M31); writer.Write(transform.M32);
    }

    private static void WriteContent(ref MessagePackWriter writer, ushort type, uint id, uint undo)
    {
        writer.Write("type"); writer.WriteUInt16(type);
        writer.Write("contentId"); writer.WriteUInt32(id);
        writer.Write("undoId"); writer.WriteUInt32(undo);
    }

    private static void WriteColor(ref MessagePackWriter writer, InkColor color)
    {
        writer.Write("color"); writer.WriteMapHeader(1);
        writer.Write("fallback"); writer.WriteUInt32(color.PackedArgb & 0xffffff);
    }

    private static void WritePoint(ref MessagePackWriter writer, Vector2 point, float? width = null)
    {
        writer.WriteMapHeader(width.HasValue ? 3 : 2);
        writer.Write("x"); writer.Write(point.X);
        writer.Write("y"); writer.Write(point.Y);
        if (width.HasValue) { writer.Write("width"); writer.Write(width.Value); }
    }
}
