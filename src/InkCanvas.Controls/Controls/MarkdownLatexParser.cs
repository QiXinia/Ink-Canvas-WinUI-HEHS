using InkCanvas.Core.Latex;
using Markdig.Extensions.Mathematics;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Syntax;

namespace InkCanvas.Controls.Controls;

internal sealed class MarkdownLatexParser : InlineParser
{
    public MarkdownLatexParser() => OpeningCharacters = ['$', '\\'];

    public override bool Match(InlineProcessor processor, ref StringSlice slice)
    {
        string text = slice.Text;
        int start = slice.Start;
        char delimiter = slice.CurrentChar;
        bool dollars = delimiter == '$';
        bool display;
        int openingLength;
        char closing;
        if (dollars)
        {
            if (start > 0 && text[start - 1] == '$') return false;
            display = slice.PeekChar() == '$';
            openingLength = display ? 2 : 1;
            closing = '$';
        }
        else
        {
            char bracket = slice.PeekChar();
            if (bracket is not ('(' or '[')) return false;
            display = bracket == '[';
            openingLength = 2;
            closing = display ? ']' : ')';
        }

        int bodyStart = start + openingLength;
        if (bodyStart > slice.End || dollars && !display && char.IsWhiteSpace(text[bodyStart])) return false;
        int limit = Math.Min(slice.End, bodyStart + LatexToMathML.MaxLatexLength + 1);
        for (int end = bodyStart; end <= limit; end++)
        {
            char current = text[end];
            if (!display && current is '\r' or '\n') return false;
            bool hasNext = end < slice.End;
            if (current == '\\')
            {
                if (dollars || !hasNext || text[end + 1] != closing) { end++; continue; }
            }
            else if (!dollars || current != '$') continue;

            int closingLength = dollars && !display ? 1 : 2;
            if (dollars && (display ? !hasNext || text[end + 1] != '$'
                : hasNext && (text[end + 1] == '$' || char.IsDigit(text[end + 1])) || end > bodyStart && char.IsWhiteSpace(text[end - 1])))
                return false;
            var content = new StringSlice(text, bodyStart, end - 1);
            if (string.IsNullOrWhiteSpace(content.ToString())) return false;
            int last = end + closingLength - 1;
            processor.Inline = new MathInline
            {
                Content = content,
                Delimiter = closing,
                DelimiterCount = display ? 2 : 1,
                Span = new SourceSpan(processor.GetSourcePosition(start, out int line, out int column), processor.GetSourcePosition(last)),
                Line = line,
                Column = column,
            };
            slice.Start = last + 1;
            return true;
        }
        return false;
    }
}
