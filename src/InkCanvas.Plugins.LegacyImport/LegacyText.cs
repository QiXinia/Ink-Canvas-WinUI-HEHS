using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Xml.Linq;

namespace InkCanvas.Plugins.LegacyImport;

// Read data only. Never instantiate controls, resolve XAML extensions or follow external references.
internal static class LegacyText
{
    private static readonly XNamespace Wpf = LegacyPage.Wpf;
    private const int MaxCharacters = 20_000;

    internal static string ReadContent(XElement element)
    {
        var text = new StringBuilder();
        Append((string)element.Attribute("Text"));
        ReadChildren(element, 0);
        return text.ToString().ReplaceLineEndings("\n");

        void Append(string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            if (value.Length > MaxCharacters - text.Length) throw new InvalidDataException("单个文字对象超过 20,000 字符。");
            text.Append(value);
        }

        void ReadChildren(XElement parent, int depth)
        {
            if (depth > 24) throw new InvalidDataException("文字样式嵌套过深。");
            foreach (var node in parent.Nodes())
            {
                if (node is XText literal) { Append(literal.Value); continue; }
                if (node is not XElement part) continue;
                if (part.Name.Namespace != Wpf) throw new InvalidDataException("不支持的文字对象。");
                switch (part.Name.LocalName)
                {
                    case "LineBreak": Append("\n"); break;
                    case "Run":
                        Append((string)part.Attribute("Text"));
                        ReadChildren(part, depth + 1);
                        break;
                    case "Bold": case "Italic": case "Underline": case "Span": case "Hyperlink":
                    case "TextBlock.Inlines": case "Span.Inlines": case "TextBox.Text": case "TextBlock.Text": case "Run.Text":
                        ReadChildren(part, depth + 1);
                        break;
                    default:
                        if (!part.Name.LocalName.Contains('.'))
                            throw new InvalidDataException($"不支持旧版行内对象 {part.Name.LocalName}。");
                        break;
                }
            }
        }
    }

    internal static object ToBoardText(XElement element, string content, long layer)
    {
        double Number(string name, double fallback) => string.Equals((string)element.Attribute(name), "Auto", StringComparison.OrdinalIgnoreCase)
            ? fallback : LegacyLayout.Number(element, name, fallback);
        double fontSize = Math.Clamp(Number("FontSize", 24), 8, 400);
        double lineHeight = Math.Clamp(Number("LineHeight", fontSize * 1.4) / fontSize, .8, 3);
        double left = LegacyLayout.Number(element, "InkCanvas.Left", 0);
        double top = LegacyLayout.Number(element, "InkCanvas.Top", 0);
        var lines = content.Split('\n');
        double width = Number("Width", Math.Clamp((lines.Max(line => line.Length) + 1) * fontSize, 40, 720));
        if (width <= 0 || width > 20_000) throw new InvalidDataException("文字对象宽度无效。");
        double rows = lines.Sum(line => Math.Max(1, Math.Ceiling(line.Length * fontSize / width)));
        double height = Number("Height", Math.Min(20_000, Math.Ceiling(rows * fontSize * lineHeight + 4)));
        if (height <= 0 || height > 20_000) throw new InvalidDataException("文字对象高度无效。");
        string font = (string)element.Attribute("FontFamily");
        if (font?.IndexOfAny(['/', '\\', ':', '#', '{', '}']) >= 0) font = null;
        double opacity = Math.Clamp(Number("Opacity", 1), 0, 1);
        return new
        {
            Type = "text", Content = content, Source = "legacy", FontFamily = font, FontSize = fontSize,
            Color = BrushColor(element, "Foreground", opacity) ?? "#FF202024",
            BackgroundColor = BrushColor(element, "Background", opacity),
            Align = ((string)element.Attribute("TextAlignment") ?? "Left").ToLowerInvariant(),
            LineHeight = lineHeight, Left = left, Top = top, Width = width, Height = height, LayerOrder = layer,
            Transform = LegacyLayout.Transform(element, left, top, width, height)
        };
    }

    private static string BrushColor(XElement element, string name, double opacity)
    {
        string value = (string)element.Attribute(name)
            ?? (string)element.Element(Wpf + (element.Name.LocalName + "." + name))?.Element(Wpf + "SolidColorBrush")?.Attribute("Color");
        if (string.IsNullOrWhiteSpace(value) || value.Length > 40 ||
            !value.All(c => char.IsAsciiLetterOrDigit(c) || c == '#')) return null;
        try
        {
            if (ColorConverter.ConvertFromString(value) is not Color color) return null;
            color.A = (byte)Math.Round(color.A * opacity);
            return color.ToString(CultureInfo.InvariantCulture);
        }
        catch (FormatException) { return null; }
    }
}
