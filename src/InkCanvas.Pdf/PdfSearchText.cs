using System.Text;
using UglyToad.PdfPig.Content;

namespace InkCanvas.Pdf;

/// <summary>Maps searchable UTF-16 positions to the original glyphs, including positioned word gaps.</summary>
internal sealed class PdfSearchText
{
    private readonly StringBuilder _text = new();
    private readonly List<int> _glyphs = new();

    public int GlyphAt(int offset) => _glyphs[offset];
    public override string ToString() => _text.ToString();

    public static string NormalizeQuery(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return "";
        var result = new PdfSearchText();
        result.Append(query, -1);
        return result.ToString().Trim();
    }

    public static PdfSearchText Read(IReadOnlyList<Letter> letters, CancellationToken token)
    {
        var result = new PdfSearchText();
        Letter previous = null;
        for (int index = 0; index < letters.Count; index++)
        {
            if ((index & 1023) == 0) token.ThrowIfCancellationRequested();
            var current = letters[index];
            if (string.IsNullOrEmpty(current.Value)) continue;
            if (previous is not null && IsWordGap(previous, current)) result.Append(" ", index);
            result.Append(current.Value, index);
            previous = current;
        }
        return result;
    }

    private void Append(string value, int glyph)
    {
        foreach (char c in value)
        {
            if (c is '\u00ad' or '\u200b' or '\ufeff') continue;
            if (char.IsWhiteSpace(c))
            {
                if (_text.Length == 0 || _text[^1] == ' ') continue;
                _text.Append(' ');
            }
            else _text.Append(c);
            if (glyph >= 0) _glyphs.Add(glyph);
        }
    }

    // Some generators position Latin words with TJ offsets or a new baseline instead of space glyphs.
    // Project onto the actual baseline so page rotation does not affect word boundaries.
    private static bool IsWordGap(Letter left, Letter right)
    {
        if (!char.IsAsciiLetterOrDigit(left.Value[^1]) || !char.IsAsciiLetterOrDigit(right.Value[0])) return false;
        double x = left.EndBaseLine.X - left.StartBaseLine.X, y = left.EndBaseLine.Y - left.StartBaseLine.Y;
        double length = Math.Sqrt(x * x + y * y);
        double size = Math.Min(left.PointSize, right.PointSize);
        if (length <= 0 || size <= 0) return false;
        double dx = right.StartBaseLine.X - left.EndBaseLine.X, dy = right.StartBaseLine.Y - left.EndBaseLine.Y;
        return dx * x + dy * y >= length * size * .2 || Math.Abs(dx * y - dy * x) >= length * size * .8;
    }
}
