using System.Runtime.InteropServices;
using System.Text;

namespace InkCanvas.Features.Ppt;

public sealed partial class PptInteropService
{
    private const int PlaceholderBody = 2;
    private const int GroupShape = 6;

    public (string Current, string Previous, string Next) ReadTeachingContext(PptSnapshot snapshot, int slideId, int index)
    {
        VerifyThread();
        if (slideId <= 0 || index < 1 || snapshot.Presentation is not { } presentationInfo || _app is null) return ("", "", "");
        using var scope = new ComScope();
        dynamic presentation = GetTeachingDocument(scope, snapshot);
        dynamic slides = scope.Own((object)presentation.Slides);
        dynamic current = scope.Own((object)slides[index]);
        if ((int)current.SlideID != slideId) return ("", "", "");
        string currentText = ReadTeachingSlideText(scope, current, 680);
        string previous = index > 1 ? ReadTeachingSlideText(scope, scope.Own((object)slides[index - 1]), 230) : "";
        string next = index < presentationInfo.SlideCount ? ReadTeachingSlideText(scope, scope.Own((object)slides[index + 1]), 230) : "";
        return (currentText, previous, next);
    }

    public PptSnapshot GetTeachingPresentation(string expectedId = null)
    {
        VerifyThread();
        if (!TryAttach() || _snapshot.Presentation is null)
            throw new InvalidOperationException("请先在 PowerPoint 或 WPS 演示中打开课件。");
        if (expectedId is not null && _snapshot.Presentation.Identity != expectedId)
            throw new InvalidOperationException("当前课件已切换，请重新读取课件标识。");
        return _snapshot;
    }

    public (PptSnapshot Snapshot, int SlideId, int Page, string Name, string Text, int? NextStart) ReadTeachingSlide(int? page, bool notes, int start,
        string expectedPresentation = null, int? expectedSlide = null)
    {
        var snapshot = GetTeachingPresentation(expectedPresentation);
        int index = page ?? snapshot.Slide?.Index ?? 1;
        if (index < 1 || index > snapshot.Presentation.SlideCount) throw new ArgumentOutOfRangeException(nameof(page), "课件中没有该页。");
        using var scope = new ComScope();
        dynamic presentation = GetTeachingDocument(scope, snapshot);
        dynamic slides = scope.Own((object)presentation.Slides);
        dynamic slide = scope.Own((object)slides[index]);
        int slideId = (int)slide.SlideID;
        if (expectedSlide.HasValue && slideId != expectedSlide.Value)
            throw new InvalidOperationException("课件页面已切换，请重新引用该页。");
        string text = notes ? ReadNotesText(scope, slide) : ReadTeachingSlideText(scope, slide);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        if (start > text.Length) throw new ArgumentOutOfRangeException(nameof(start));
        int end = Math.Min(text.Length, start + 900);
        if (end < text.Length && end > start && char.IsHighSurrogate(text[end - 1])) end--;
        return (snapshot, slideId, index, (string)slide.Name, text[start..end], end < text.Length ? end : null);
    }

    public void AppendTeachingNotes(string expectedId, int slideId, string text)
    {
        var snapshot = GetTeachingPresentation(expectedId);
        using var scope = new ComScope();
        dynamic presentation = GetTeachingDocument(scope, snapshot);
        if ((int)presentation.ReadOnly != 0) throw new InvalidOperationException("课件以只读方式打开。");
        dynamic slides = scope.Own((object)presentation.Slides);
        dynamic slide = scope.Own((object)slides.FindBySlideID(slideId));
        dynamic notes = FindNotesRange(scope, slide) ?? throw new InvalidOperationException("这一页没有演讲者备注占位符。");
        AppendNotes(scope, notes, text);
    }

    public (int SlideId, int Page) AppendTeachingSlide(string expectedId, string title, string text, string notesText)
    {
        var snapshot = GetTeachingPresentation(expectedId);
        if (snapshot.IsSlideShowRunning) throw new InvalidOperationException("请退出放映后添加幻灯片。");
        using var scope = new ComScope();
        dynamic presentation = GetTeachingDocument(scope, snapshot);
        if ((int)presentation.ReadOnly != 0) throw new InvalidOperationException("课件以只读方式打开。");
        dynamic slides = scope.Own((object)presentation.Slides);
        int index = (int)slides.Count + 1;
        const int titleAndTextLayout = 2;
        dynamic slide = scope.Own((object)slides.Add(index, titleAndTextLayout));
        try
        {
            int slideId = (int)slide.SlideID;
            int page = (int)slide.SlideIndex;
            dynamic shapes = scope.Own((object)slide.Shapes);
            dynamic titleRange = ShapeTextRange(scope, scope.Own((object)shapes.Title));
            dynamic bodyRange = FindBodyRange(scope, shapes) ?? throw new InvalidOperationException("新页版式缺少正文占位符。");
            titleRange.Text = title.ReplaceLineEndings(" ");
            bodyRange.Text = text.ReplaceLineEndings("\r");
            if (!string.IsNullOrWhiteSpace(notesText))
            {
                dynamic notes = FindNotesRange(scope, slide) ?? throw new InvalidOperationException("新页缺少演讲者备注占位符。");
                AppendNotes(scope, notes, notesText);
            }
            _cachedDetails = null;
            return (slideId, page);
        }
        catch (Exception error)
        {
            try { slide.Delete(); }
            catch (Exception cleanup) { throw new InvalidOperationException("新页可能只写入了部分内容，请检查课件。" + cleanup.Message, error); }
            throw;
        }
    }

