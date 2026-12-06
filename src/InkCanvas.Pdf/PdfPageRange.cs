using System.Globalization;
using InkCanvas.Core.Localization;

namespace InkCanvas.Pdf;

public static class PdfPageRange
{
    /// <summary>Parse user-facing, one-based page ranges without unbounded expansion.</summary>
    public static IReadOnlyList<int> Parse(string value, int pageCount, int maximum)
    {
        var pages = new SortedSet<int>();
        foreach (string entry in (value ?? "").Replace('，', ',').Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = entry.Split('-', StringSplitOptions.TrimEntries);
            if (parts.Length > 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int start)
                || !int.TryParse(parts[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int end)
                || start < 1 || end < start || end > pageCount) throw new FormatException(Loc.T("modules.pdf.pageRange.invalid"));
            if ((long)end - start + 1 > maximum) throw new FormatException(Loc.T("modules.pdf.pageRange.exceedsCapacity"));
            for (int p = start; p <= end; p++)
            { pages.Add(p - 1); if (pages.Count > maximum) throw new FormatException(Loc.T("modules.pdf.pageRange.exceedsCapacity")); }
        }
        if (pages.Count == 0) throw new FormatException(Loc.T("modules.pdf.pageRange.selectAtLeastOne"));
        return pages.ToArray();
    }
}
