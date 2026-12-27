using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using InkCanvas.Core.Localization;

namespace InkCanvas.Modules.AiAssistant;

/// <summary>Read visible text in document order. Never open external relationships or embed unused shared strings.</summary>
internal sealed class OfficeAttachmentText(ZipArchive archive, CancellationToken cancellation)
{
    private const int MaxCharacters = 100_000;
    private const int MaxPart = 4 * 1024 * 1024;
    private long _remaining = 24 * 1024 * 1024;
    private readonly StringBuilder _output = new();

    public static string Read(string path, string extension, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var archive = ZipFile.OpenRead(path);
        var reader = new OfficeAttachmentText(archive, token);
        switch (extension)
        {
            case ".docx": reader.Paragraphs("word/document.xml"); break;
            case ".odt": reader.Paragraphs("content.xml", openDocument: true); break;
            case ".pptx":
            case ".ppsx":
                foreach (var part in reader.OrderedParts("ppt", "presentation", "sldId", "slide"))
                    reader.Paragraphs(part);
                break;
            case ".xlsx": reader.Workbook(); break;
        }
        return reader._output.ToString();
    }

    private static InvalidDataException InvalidPart() => new(Loc.T("modules.ai.agent.attachmentReadFailed"));

    private XDocument Load(string path)
    {
        cancellation.ThrowIfCancellationRequested();
        var entry = archive.GetEntry(path) ?? throw InvalidPart();
        if (entry.Length > MaxPart || (_remaining -= entry.Length) < 0)
            throw new InvalidDataException(Loc.T("modules.ai.attachments.textTooLarge"));
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxPart
        });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private void Append(string value)
    {
        if (value.Length > MaxCharacters - _output.Length)
            throw new InvalidDataException(Loc.T("modules.ai.attachments.textLong"));
        _output.Append(value);
    }

    private IEnumerable<string> OrderedParts(string folder, string manifest, string node, string kind)
    {
        var document = Load($"{folder}/{manifest}.xml");
        var rels = Load($"{folder}/_rels/{manifest}.xml.rels");
        var targets = rels.Root!.Elements()
            .Where(r => r.Name.LocalName == "Relationship" && ((string)r.Attribute("Type"))?.EndsWith("/" + kind, StringComparison.Ordinal) == true
                && !string.Equals((string)r.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(r => (string)r.Attribute("Id") ?? throw InvalidPart(), r => (string)r.Attribute("Target") ?? throw InvalidPart());
        foreach (var item in document.Descendants().Where(e => e.Name.LocalName == node))
        {
            cancellation.ThrowIfCancellationRequested();
            string id = item.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.Namespace != XNamespace.None)?.Value;
            if (id is null || !targets.TryGetValue(id, out var target)) throw InvalidPart();
            var part = target.StartsWith('/') ? target[1..] : folder + "/" + target;
            if (!part.StartsWith(folder + "/", StringComparison.Ordinal) || part.Contains("..", StringComparison.Ordinal)
                || part.Contains('\\') || !part.EndsWith(".xml", StringComparison.Ordinal)) throw InvalidPart();
            yield return part;
        }
    }

    private void Paragraphs(string path, bool openDocument = false)
    {
        var document = Load(path);
        Append(path + Environment.NewLine);
        foreach (var paragraph in document.Descendants().Where(e => e.Name.LocalName == "p" || openDocument && e.Name.LocalName == "h"))
        {
            cancellation.ThrowIfCancellationRequested();
            if (paragraph.Ancestors().Any(Hidden)) continue;
            foreach (var node in paragraph.DescendantNodes())
            {
                if (node.Ancestors().TakeWhile(e => e != paragraph).Any(e => Hidden(e) || e.Name.LocalName == "p")) continue;
                if (node is XText text && (openDocument || text.Parent?.Name.LocalName == "t")) Append(text.Value);
                if (node is not XElement element) continue;
                switch (element.Name.LocalName)
                {
                    case "tab": Append("\t"); break;
                    case "br" or "cr" or "line-break": Append("\n"); break;
                    case "s" when openDocument:
                        int.TryParse(element.Attributes().FirstOrDefault(a => a.Name.LocalName == "c")?.Value, out var spaces);
                        Append(new string(' ', Math.Clamp(spaces, 1, MaxCharacters)));
                        break;
                }
            }
            Append(Environment.NewLine);
        }

        static bool Hidden(XElement node) => node.Name.LocalName is "del" or "moveFrom" or "pPr" or "rPr"
            or "annotation" or "tracked-changes" or "deleted-text";
    }

    private void Workbook()
    {
        var shared = archive.GetEntry("xl/sharedStrings.xml") is null ? Array.Empty<string>()
            : Load("xl/sharedStrings.xml").Root!.Elements().Where(e => e.Name.LocalName == "si").Select(RichText).ToArray();
        foreach (var path in OrderedParts("xl", "workbook", "sheet", "worksheet"))
        {
            Append(path + Environment.NewLine);
            foreach (var row in Load(path).Descendants().Where(e => e.Name.LocalName == "row"))
            {
                cancellation.ThrowIfCancellationRequested();
                int next = 1;
                foreach (var cell in row.Elements().Where(e => e.Name.LocalName == "c"))
                {
                    int column = 0;
                    foreach (char c in (string)cell.Attribute("r") ?? "")
                    {
                        if (!char.IsAsciiLetter(c)) break;
                        column = column * 26 + char.ToUpperInvariant(c) - 'A' + 1;
                        if (column > 16384) throw InvalidPart();
                    }
                    column = Math.Max(next, column);
                    Append(new string('\t', column - next + (next == 1 ? 0 : 1)));
                    next = column + 1;
                    var value = cell.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value ?? "";
                    Append((string)cell.Attribute("t") switch
                    {
                        "s" => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n)
                            && (uint)n < (uint)shared.Length ? shared[n] : throw InvalidPart(),
                        "inlineStr" => RichText(cell),
                        "b" => value == "1" ? "TRUE" : "FALSE",
                        _ => value
                    });
                }
                Append(Environment.NewLine);
            }
        }

        static string RichText(XElement value) => string.Concat(value.Descendants()
            .Where(e => e.Name.LocalName == "t" && e.Parent?.Name.LocalName != "rPh").Select(e => e.Value));
    }
}