    private object GetTeachingDocument(ComScope scope, PptSnapshot snapshot)
    {
        dynamic app = _app;
        object document = snapshot.IsSlideShowRunning ? GetShowPresentation(scope, app) : GetActivePresentation(scope, app);
        if (document is null) throw new InvalidOperationException("当前课件已关闭。");
        nint identity = Marshal.GetIUnknownForObject(document);
        try
        {
            if (identity != _presentationIdentity || snapshot.Presentation.Identity != _snapshot.Presentation?.Identity)
                throw new InvalidOperationException("当前课件已切换，请重新读取课件标识。");
            return document;
        }
        finally { Marshal.Release(identity); }
    }

    private static object FindNotesRange(ComScope scope, dynamic slide)
    {
        dynamic notesPage = scope.Own((object)slide.NotesPage);
        dynamic shapes = scope.Own((object)notesPage.Shapes);
        return FindBodyRange(scope, shapes);
    }

    private static string ReadNotesText(ComScope scope, dynamic slide)
    {
        dynamic range = FindNotesRange(scope, slide);
        return range is null ? "" : (string)range.Text ?? "";
    }

    private static object FindBodyRange(ComScope scope, dynamic shapes)
    {
        dynamic placeholders = scope.Own((object)shapes.Placeholders);
        int count = (int)placeholders.Count;
        for (int index = 1; index <= count; index++)
        {
            dynamic shape = scope.Own((object)placeholders[index]);
            dynamic format = scope.Own((object)shape.PlaceholderFormat);
            if ((int)format.Type == PlaceholderBody) return ShapeTextRange(scope, shape);
        }
        return null;
    }

    private static object ShapeTextRange(ComScope scope, dynamic shape)
    {
        dynamic frame = scope.Own((object)shape.TextFrame);
        return scope.Own((object)frame.TextRange);
    }

    private static void AppendNotes(ComScope scope, dynamic notes, string text)
    {
        string separator = string.IsNullOrWhiteSpace((string)notes.Text) ? "" : "\r";
        scope.Own((object)notes.InsertAfter(separator + text.ReplaceLineEndings("\r")));
    }

    private static string ReadTeachingSlideText(ComScope scope, dynamic slide, int limit = int.MaxValue)
    {
        dynamic shapes = scope.Own((object)slide.Shapes);
        var text = new StringBuilder();
        AppendShapeCollection(shapes, text, limit, 0);
        int length = Math.Min(limit, text.Length);
        if (length > 0 && length < text.Length && char.IsHighSurrogate(text[length - 1])) length--;
        return text.ToString(0, length).TrimEnd() + (length < text.Length ? "…" : "");
    }

    private static void AppendShapeCollection(dynamic shapes, StringBuilder text, int limit, int depth)
    {
        int count = (int)shapes.Count;
        for (int index = 1; index <= count && text.Length < limit; index++)
        {
            using var shapeScope = new ComScope();
            dynamic shape = shapeScope.Own((object)shapes[index]);
            if ((int)shape.Type == GroupShape && depth < 6)
            {
                dynamic group = shapeScope.Own((object)shape.GroupItems);
                AppendShapeCollection(group, text, limit, depth + 1);
            }
            else if (SafeInt(() => (int)shape.HasTable) == -1)
            {
                dynamic table = shapeScope.Own((object)shape.Table);
                dynamic rows = shapeScope.Own((object)table.Rows);
                dynamic columns = shapeScope.Own((object)table.Columns);
                int rowCount = (int)rows.Count, columnCount = (int)columns.Count;
                for (int row = 1; row <= rowCount && text.Length < limit; row++)
                for (int column = 1; column <= columnCount && text.Length < limit; column++)
                {
                    using var cellScope = new ComScope();
                    dynamic cell = cellScope.Own((object)table.Cell(row, column));
                    AppendShapeText(cellScope, cellScope.Own((object)cell.Shape), text);
                }
            }
            else AppendShapeText(shapeScope, shape, text);
        }
    }

    private static void AppendShapeText(ComScope scope, dynamic shape, StringBuilder text)
    {
        if ((int)shape.HasTextFrame == 0) return;
        dynamic range = ShapeTextRange(scope, shape);
        string content = (string)range.Text ?? "";
        if (!string.IsNullOrWhiteSpace(content)) text.AppendLine(content);
    }
}
