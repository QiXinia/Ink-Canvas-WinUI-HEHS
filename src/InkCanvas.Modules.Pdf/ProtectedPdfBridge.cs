using System.Text.Json;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Pdf;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Windows.Storage.Streams;

namespace InkCanvas.Modules.Pdf;

/// <summary>Runs the shared, offline PDF annotation engine inside a private WebView2 origin.</summary>
internal sealed class ProtectedPdfBridge : IDisposable
{
    private const string ResourcePrefix = "pdf-reader/";
    private const int Chunk = 196608;
    private const int RangeSize = 512 * 1024;
    private const int MaximumBytes = 216 * 1024 * 1024;
    private const int MaximumRevisionBytes = 16 * 1024 * 1024;
    private const int MaximumInkBytes = 8 * 1024 * 1024;
    private const string DocumentId = "'annotations'";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly System.Reflection.Assembly Assets = typeof(ProtectedPdfBridge).Assembly;
    private static readonly Dictionary<string, string> Resources = Assets.GetManifestResourceNames()
        .Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal))
        .ToDictionary(name => name[ResourcePrefix.Length..].Replace('\\', '/'), StringComparer.Ordinal);
    private readonly Grid _host;
    private readonly string _origin = "https://pdf-" + Guid.NewGuid().ToString("N") + ".inkcanvas.invalid/";
    private readonly string _rangeId = Guid.NewGuid().ToString();
    private readonly FileStream _source;
    private readonly WebView2 _view = new() { Width = 1, Height = 1, Opacity = 0.01, IsHitTestVisible = false, IsTabStop = false };
    public bool CanAnnotate { get; private set; }

    private ProtectedPdfBridge(Grid host, string snapshot)
    {
        _host = host;
        _source = new FileStream(snapshot, FileMode.Open, FileAccess.Read, FileShare.Read, RangeSize, FileOptions.RandomAccess);
        host.Children.Insert(0, _view);
    }

    public static async Task<ProtectedPdfBridge> OpenAsync(Grid host, PdfAnnotationFile file, CancellationToken token)
    {
        var bridge = new ProtectedPdfBridge(host, file.SnapshotPath);
        try
        {
            await bridge._view.EnsureCoreWebView2Async().AsTask(token);
            var core = bridge._view.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsWebMessageEnabled = false;
            core.NavigationStarting += (_, args) => args.Cancel = args.Uri != bridge._origin + "reader.html";
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, args) => args.Cancel = true;
            core.AddWebResourceRequestedFilter(bridge._origin + "*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += async (_, args) => await bridge.ServeAsync(core, args);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var navigation = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Navigated(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args) => navigation.TrySetResult(args);
            core.NavigationCompleted += Navigated;
            try
            {
                bridge._view.Source = new Uri(bridge._origin + "reader.html");
                var completed = await navigation.Task.WaitAsync(timeout.Token);
                if (!completed.IsSuccess || await bridge.ScriptAsync<bool?>("!!window.pdfReader", timeout.Token) != true)
                    throw new IOException($"{Loc.T("modules.pdf.module.openFailed")} ({completed.WebErrorStatus})");
            }
            catch (OperationCanceledException error) when (!token.IsCancellationRequested)
            { throw new IOException(Loc.T("modules.pdf.module.openFailed"), error); }
            finally { core.NavigationCompleted -= Navigated; }
            var request = JsonSerializer.Serialize(new { id = bridge._rangeId, length = bridge._source.Length, password = file.Password ?? "" });
            var reply = await bridge.RequestAsync<OpenResult>("openRange", request, token);
            if (reply.Value?.Status == "password")
                throw new PdfPasswordRequiredException(Loc.T("modules.pdf.file.passwordRequired"), null);
            if (reply.Value?.Status != "opened" || reply.Value.Encrypted != true || reply.Value.Sizes?.Length != file.Pages.Count)
                throw new UnauthorizedAccessException(Loc.T("modules.pdf.file.viewOnly"));
            bridge.CanAnnotate = reply.Value.CanAnnotate;
            return bridge;
        }
        catch
        {
            bridge.Dispose();
            throw;
        }
    }

    private async Task ServeAsync(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            string uri = args.Request.Uri;
            string path = args.Request.Method == "GET" && uri.StartsWith(_origin, StringComparison.Ordinal) ? uri[_origin.Length..] : "";
            string rangePrefix = "source/" + _rangeId + "/";
            if (path.StartsWith(rangePrefix, StringComparison.Ordinal))
            {
                string[] range = path[rangePrefix.Length..].Split('/');
                if (range.Length == 2 && long.TryParse(range[0], System.Globalization.NumberStyles.None, null, out long offset) &&
                    int.TryParse(range[1], System.Globalization.NumberStyles.None, null, out int length) &&
                    length is > 0 and <= RangeSize && offset <= _source.Length - length)
                {
                    byte[] bytes = new byte[length];
                    _source.Position = offset;
                    _source.ReadExactly(bytes);
                    args.Response = await LocalResponseAsync(core, bytes, "application/octet-stream");
                    return;
                }
            }
            if (!Resources.TryGetValue(path, out string name))
            {
                args.Response = core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
                return;
            }
            using var resource = Assets.GetManifestResourceStream(name);
            byte[] content = new byte[checked((int)resource.Length)];
            resource.ReadExactly(content);
            string type = Path.GetExtension(name) switch
            {
                ".html" => "text/html; charset=utf-8",
                ".js" or ".mjs" => "text/javascript; charset=utf-8",
                ".wasm" => "application/wasm",
                _ => "application/octet-stream"
            };
            args.Response = await LocalResponseAsync(core, content, type);
        }
        catch (Exception) when (_view.CoreWebView2 is not null)
        {
            args.Response = core.Environment.CreateWebResourceResponse(null, 500, "Internal Server Error", "");
        }
        finally { deferral.Complete(); }
    }

    private static async Task<CoreWebView2WebResourceResponse> LocalResponseAsync(CoreWebView2 core, byte[] bytes, string type)
    {
        var content = new InMemoryRandomAccessStream();
        try
        {
            using var writer = new DataWriter(content);
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            writer.DetachStream();
            content.Seek(0);
            return core.Environment.CreateWebResourceResponse(content, 200, "OK",
                FormattableString.Invariant($"Content-Type: {type}\r\nContent-Length: {bytes.Length}\r\nCache-Control: no-store\r\n"));
        }
        catch { content.Dispose(); throw; }
    }

    public async Task<IReadOnlyDictionary<int, IReadOnlyList<InkStroke>>> ReadInkAsync(
        IReadOnlyList<PdfPageGeometry> pages, CancellationToken token)
    {
        var reply = await RequestAsync<StrokeRecord[]>("readInk", "null", token);
        var ink = new Dictionary<int, List<InkStroke>>();
        foreach (var record in reply.Value ?? [])
        {
            if ((uint)record.Page >= (uint)pages.Count || !float.IsFinite(record.Width) || record.Width is <= 0 or > 256 ||
                record.Points is not { Length: >= 2 } points || points.Length % 2 != 0)
                throw new InvalidDataException(Loc.T("modules.pdf.file.invalidPageSize"));
            float scale = pages[record.Page].DipWidth / 1000f;
            var stroke = new InkStroke(new StrokeAttributes
            {
                Color = InkColor.FromPackedArgb(record.Color),
                BaseWidth = record.Width * scale,
                TaperKind = TaperKind.None
            });
            for (int i = 0; i < points.Length; i += 2)
            {
                if (!float.IsFinite(points[i]) || !float.IsFinite(points[i + 1]))
                    throw new InvalidDataException(Loc.T("modules.pdf.file.invalidPageSize"));
                stroke.AddPoint(points[i] * scale, points[i + 1] * scale);
            }
            stroke.Complete();
            if (!ink.TryGetValue(record.Page, out var strokes)) ink.Add(record.Page, strokes = []);
            strokes.Add(stroke);
        }
        return ink.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<InkStroke>)pair.Value);
    }

    public Task<byte[]> RenderPageAsync(int page, CancellationToken token) => OnUiAsync(async () =>
    {
        var reply = await RequestAsync<string>("page", page.ToString(System.Globalization.CultureInfo.InvariantCulture), token);
        return Convert.FromBase64String(reply.Value);
    });

    public Task SaveAsync(Stream destination, IReadOnlyDictionary<int, IReadOnlyList<InkStroke>> ink,
        IReadOnlyList<PdfPageGeometry> pages, CancellationToken token) => OnUiAsync(async () =>
    {
        await WriteInkAsync(destination, ink, pages, token);
        return true;
    });

    public async Task WriteInkAsync(Stream destination, IReadOnlyDictionary<int, IReadOnlyList<InkStroke>> ink,
        IReadOnlyList<PdfPageGeometry> pages, CancellationToken token)
    {
        var records = new List<StrokeRecord>();
        foreach (var item in ink)
        {
            float scale = 1000f / pages[item.Key].DipWidth;
            foreach (var stroke in item.Value)
            {
                token.ThrowIfCancellationRequested();
                if (stroke.Count == 0 || stroke.Attributes.EffectiveColor.A == 0) continue;
                var points = new float[checked(stroke.Count * 2)];
                for (int i = 0; i < stroke.Count; i++)
                {
                    points[i * 2] = stroke.Points[i].X * scale;
                    points[i * 2 + 1] = stroke.Points[i].Y * scale;
                }
                records.Add(new(item.Key, stroke.Attributes.EffectiveColor.PackedArgb, stroke.Attributes.BaseWidth * scale, points));
            }
        }
        using var input = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(records, JsonOptions), writable: false);
        await UploadAsync(input, MaximumInkBytes, token);
        var reply = await RequestAsync<SaveResult>("saveInk", "null", token);
        try
        {
            if (reply.Value is null || reply.Value.Annotations != records.Count || reply.Value.SourceSize != _source.Length ||
                reply.Value.Size is < 0 or > MaximumRevisionBytes || reply.Value.SourceSize + reply.Value.Size > MaximumBytes)
                throw new InvalidDataException(Loc.T("modules.pdf.save.failedTitle"));
            await using (var original = new FileStream(_source.Name, FileMode.Open, FileAccess.Read, FileShare.Read,
                128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await original.CopyToAsync(destination, 128 * 1024, token);
            }
            byte[] buffer = new byte[Chunk];
            for (int offset = 0; offset < reply.Value.Size;)
            {
                int count = Math.Min(Chunk, reply.Value.Size - offset);
                string text = await ScriptAsync<string>(FormattableString.Invariant($"pdfReader.takeBytes({reply.Id},{offset},{count})"), token);
                if (!Convert.TryFromBase64String(text, buffer, out int written) || written != count)
                    throw new InvalidDataException(Loc.T("modules.pdf.save.failedTitle"));
                await destination.WriteAsync(buffer.AsMemory(0, written), token);
                offset += written;
            }
        }
        finally { await ScriptAsync<object>($"pdfReader.clear({reply.Id})", CancellationToken.None); }
    }

    private async Task UploadAsync(Stream input, int maximum, CancellationToken token)
    {
        if (input.Length < 1 || input.Length > maximum ||
            !await ScriptAsync<bool>(FormattableString.Invariant($"pdfReader.begin({input.Length})"), token))
            throw new InvalidDataException(Loc.T("modules.pdf.file.viewOnly"));
        byte[] buffer = new byte[Chunk];
        for (long offset = 0; offset < input.Length;)
        {
            int size = (int)Math.Min(Chunk, input.Length - offset);
            await input.ReadExactlyAsync(buffer.AsMemory(0, size), token);
            var encoded = Convert.ToBase64String(buffer, 0, size);
            if (!await ScriptAsync<bool>("pdfReader.append(" + JsonSerializer.Serialize(encoded) + ")", token))
                throw new InvalidDataException(Loc.T("modules.pdf.save.failedTitle"));
            offset += size;
        }
    }

    private async Task<(T Value, int Id)> RequestAsync<T>(string operation, string argument, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        int id = await ScriptAsync<int>("pdfReader.start(" + JsonSerializer.Serialize(operation) + "," + DocumentId + "," + argument + ")", timeout.Token);
        string status;
        while ((status = await ScriptAsync<string>(FormattableString.Invariant($"pdfReader.status({id})"), timeout.Token)) == "pending")
            await Task.Delay(50, timeout.Token);
        if (status != "ok") throw new InvalidDataException(Loc.T("modules.pdf.save.failedTitle"));
        var payload = new System.Text.StringBuilder();
        for (int offset = 0; offset <= MaximumInkBytes; offset += Chunk)
        {
            int count = Math.Min(Chunk, MaximumInkBytes + 1 - offset);
            string part = await ScriptAsync<string>(FormattableString.Invariant($"pdfReader.take({id},{offset},{count})"), timeout.Token);
            if (offset + part.Length > MaximumInkBytes) break;
            payload.Append(part);
            if (part.Length < count) return (JsonSerializer.Deserialize<T>(payload.ToString(), JsonOptions), id);
        }
        throw new InvalidDataException(Loc.T("modules.pdf.save.failedTitle"));
    }

    private async Task<T> ScriptAsync<T>(string script, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return JsonSerializer.Deserialize<T>(await _view.CoreWebView2.ExecuteScriptAsync(script).AsTask(token));
    }

    private Task<T> OnUiAsync<T>(Func<Task<T>> action)
    {
        var dispatcher = _view.DispatcherQueue;
        if (dispatcher.HasThreadAccess) return action();
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!dispatcher.TryEnqueue(async () =>
        {
            try { result.SetResult(await action()); }
            catch (OperationCanceledException canceled) { result.SetCanceled(canceled.CancellationToken); }
            catch (Exception error) { result.SetException(error); }
        }))
            result.SetException(new ObjectDisposedException(nameof(ProtectedPdfBridge)));
        return result.Task;
    }

    public Task CloseAsync() => OnUiAsync(() =>
    {
        Dispose();
        return Task.FromResult(true);
    });

    public void Dispose()
    {
        try { _view.Close(); }
        finally
        {
            _host.Children.Remove(_view);
            _source.Dispose();
        }
    }

    private sealed record OpenResult(string Status, bool Encrypted, bool CanAnnotate, float[][] Sizes);
    private sealed record SaveResult(int Size, long SourceSize, int Annotations);
    private sealed record StrokeRecord(int Page, uint Color, float Width, float[] Points);
}
