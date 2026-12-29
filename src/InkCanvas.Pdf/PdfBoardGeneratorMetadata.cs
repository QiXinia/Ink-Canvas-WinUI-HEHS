using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using PdfSharp.Pdf;

namespace InkCanvas.Pdf;

internal static partial class PdfBoardGeneratorMetadata
{
    private static readonly XNamespace XmpMeta = "adobe:ns:meta/";
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace Pdf = "http://ns.adobe.com/pdf/1.3/";
    private static readonly XNamespace DublinCore = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Xmp = "http://ns.adobe.com/xap/1.0/";
    private static readonly XNamespace XmpMedia = "http://ns.adobe.com/xap/1.0/mm/";

    [GeneratedRegex(@"\APDFsharp [0-9]{1,4}(?:\.[0-9]{1,4}){1,3}(?: \(www\.pdfsharp\.com\))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex GeneratorName();

    [GeneratedRegex(@"\AD:[0-9]{14}(?:Z|[+-][0-9]{2}'[0-9]{2}')?\z", RegexOptions.CultureInvariant)]
    private static partial Regex PdfDate();

    public static bool IsGeneratorInfo(PdfDictionary info) => info.Stream is null &&
        info.Elements.Keys.All(key => info.Elements[key] is PdfString { Value: { Length: <= 80 } value } && key switch
        {
            "/Producer" or "/Creator" => GeneratorName().IsMatch(value),
            "/CreationDate" or "/ModDate" => PdfDate().IsMatch(value),
            _ => false,
        });

    public static bool TryRead(PdfDictionary catalog, out PdfDictionary metadata)
    {
        metadata = null;
        if (!catalog.Elements.ContainsKey("/Metadata")) return true;
        metadata = catalog.Elements.GetDictionary("/Metadata");
        if (metadata?.Stream is not { Length: > 0 and <= 64 * 1024 } stream ||
            metadata.Elements.GetName("/Type") != "/Metadata" || metadata.Elements.GetName("/Subtype") != "/XML" ||
            metadata.Elements.Keys.Any(key => key is not ("/Type" or "/Subtype" or "/Length"))) return false;
        try
        {
            using var bytes = new MemoryStream(stream.Value, writable: false);
            using var reader = XmlReader.Create(bytes, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 64 * 1024,
            });
            var document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
            var root = document.Root;
            if (document.Declaration is not null || root is null || root.Name != XmpMeta + "xmpmeta" ||
                !OnlyAttributes(root, XmpMeta + "xmptk") || (string)root.Attribute(XmpMeta + "xmptk") != "3.1-701" ||
                document.Nodes().Any(node => node != root && !IsWhitespace(node) && node is not XProcessingInstruction)) return false;
            var packets = document.Nodes().OfType<XProcessingInstruction>().ToArray();
            if (packets.Length != 2 || packets[0].Target != "xpacket" || packets[1].Target != "xpacket" ||
                packets[0].Data != "begin=\"\uFEFF\" id=\"W5M0MpCehiHzreSzNTczkc9d\"" || packets[1].Data != "end=\"w\"") return false;

            if (!OnlyElements(root) || root.Elements().ToArray() is not [{ } rdf] || rdf.Name != Rdf + "RDF" ||
                !OnlyAttributes(rdf) || !OnlyElements(rdf)) return false;
            var names = new HashSet<XName>();
            foreach (var description in rdf.Elements())
            {
                if (description.Name != Rdf + "Description" || !OnlyAttributes(description, Rdf + "about") ||
                    (string)description.Attribute(Rdf + "about") != "" || !OnlyElements(description)) return false;
                foreach (var property in description.Elements())
                    if (!names.Add(property.Name) || !OnlyAttributes(property) || !VerifyProperty(property)) return false;
            }
            return true;
        }
        catch (XmlException) { return false; }
    }

    private static bool VerifyProperty(XElement element)
    {
        if (element.Name.Namespace == DublinCore)
        {
            bool creator = element.Name.LocalName == "creator";
            return (creator || element.Name.LocalName is "title" or "description") && OnlyElements(element) &&
                element.Elements().ToArray() is [{ } list] && list.Name == Rdf + (creator ? "Seq" : "Alt") &&
                OnlyAttributes(list) && OnlyElements(list) && list.Elements().ToArray() is [{ } item] &&
                item.Name == Rdf + "li" && OnlyAttributes(item, creator ? null : XNamespace.Xml + "lang") &&
                (creator || (string)item.Attribute(XNamespace.Xml + "lang") == "x-default") && item.Nodes().All(IsWhitespace);
        }

        if (element.Nodes().Any(node => node.NodeType != XmlNodeType.Text)) return false;
        string value = element.Value.Trim();
        if (value.Length > 80) return false;
        if (element.Name == Pdf + "Producer" || element.Name == Xmp + "CreatorTool") return GeneratorName().IsMatch(value);
        if (element.Name == Pdf + "Keywords") return value.Length == 0;
        if (element.Name == Xmp + "CreateDate" || element.Name == Xmp + "ModifyDate")
            return DateTimeOffset.TryParseExact(value, "yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _);
        return (element.Name == XmpMedia + "DocumentID" || element.Name == XmpMedia + "InstanceID") &&
            value.StartsWith("uuid:", StringComparison.Ordinal) && Guid.TryParseExact(value.AsSpan(5), "D", out _);
    }

    private static bool OnlyAttributes(XElement element, XName allowed = null) => element.Attributes().All(attribute =>
        attribute.IsNamespaceDeclaration ? attribute.Value == XmpMeta.NamespaceName || attribute.Value == Rdf.NamespaceName ||
            attribute.Value == Pdf.NamespaceName || attribute.Value == DublinCore.NamespaceName || attribute.Value == Xmp.NamespaceName ||
            attribute.Value == XmpMedia.NamespaceName : attribute.Name == allowed);

    private static bool OnlyElements(XElement element) => element.Nodes().All(node => node is XElement || IsWhitespace(node));

    private static bool IsWhitespace(XNode node) => node is XText text && node.NodeType == XmlNodeType.Text &&
        string.IsNullOrWhiteSpace(text.Value);
}
