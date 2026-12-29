using System.Buffers.Text;
using PdfSharp.Pdf;

namespace InkCanvas.Pdf;

/// <summary>Bounds the original byte ranges of the classic one-revision interchange format.</summary>
internal sealed class PdfBoardPageEnvelope(Dictionary<int, int> offsets, int xref, int root, int? info)
{
    private readonly Dictionary<int, int> _ends = ObjectEnds(offsets, xref);
    public int Root { get; } = root;
    public int? Info { get; } = info;
    public int Count => offsets.Count;

    public static bool TryRead(ReadOnlySpan<byte> bytes, out PdfBoardPageEnvelope result, CancellationToken token)
    {
        result = null;
        int tailStart = bytes.LastIndexOf("startxref"u8);
        if (tailStart < 9 || bytes.Length - tailStart > 128) return false;
        var tail = new Cursor(bytes[tailStart..]);
        if (!tail.Read("startxref"u8) || !tail.ReadNumber(out int xref) || xref < 9 || xref >= tailStart ||
            !tail.Read("%%EOF"u8) || !tail.AtEnd) return false;
        var cursor = new Cursor(bytes[xref..tailStart]);
        if (!cursor.Read("xref"u8)) return false;
        var offsets = new Dictionary<int, int>();
        var indexedIds = new HashSet<int>();
        int tableItems = 0, highestId = 0;
        while (!cursor.Read("trailer"u8))
        {
            if (!cursor.ReadNumber(out int first) || !cursor.ReadNumber(out int count) || count <= 0 ||
                count > 40_000 - tableItems || first > 40_000 - count) return false;
            tableItems += count;
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                if (!cursor.ReadNumber(out int offset) || !cursor.ReadNumber(out int generation)) return false;
                var status = cursor.Word();
                int id = first + i;
                if (!indexedIds.Add(id)) return false;
                if (status.SequenceEqual("f"u8)) continue;
                if (!status.SequenceEqual("n"u8) || id == 0 || generation != 0 || offset < 9 || offset >= xref ||
                    !offsets.TryAdd(id, offset)) return false;
                highestId = Math.Max(id, highestId);
            }
        }
        if (!indexedIds.Contains(0) || offsets.Count < 3 || offsets.Values.Distinct().Count() != offsets.Count ||
            !cursor.Read("<<"u8)) return false;
        if (!ReadTrailer(ref cursor, highestId, offsets, out int root, out int? info)) return false;

