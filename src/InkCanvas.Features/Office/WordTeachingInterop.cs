using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace InkCanvas.Features.Office;

/// <summary>Uses the active document in the running Word or WPS Writer application on the owning STA.</summary>
public sealed class WordTeachingInterop : IDisposable
{
    [DllImport("ole32.dll", CharSet = CharSet.Unicode)]
    private static extern int CLSIDFromProgID(string progId, out Guid clsid);
    [DllImport("oleaut32.dll")]
    private static extern int GetActiveObject(ref Guid clsid, nint reserved, out nint pointer);

    private const int MainTextStory = 1;
    private const int SelectionInsertionPoint = 1;
    private const int SelectionNormal = 2;
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private nint _document;
    private string _documentId;

    public sealed record SelectionInfo(string Id, int Start, int End, string Text);
    public sealed record DocumentInfo(string Id, string Application, string Name, bool ReadOnly, bool Protected,
        string Text, int? NextStart, SelectionInfo Selection);

    public DocumentInfo Read(string application, int start)
    {
        VerifyThread();
        using var scope = new ComScope();
        var (app, document, office) = GetDocument(scope, application);
        dynamic doc = document;
        string id = TrackDocument(document);
        dynamic content = scope.Own((object)doc.Content);
        int bodyEnd = (int)content.End;
        if (start < 0 || start > bodyEnd) throw new ArgumentOutOfRangeException(nameof(start));
        int end = start + Math.Min(900, bodyEnd - start);
        content.SetRange(start, end);
        string text = (string)content.Text ?? "";
        if (end < bodyEnd && text.Length > 0 && char.IsHighSurrogate(text[^1]))
        {
            text = text[..^1];
            end--;
        }
        var selection = GetSelection(scope, app, id, includePreview: true).Info;
        return new(id, office, (string)doc.Name, (bool)doc.ReadOnly, (int)doc.ProtectionType != -1,
            text, end < bodyEnd ? end : null, selection);
    }

    public void Edit(string application, string documentId, string action, string text, string selectionId)
    {
        VerifyThread();
        using var scope = new ComScope();
        var (app, document, _) = GetDocument(scope, application);
        if (TrackDocument(document) != documentId) throw new InvalidOperationException("Word/WPS 文档已切换，请重新读取文档标识。");
        dynamic doc = document;
        if ((bool)doc.ReadOnly || (int)doc.ProtectionType != -1)
            throw new InvalidOperationException("文档为只读或受保护状态。");
        text = text.ReplaceLineEndings("\r");
        if (action == "append")
        {
            dynamic content = scope.Own((object)doc.Content);
            int last = Math.Max(0, (int)content.End - 1);
            content.SetRange(last, last);
            content.InsertAfter((last > 0 ? "\r" : "") + text);
            return;
        }
        var (range, selection) = GetSelection(scope, app, documentId, includePreview: false);
        if (selection is null || selection.Id != selectionId)
            throw new InvalidOperationException("正文选区或插入点已变化，请重新读取。");
        dynamic target = range;
        switch (action)
        {
            case "insert":
                target.SetRange(selection.End, selection.End);
                target.InsertAfter(text);
                break;
            case "replace_selection" when selection.Start < selection.End:
                target.Text = text;
                break;
            case "comment_selection" when selection.Start < selection.End:
                dynamic comments = scope.Own((object)doc.Comments);
                scope.Own((object)comments.Add(target, text));
                break;
            default:
                throw new ArgumentException("请为替换或批注选中一段正文，并选择有效的操作。");
        }
    }

    private static (object App, object Document, string Office) GetDocument(ComScope scope, string application)
    {
        if (application is not (null or "" or "word" or "wps")) throw new ArgumentException("应用须为 word 或 wps。");
        foreach (var (office, progId) in new[] { ("word", "Word.Application"), ("wps", "KWPS.Application"), ("wps", "WPS.Application") })
        {
            if (!string.IsNullOrEmpty(application) && office != application) continue;
            if (CLSIDFromProgID(progId, out Guid classId) != 0 || GetActiveObject(ref classId, 0, out nint pointer) != 0 || pointer == 0) continue;
            dynamic app;
            try { app = scope.Own(Marshal.GetObjectForIUnknown(pointer)); }
            finally { Marshal.Release(pointer); }
            try
            {
                dynamic documents = scope.Own((object)app.Documents);
                if ((int)documents.Count == 0) continue;
                object document = scope.Own((object)app.ActiveDocument);
                if (document is not null) return (app, document, office);
            }
            catch (Exception error) when (error is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        }
        throw new InvalidOperationException("请在 Word 或 WPS 文字中打开可联动的文档。");
    }

    private string TrackDocument(object document)
    {
        nint identity = Marshal.GetIUnknownForObject(document);
        if (_document == identity) Marshal.Release(identity);
        else
        {
            Dispose();
            _document = identity;
            _documentId = Guid.NewGuid().ToString("N");
        }
        return _documentId;
    }

    private (object Range, SelectionInfo Info) GetSelection(ComScope scope, object app, string documentId, bool includePreview)
    {
        dynamic selection = scope.Own((object)((dynamic)app).Selection);
        if (selection is null || (int)selection.StoryType != MainTextStory || (int)selection.Type is not (SelectionInsertionPoint or SelectionNormal))
            return (null, null);
        dynamic range = scope.Own((object)selection.Range);
        object rangeDocument = scope.Own((object)range.Document);
        nint identity = Marshal.GetIUnknownForObject(rangeDocument);
        try { if (identity != _document) return (null, null); }
        finally { Marshal.Release(identity); }
        int start = (int)range.Start, end = (int)range.End;
        if (end - start > 16000) return (null, null);
        string text = (string)range.Text ?? "";
        string id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{documentId}:{start}:{end}:{text}")));
        int previewEnd = Math.Min(360, text.Length);
        if (previewEnd < text.Length && char.IsHighSurrogate(text[previewEnd - 1])) previewEnd--;
        string preview = includePreview ? text[..previewEnd] + (previewEnd < text.Length ? "…" : "") : "";
        return (range, new(id, start, end, preview));
    }

    private void VerifyThread()
    {
        if (Environment.CurrentManagedThreadId != _thread || Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new InvalidOperationException("Office COM 必须在应用的 STA 线程调用。");
    }

    public void Dispose()
    {
        VerifyThread();
        if (_document != 0) Marshal.Release(_document);
        _document = 0;
        _documentId = null;
    }

    private sealed class ComScope : IDisposable
    {
        private readonly List<object> _objects = new();
        public object Own(object value) { if (value is not null && Marshal.IsComObject(value)) _objects.Add(value); return value; }
        public void Dispose()
        {
            for (int index = _objects.Count - 1; index >= 0; index--)
                Marshal.ReleaseComObject(_objects[index]);
        }
    }
}
