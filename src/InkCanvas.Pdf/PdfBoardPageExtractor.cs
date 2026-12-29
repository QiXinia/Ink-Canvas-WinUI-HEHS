using System.Runtime.InteropServices;
using InkCanvas.Core.Imaging;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;

namespace InkCanvas.Pdf;

/// <summary>Builds a new, passive one-page PDF and keeps the source snapshot untouched.</summary>
public sealed class PdfBoardPageExtractor : IDisposable
{
    private static readonly HashSet<string> PageKeys = new(StringComparer.Ordinal)
    {
        "/Type", "/Parent", "/Contents", "/Resources", "/Group", "/MediaBox", "/CropBox", "/Rotate", "/UserUnit",
    };
    private static readonly HashSet<string> UnsafeKeys = new(StringComparer.Ordinal)
    {
        "/A", "/AA", "/OpenAction", "/Annots", "/JS", "/JavaScript", "/URI", "/Launch", "/AcroForm", "/XFA",
        "/AF", "/EF", "/EmbeddedFiles", "/Filespec", "/F", "/FFilter", "/FDecodeParms", "/Ref", "/OPI", "/Alternates",
        "/OC", "/OCProperties", "/Properties", "/Metadata", "/Movie", "/Sound", "/RichMedia", "/3D", "/Names",
        "/PieceInfo", "/Next", "/SubmitForm", "/ImportData",
    };
    private static readonly HashSet<string> UnsafeTypes = new(StringComparer.Ordinal)
    {
        "/Page", "/Pages", "/Catalog", "/Annot", "/Action", "/Filespec", "/EmbeddedFile", "/Metadata", "/PS",
        "/ObjStm", "/XRef", "/OCG", "/OCMD",
    };
    private static readonly HashSet<string> PassiveFilters = new(StringComparer.Ordinal)
    {
        "/FlateDecode", "/LZWDecode", "/ASCIIHexDecode", "/ASCII85Decode", "/RunLengthDecode",
        "/CCITTFaxDecode", "/DCTDecode", "/JPXDecode",
    };
    private readonly PdfDocument _source;

    private PdfBoardPageExtractor(PdfDocument source) => _source = source;

    public static PdfBoardPageExtractor Open(PdfAnnotationFile file)
    {
        if (file.IsProtected || file.HasSignatures || !file.PermitsCopy ||
            new FileInfo(file.RenderPath).Length > BoardPdfPageReference.MaximumBytes) return null;
        try { return new(PdfReader.Open(file.RenderPath, PdfDocumentOpenMode.Import)); }
        catch (Exception error) when (Recoverable(error)) { return null; }
    }

    public BoardPdfPage Extract(int index, int rotation, int maximumBytes, CancellationToken token)
    {
        if (maximumBytes <= 0 || maximumBytes > BoardPdfPageReference.MaximumBytes) return null;
        token.ThrowIfCancellationRequested();
        try
        {
            var sourcePage = _source.Pages[index];
            if (!HasFullPageBox(sourcePage) || !CanKeepPageContent(sourcePage, token)) return null;
            // PDFsharp imports the page's reachable objects. Remove nonvisual root entries
            // before that traversal, so they can never enter the destination's object table.
            foreach (string key in sourcePage.Elements.Keys.Where(key => !PageKeys.Contains(key)).ToArray())
                sourcePage.Elements.Remove(key);
            using var destination = new PdfDocument();
            var page = destination.AddPage(sourcePage);
            if (sourcePage.Elements.GetDictionary("/Group") is { } group && !page.Elements.ContainsKey("/Group"))
            {
                var copy = new PdfDictionary(destination);
                foreach (string key in group.Elements.Keys)
                {
                    switch (group.Elements[key])
                    {
                        case PdfName name when key is "/Type" or "/S" or "/CS": copy.Elements.SetName(key, name.Value); break;
                        case PdfBoolean flag when key is "/I" or "/K": copy.Elements.SetBoolean(key, flag.Value); break;
                        default: return null;
                    }
                }
                page.Elements["/Group"] = copy;
            }
            double unit = sourcePage.Elements.GetReal("/UserUnit");
            if (unit > 0) page.Elements.SetReal("/UserUnit", unit);
            foreach (string key in page.Elements.Keys.Where(key => !PageKeys.Contains(key)).ToArray())
                page.Elements.Remove(key);
            page.Rotate = rotation;
            using var output = new BoundedPdfStream(maximumBytes);
            destination.Save(output, closeStream: false);
            token.ThrowIfCancellationRequested();
            var result = BoardPdfPage.TakeOwnership(output.ToArray());
            return result is not null && result.ValidateWith(IsPassive, token) ? result : null;
        }
        catch (Exception error) when (Recoverable(error)) { return null; }
    }