        int objectStart = offsets.Values.Min();
        var header = new Cursor(bytes[..objectStart]);
        var version = header.Word();
        if (version.Length != 8 || !version.StartsWith("%PDF-"u8) || version[5] is not ((byte)'1' or (byte)'2') ||
            version[6] != '.' || version[7] is < (byte)'0' or > (byte)'9') return false;
        if (header.Next == '%' && !header.ReadBinaryHeader()) return false;
        if (!header.AtEnd) return false;
        result = new(offsets, xref, root, info);
        return true;
    }

    public bool Matches(ReadOnlySpan<byte> bytes, PdfObject item)
    {
        if (item.Reference is not { } reference || !offsets.TryGetValue(reference.ObjectNumber, out int start) ||
            reference.Position != start) return false;
        var part = new Cursor(bytes[start.._ends[reference.ObjectNumber]]);
        if (!part.ReadNumber(out int id) || id != reference.ObjectNumber || !part.ReadNumber(out int generation) ||
            generation != 0 || !part.Read("obj"u8)) return false;

        int depth = 0;
        while (!part.AtEnd)
        {
            if (part.Read("endobj"u8)) return depth == 0 && item is not PdfDictionary { Stream: not null } && part.AtEnd;
            if (part.Read("stream"u8))
                return depth == 0 && item is PdfDictionary { Stream: { } stream } && part.SkipStream(stream.Length) &&
                    part.Read("endstream"u8) && part.Read("endobj"u8) && part.AtEnd;
            if (part.Read("<<"u8) || part.Read("["u8))
            {
                if (++depth > 64) return false;
            }
            else if (part.Read(">>"u8) || part.Read("]"u8))
            {
                if (--depth < 0) return false;
            }
            else if (part.Next == '(')
            {
                if (!part.ReadLiteral()) return false;
            }
            else if (part.Next == '<')
            {
                if (!part.ReadHex(out _)) return false;
            }
            else
            {
                var value = part.Word();
                if (value.IsEmpty || value[0] is (byte)'%' or (byte)'>' or (byte)')' || value.SequenceEqual("obj"u8)) return false;
            }
        }
        return false;
    }

    private static Dictionary<int, int> ObjectEnds(Dictionary<int, int> offsets, int xref)
    {
        var output = new Dictionary<int, int>(offsets.Count);
        int end = xref;
        foreach (var pair in offsets.OrderByDescending(pair => pair.Value))
        {
            output.Add(pair.Key, end);
            end = pair.Value;
        }
        return output;
    }

    private static bool ReadTrailer(ref Cursor cursor, int highestId, Dictionary<int, int> offsets, out int root, out int? info)
    {
        root = 0;
        info = null;
        int size = 0;
        bool hasId = false;
        while (!cursor.Read(">>"u8))
        {
            var key = cursor.Word();
            if (key.SequenceEqual("/Root"u8) && root == 0)
            {
                if (!ReadReference(ref cursor, offsets, out root)) return false;
            }
            else if (key.SequenceEqual("/Info"u8) && !info.HasValue)
            {
                if (!ReadReference(ref cursor, offsets, out int value)) return false;
                info = value;
            }
            else if (key.SequenceEqual("/Size"u8) && size == 0)
            {
                if (!cursor.ReadNumber(out size) || size <= highestId || size > 40_001) return false;
            }
            else if (key.SequenceEqual("/ID"u8) && !hasId)
            {
                if (!cursor.Read("["u8) || !cursor.ReadHex(out int first) || !cursor.ReadHex(out int second) ||
                    first != 32 || second != 32 || !cursor.Read("]"u8)) return false;
                hasId = true;
            }
            else return false;
        }
        if (cursor.Next == '%' && !cursor.ReadGeneratorComment()) return false;
        return root > 0 && size > 0 && cursor.AtEnd;
    }

    private static bool ReadReference(ref Cursor cursor, Dictionary<int, int> offsets, out int id) =>
        cursor.ReadNumber(out id) && offsets.ContainsKey(id) && cursor.Read("0"u8) && cursor.Read("R"u8);

    private ref struct Cursor
    {
        private readonly ReadOnlySpan<byte> bytes;
        private int _position;
        public Cursor(ReadOnlySpan<byte> data) => bytes = data;
        private static bool Space(byte value) => value is 0 or 9 or 10 or 12 or 13 or 32;
        private static bool EndOfLine(byte value) => value is 10 or 13;
        private static bool Delimiter(byte value) => value is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']';

        public bool AtEnd => Next == 0;
        public byte Next
        {
            get
            {
                while (_position < bytes.Length && Space(bytes[_position])) _position++;
                return _position < bytes.Length ? bytes[_position] : (byte)0;
            }
        }

        public ReadOnlySpan<byte> Word()
        {
            _ = Next;
            int start = _position;
            while (_position < bytes.Length && !Space(bytes[_position]) && !Delimiter(bytes[_position]) &&
                (_position == start || bytes[_position] is not ((byte)'/' or (byte)'%'))) _position++;
            return bytes[start.._position];
        }

        public bool Read(ReadOnlySpan<byte> expected)
        {
            byte next = Next;
            var remaining = bytes[_position..];
            if (!remaining.StartsWith(expected)) return false;
            if (!Delimiter(next) && remaining.Length > expected.Length && !Space(remaining[expected.Length]) &&
                !Delimiter(remaining[expected.Length]) && remaining[expected.Length] is not ((byte)'/' or (byte)'%')) return false;
            _position += expected.Length;
            return true;
        }

        public bool ReadNumber(out int value)
        {
            var word = Word();
            return Utf8Parser.TryParse(word, out value, out int count) && value >= 0 && count == word.Length;
        }

        public bool ReadHex(out int digits)
        {
            digits = 0;
            if (Next != '<') return false;
            for (_position++; _position < bytes.Length; _position++)
            {
                byte value = bytes[_position];
                if (value == '>') { _position++; return true; }
                if (Space(value)) continue;
                if (value is not (>= (byte)'0' and <= (byte)'9' or >= (byte)'a' and <= (byte)'f' or >= (byte)'A' and <= (byte)'F')) return false;
                digits++;
            }
            return false;
        }

        public bool ReadLiteral()
        {
            int depth = 1;
            for (_position++; _position < bytes.Length; _position++)
            {
                switch (bytes[_position])
                {
                    case (byte)'\\': _position++; break;
                    case (byte)'(': if (++depth > 64) return false; break;
                    case (byte)')': if (--depth == 0) { _position++; return true; } break;
                }
            }
            return false;
        }

        public bool SkipStream(int length)
        {
            if (_position >= bytes.Length || !EndOfLine(bytes[_position])) return false;
            if (bytes[_position++] == '\r' && _position < bytes.Length && bytes[_position] == '\n') _position++;
            if (length < 0 || length > bytes.Length - _position) return false;
            _position += length;
            return true;
        }

        public bool ReadBinaryHeader()
        {
            int start = ++_position;
            while (_position < bytes.Length && bytes[_position] >= 128) _position++;
            return _position - start == 4 && (_position == bytes.Length || EndOfLine(bytes[_position]));
        }

        public bool ReadGeneratorComment()
        {
            var line = bytes[_position..];
            ReadOnlySpan<byte> prefix = "% Created with PDFsharp "u8;
            if (!line.StartsWith(prefix)) return false;
            _position += prefix.Length;
            return ReadVersion() && Read("(CORE)"u8) && Read("under"u8) && Read(".NET"u8) && ReadVersion() && AtEnd;
        }

        private bool ReadVersion()
        {
            var version = Word();
            if (version.Length is < 3 or > 20) return false;
            foreach (byte value in version)
                if (value is not (>= (byte)'0' and <= (byte)'9' or (byte)'.')) return false;
            return true;
        }
    }
}