    public static bool IsPassive(BoardPdfPage source, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            if (!PdfBoardPageEnvelope.TryRead(source.Data.Span, out var envelope, token)) return false;
            using var stream = OpenBytes(source);
            using var document = PdfReader.Open(stream, PdfDocumentOpenMode.Import);
            var catalog = document.Internals.Catalog;
            var tree = catalog.Elements.GetDictionary("/Pages");
            if (catalog.Reference?.ObjectNumber != envelope.Root || catalog.Elements.GetName("/Type") != "/Catalog" ||
                catalog.Elements.Keys.Any(key => key is not ("/Type" or "/Pages" or "/Version" or "/PageLayout" or "/PageMode" or "/Metadata")) ||
                catalog.Elements.Keys.Where(key => key is "/Version" or "/PageLayout" or "/PageMode")
                    .Any(key => catalog.Elements[key] is not PdfName) ||
                tree is null || tree.Elements.GetName("/Type") != "/Pages" || tree.Elements.GetInteger("/Count") != 1 ||
                tree.Elements.Keys.Any(key => key is not ("/Type" or "/Count" or "/Kids")) ||
                tree.Elements.GetArray("/Kids") is not { Elements.Count: 1 } kids ||
                kids.Elements[0] is not PdfReference pageReference || !PdfBoardGeneratorMetadata.TryRead(catalog, out var metadata)) return false;
            if (document.PageCount != 1) return false;
            var page = document.Pages[0];
            if (page.Reference?.ObjectID != pageReference.ObjectID || page.Elements["/Parent"] is not PdfReference parent ||
                parent.ObjectID != tree.Reference?.ObjectID || !page.Elements.Keys.All(PageKeys.Contains) ||
                !HasFullPageBox(page) || !HasPassivePageGraphics(page)) return false;
            // PDFsharp replaces the untyped page tree with a PdfPages wrapper when Pages is read.
            var kept = new HashSet<PdfItem>(ReferenceEqualityComparer.Instance) { catalog, document.Pages, page };
            if (metadata is not null) kept.Add(metadata);
            if (envelope.Info is { } number)
            {
                var info = document.Info;
                if (info.Reference?.ObjectNumber != number || !PdfBoardGeneratorMetadata.IsGeneratorInfo(info)) return false;
                kept.Add(info);
            }
            if (!CanKeepPageContent(page, token, kept)) return false;
            var objects = document.Internals.GetAllObjects();
            return objects.Length == envelope.Count && objects.All(item => kept.Contains(item) &&
                envelope.Matches(source.Data.Span, item));
        }
        catch (Exception error) when (Recoverable(error)) { return false; }
    }

    public static MemoryStream OpenBytes(BoardPdfPage source)
    {
        if (!MemoryMarshal.TryGetArray(source.Data, out var segment)) throw new InvalidOperationException();
        return new MemoryStream(segment.Array!, segment.Offset, segment.Count, writable: false, publiclyVisible: true);
    }

    private static bool HasFullPageBox(PdfPage page)
    {
        var media = page.MediaBox;
        double unit = page.Elements.GetReal("/UserUnit");
        if (!Valid(media) || !double.IsFinite(unit) || unit is < 0 or > 75_000) return false;
        foreach (string key in new[] { "/CropBox", "/BleedBox", "/TrimBox", "/ArtBox" })
        {
            if (!page.Elements.ContainsKey(key)) continue;
            var box = page.Elements.GetRectangle(key);
            if (box.X1 != media.X1 || box.Y1 != media.Y1 || box.X2 != media.X2 || box.Y2 != media.Y2) return false;
        }
        return true;

        static bool Valid(PdfRectangle box) => double.IsFinite(box.X1) && double.IsFinite(box.Y1) &&
            double.IsFinite(box.X2) && double.IsFinite(box.Y2) && box.Width > 0 && box.Height > 0;
    }

    private static bool HasPassivePageGraphics(PdfPage page)
    {
        if (page.Elements["/Contents"] is { } contents && (Resolve(contents) switch
            {
                PdfArray array => !array.Elements.All(IsContentStream),
                var item => !IsContentStream(item),
            })) return false;
        if (page.Elements.ContainsKey("/Resources") &&
            (page.Elements.GetDictionary("/Resources") is not { } resources ||
                resources.Elements.Keys.Any(key => key is not ("/ExtGState" or "/ColorSpace" or "/Pattern" or
                    "/Shading" or "/XObject" or "/Font" or "/ProcSet")))) return false;
        if (page.Elements.ContainsKey("/Group") && (page.Elements.GetDictionary("/Group") is not { } group ||
            group.Elements.GetName("/S") != "/Transparency" ||
            group.Elements.Keys.Any(key => key is not ("/Type" or "/S" or "/CS" or "/I" or "/K")))) return false;
        return true;

        static PdfItem Resolve(PdfItem item) => item is PdfReference reference ? reference.Value : item;
        static bool IsContentStream(PdfItem item) => Resolve(item) is PdfDictionary { Stream: not null } stream &&
            stream.Elements.Keys.All(key => key is "/Length" or "/Filter" or "/DecodeParms");
    }

    private static bool CanKeepPageContent(PdfPage page, CancellationToken token, HashSet<PdfItem> visited = null)
    {
        if (page.Elements.ContainsKey("/Annots") && page.Elements.GetArray("/Annots") is not { Elements.Count: 0 } ||
            page.Elements.ContainsKey("/AA") || page.Elements.ContainsKey("/AF")) return false;
        var pending = new Stack<(PdfItem Item, int Depth)>();
        foreach (string key in new[] { "/Contents", "/Resources", "/Group" })
            if (page.Elements[key] is { } item) pending.Push((item, 0));
        visited ??= new HashSet<PdfItem>(ReferenceEqualityComparer.Instance);
        int edges = 0;
        long streams = 0;
        while (pending.TryPop(out var next))
        {
            token.ThrowIfCancellationRequested();
            if (next.Item is not { } item || next.Depth > 64) return false;
            if (!visited.Add(item))
            {
                if (item is PdfDictionary dictionary && UnsafeTypes.Contains(dictionary.Elements.GetName("/Type"))) return false;
                continue;
            }
            if (visited.Count > 40_000 || next.Depth > 64) return false;
            if (item is PdfReference reference)
                pending.Push((reference.Value, next.Depth + 1));
            else if (item is PdfDictionary dictionary)
            {
                if (UnsafeTypes.Contains(dictionary.Elements.GetName("/Type")) ||
                    UnsafeTypes.Contains(dictionary.Elements.GetName("/Subtype"))) return false;
                if (dictionary.Stream is { } stream && ((streams += stream.Length) > BoardPdfPageReference.MaximumBytes ||
                    !HasPassiveFilter(dictionary.Elements["/Filter"]))) return false;
                if ((edges += dictionary.Elements.Count) > 100_000) return false;
                foreach (string key in dictionary.Elements.Keys)
                {
                    if (UnsafeKeys.Contains(key)) return false;
                    pending.Push((dictionary.Elements[key], next.Depth + 1));
                }
            }
            else if (item is PdfArray array)
            {
                if ((edges += array.Elements.Count) > 100_000) return false;
                foreach (var child in array.Elements) pending.Push((child, next.Depth + 1));
            }
        }
        return true;
    }

    private static bool HasPassiveFilter(PdfItem filter)
    {
        if (filter is PdfReference reference) filter = reference.Value;
        return filter is null or PdfNull || filter is PdfName name && PassiveFilters.Contains(name.Value) ||
            filter is PdfArray { Elements.Count: <= 8 } array &&
            array.Elements.All(item => item is PdfName part && PassiveFilters.Contains(part.Value));
    }

    private static bool Recoverable(Exception error) =>
        error is IOException or PdfReaderException or InvalidOperationException or NotSupportedException or ArgumentException or
            FormatException or OverflowException or IndexOutOfRangeException;

    public void Dispose() => _source.Dispose();

    private sealed class BoundedPdfStream(int maximum) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) { RequireRoom(count); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { RequireRoom(buffer.Length); base.Write(buffer); }
        public override void WriteByte(byte value) { RequireRoom(1); base.WriteByte(value); }
        public override void SetLength(long value) { if (value > maximum) throw new IOException(); base.SetLength(value); }
        private void RequireRoom(int count) { if (Position + count > maximum) throw new IOException(); }
    }
}
