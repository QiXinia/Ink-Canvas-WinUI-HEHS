using InkCanvas.Extensibility;
using System.Numerics;
using InkCanvas.Controls.Lifecycle;
using InkCanvas.Core.Ink;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using InkCanvas.Pdf;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Streams;

namespace InkCanvas.Modules.Pdf;

public sealed class PdfModule : IApplicationModule
{
    private PdfWorkspaceService _service;
    public void Start(IModuleContext context)
    {
        _service = new PdfWorkspaceService(context.GetService<IDocumentWorkspaceHost>());
        _service.ConfigureReadingProgress();
        context.RegisterCleanup(_service.Dispose);
        context.Export<IPdfWorkspaceService>(_service);
        context.Export<IPdfFileService>(_service);
        context.Export<IPdfResumeService>(_service);
        context.RegisterCommand(new("open", "打开 PDF", "查看 PDF 并将墨迹批注保存到文件", "\uF3AD", CommandPlacement.QuickTool), () => _service.OpenAsync());
        context.RegisterCommand(new("import", "PDF 导入画板", "选择 PDF 页码并导入新画板页", "\uF15A", CommandPlacement.Insert, false), () => _service.ImportToBoardAsync());
        var workspace = context.GetService<IDocumentWorkspaceHost>();
        context.RegisterCleanup(context.GetService<IModuleSettingsRegistry>().Register(new(
            "inkcanvas.pdf.settings", "PDF 阅读与批注", "\uF3AD", "PDF 继续 阅读 页码 上次 进度 自动 恢复 提醒",
            builder =>
            {
                builder.AddSection("阅读进度");
                builder.AddView("PDF 续接方式", () =>
                {
                    var combo = new ComboBox { Header = "重新打开 PDF 时", HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 40 };
                    foreach (string option in new[] { "从第一页开始", "自动回到上次阅读页", "快速提醒" }) combo.Items.Add(option);
                    combo.SelectedIndex = (int)(workspace.Settings.Resume?.Pdf ?? Core.Settings.ResumeBehavior.Reminder);
                    combo.SelectionChanged += (_, _) =>
                    {
                        if (combo.SelectedIndex < 0) return;
                        workspace.Settings.Resume ??= new();
                        workspace.Settings.Resume.Pdf = (Core.Settings.ResumeBehavior)combo.SelectedIndex;
                        workspace.SavePreferences();
                        _ = _service.SaveReadingProgressSafelyAsync();
                    };
                    return combo;
                }, "上次阅读页 自动恢复 中断 重启");
                builder.AddInfo("每份 PDF 分别记忆页码。重启电脑后可自动打开上次文档，或显示 8 秒的继续提醒。忽略或超时后删除对应进度记录。文件被替换或修改时从第一页开始。");
            })).Dispose);
        _service.RegisterAssistant(context);
    }
    public void Stop() { _service?.Dispose(); _service = null; }
}

internal sealed partial class PdfWorkspaceService(IDocumentWorkspaceHost host) : IPdfWorkspaceService, IPdfFileService, IDisposable
{
    private PdfWindow _window;
    private bool _busy, _disposed;
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource _operation;
    private PdfWindow _operationWorkspace;

    public Task OpenAsync(string path = null) => OpenCoreAsync(path, CancellationToken.None, reportFailure: true);
    Task<bool> IPdfFileService.OpenAsync(string path) => OpenCoreAsync(path, CancellationToken.None, reportFailure: true);

    private async Task<bool> OpenCoreAsync(string path, CancellationToken token, bool reportFailure)
    {
        if (_disposed || _busy) return false;
        _busy = true;
        _operation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, token);
        PdfAnnotationFile file = null; PdfRasterizer renderer = null;
        try
        {
            path ??= await PickAsync();
            if (path is null || _disposed) return false;
            _operation.Token.ThrowIfCancellationRequested();
            if (_window is { } current && Path.GetFullPath(path).Equals(current.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                if (!await host.CloseActiveBoardAsync() || !ReferenceEquals(_window, current)) return false;
                WindowActivation.Show(current);
                return true;
            }
            await BeginOperationAsync("正在打开 PDF…");
            file = await OpenFileAsync(path);
            if (file is null) return false;
            renderer = await PdfRasterizer.OpenAsync(file, _operation.Token);
            if (_disposed) return false;
            if (!await host.CloseActiveBoardAsync()) return false;
            _operation.Token.ThrowIfCancellationRequested();
            if (_window is { } previous)
            {
                previous.EndOperation(restoreDocument: false);
                if (!await previous.CloseAsync()) return false;
                _operationWorkspace = null;
            }
            else if (!await host.CloseActiveDocumentAsync()) return false;
            _operation.Token.ThrowIfCancellationRequested();
            var window = _operationWorkspace ??= new PdfWindow(host);
            window.LoadDocument(file, renderer, () => OpenAsync(), () => ImportToBoardAsync(window.FilePath));
            file = null; renderer = null;
            try { host.Attach(window); }
            catch { window.ForceClose(); await window.Cleanup; throw; }
            _window = window;
            window.Closed += (_, _) => { if (ReferenceEquals(_window, window)) _window = null; };
            window.EndOperation();
            WindowActivation.Show(window);
            window.ReadingProgressChanged += OnReadingProgressChanged;
            window.Closed += (_, _) =>
            {
                window.ReadingProgressChanged -= OnReadingProgressChanged;
                _readingTimer?.Stop();
                if (ReferenceEquals(_pendingWindow, window)) { _pendingWindow = null; _pendingProgress = null; }
                if (ReferenceEquals(_ignoredWindow, window)) _ignoredWindow = null;
            };
            window.ClosingForResume = SaveReadingProgressSafelyAsync;
            await ApplyReadingProgressAsync(window);
            return true;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
        catch (Exception ex) when (reportFailure)
        {
            if (!_disposed && !_operation.IsCancellationRequested) await NoticeAsync("打开 PDF 失败", ex.GetBaseException().Message);
            return false;
        }
        finally
        {
            await FinishOperationAsync(file, renderer);
        }
    }
    private async Task<string> PickAsync()
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker(); picker.FileTypeFilter.Add(".pdf");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle((Window)_window ?? host.Owner));
        var selected = await picker.PickSingleFileAsync(); return selected?.Path;
    }
    private async Task<PdfAnnotationFile> OpenFileAsync(string path)
    {
        string password = null;
        while (!_disposed)
        {
            try { return await PdfAnnotationFile.OpenAsync(path, password, _operation.Token); }
            catch (PdfPasswordRequiredException)
            {
                var input = new PasswordBox { PlaceholderText = "PDF 打开密码", MinWidth = 280, MinHeight = 44 };
                var dialog = new ContentDialog { Title = password is null ? "此 PDF 需要密码" : "密码不正确，请重试", Content = input,
                    PrimaryButtonText = "打开", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Primary, XamlRoot = Root() };
                input.Loaded += (_, _) => input.Focus(FocusState.Programmatic);
                if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary) return null;
                password = input.Password;
            }
        }
        return null;
    }
    private XamlRoot Root() => _operationWorkspace?.DialogRoot ?? (host.Owner?.Content as FrameworkElement)?.XamlRoot
        ?? throw new InvalidOperationException("PDF 窗口尚未就绪，请重试。");

    private Task BeginOperationAsync(string title)
    {
        _operationWorkspace = _window ?? new PdfWindow(host);
        return _operationWorkspace.BeginOperationAsync(title, _operation);
    }
    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        try { return await dialog.ShowAsync().AsTask(_operation.Token); }
        finally { if (_operation.IsCancellationRequested) dialog.Hide(); }
    }
    private void EndOperation()
    {
        var window = _operationWorkspace;
        _operationWorkspace = null;
        if (window is null) return;
        window.EndOperation();
        if (!ReferenceEquals(window, _window)) window.ForceClose();
    }

    private async Task FinishOperationAsync(PdfAnnotationFile file, PdfRasterizer renderer)
    {
        try
        {
            if (renderer is not null) await renderer.DisposeAsync();
        }
        finally
        {
            try { if (file is not null) await Task.Run(file.Dispose); }
            finally
            {
                EndOperation();
                _operation.Dispose(); _operation = null;
                _busy = false;
            }
        }
    }
    private async Task NoticeAsync(string title, string text)
    {
        if (_disposed) return;
        try { await ShowDialogAsync(new ContentDialog { Title = title, Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, CloseButtonText = "关闭", XamlRoot = Root() }); }
        catch (Exception ex) { Core.Diagnostics.FileLog.WriteLogToFile("PDF notice " + text + " " + ex.Message, Core.Diagnostics.LogType.Error); }
    }

    public async Task ImportToBoardAsync(string path = null)
    {
        if (_disposed || _busy) return;
        _busy = true;
        _operation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        PdfAnnotationFile file = null; PdfRasterizer renderer = null;
        string staging = Path.Combine(Path.GetTempPath(), "InkCanvas-Pdf-Import", Guid.NewGuid().ToString("N"));
        try
        {
            path ??= await PickAsync(); if (path is null) return;
            // Save current editable ink first so an import from the open workspace includes it.
            if (_window is not null && Path.GetFullPath(path).Equals(_window.FilePath, StringComparison.OrdinalIgnoreCase)
                && _window.IsDirty && !await _window.SaveAsync()) return;
            await BeginOperationAsync("正在准备 PDF 导入…");
            file = await OpenFileAsync(path); if (file is null) return;
            var range = new TextBox { Text = "1-" + file.Pages.Count, PlaceholderText = "例如 1-5,8,10", MinWidth = 280, MinHeight = 44 };
            var quality = new ComboBox { ItemsSource = new[] { "标准 · 适合课堂书写", "高清 · 适合放大查看" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 44 };
            var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.IndianRed) };
            var panel = new StackPanel { Spacing = 12, Children = { new TextBlock { Text = "PDF 共 " + file.Pages.Count + " 页，请选择导入范围" }, range, quality, error } };
            IReadOnlyList<int> indices = null;
            var dialog = new ContentDialog { Title = "导入 PDF 到新画板页", Content = panel, PrimaryButtonText = "导入", CloseButtonText = "取消", XamlRoot = Root() };
            dialog.PrimaryButtonClick += (_, args) =>
            {
                try { indices = PdfPageRange.Parse(range.Text, file.Pages.Count, file.Pages.Count); }
                catch (FormatException ex) { args.Cancel = true; error.Text = ex.Message; }
            };
            if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary || indices is null) return;
            if (!host.Board.CanAddPages(indices.Count)) throw new IOException("当前画板无法继续增加页面。");
            var token = _operation.Token;
            var window = _operationWorkspace;
            double qualityScale = quality.SelectedIndex == 1 ? 2 : 1.5;
            window.SetOperationProgress("正在准备页面…", 0, indices.Count);
            renderer = await PdfRasterizer.OpenAsync(file, token);
            Directory.CreateDirectory(staging);
            var prepared = new List<(int Index, string Path)>(indices.Count);
            long totalBytes = 0;
            foreach (int index in indices)
            {
                token.ThrowIfCancellationRequested();
                var page = file.Pages[index];
                var spacing = file.GetSpacing(index);
                var expanded = spacing.Expand(page);
                var display = expanded with { Rotation = expanded.Rotation + file.GetDisplayRotation(index) };
                double scale = ImportScale(display.DipWidth, display.DipHeight, qualityScale);
                byte[] png = await RenderImportPageAsync(renderer, index, page, expanded, display, spacing, scale, token);
                if ((totalBytes += png.LongLength) > 256L * 1024 * 1024) throw new IOException("所选页面图像总量超过 256 MB，请分批导入。");
                string output = Path.Combine(staging, index + ".png");
                await File.WriteAllBytesAsync(output, png, token);
                prepared.Add((index, output));
                window.SetOperationProgress($"已准备 {prepared.Count} / {indices.Count} 页", prepared.Count, indices.Count);
            }
            // Release the PDF rendering device before materializing the board assets.
            await renderer.DisposeAsync();
            renderer = null;
            window.SetOperationProgress("正在插入白板…", 0, prepared.Count);
            var pages = new List<(BoardImageAsset Image, IReadOnlyList<InkStroke> Ink)>(prepared.Count);
            string name = Path.GetFileNameWithoutExtension(path);
            foreach (var (index, output) in prepared)
            {
                token.ThrowIfCancellationRequested();
                var expanded = file.GetSpacing(index).Expand(file.Pages[index]);
                var display = expanded with { Rotation = expanded.Rotation + file.GetDisplayRotation(index) };
                var image = new BoardImageAsset
                {
                    Name = $"{name} · 第 {index + 1} 页", Data = await File.ReadAllBytesAsync(output, token),
                    Width = display.DipWidth, Height = display.DipHeight,
                };
                var ink = InkStroke.CloneObjects(InkStroke.InDrawingOrder(file.GetInk(index)));
                if (display != expanded)
                {
                    var transform = expanded.TransformTo(display);
                    foreach (var stroke in ink) stroke.Transform(transform, scaleWidth: false);
                }
                pages.Add((image, ink));
            }
            token.ThrowIfCancellationRequested();
            InsertBoardPages(host, host.Owner, pages);
            EndOperation();
            host.ShowBoard();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!_operation.IsCancellationRequested) await NoticeAsync("PDF 导入失败", ex.GetBaseException().Message); }
        finally
        {
            try { await FinishOperationAsync(file, renderer); }
            finally
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
                catch (IOException) { }
            }
        }
    }
    internal static void InsertBoardPages(IDocumentWorkspaceHost host, Window owner,
        IReadOnlyList<(BoardImageAsset Image, IReadOnlyList<InkStroke> Ink)> pages)
    {
        var imported = new List<(InkController Ink, IReadOnlyList<BoardImageAsset> Images)>();
        try
        {
            double dpi = (owner.Content as FrameworkElement)?.XamlRoot?.RasterizationScale ?? 1;
            var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(owner.AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
            float width = (float)(area.Width / dpi), height = Math.Max(100, (float)(area.Height / dpi) - 120);
            foreach (var (image, ink) in pages)
            {
                var controller = new InkController();
                imported.Add((controller, new[] { image }));
                host.ConfigureController(controller);
                image.LayerOrder = 0;
                for (int layer = 0; layer < ink.Count; layer++) ink[layer].LayerOrder = layer + 1;
                controller.Document.AddRange(ink);
                float fit = Math.Min((width - 32) / image.Width, (height - 32) / image.Height);
                controller.ViewTransform = Matrix3x2.CreateScale(fit) * Matrix3x2.CreateTranslation((width - image.Width * fit) / 2, 16);
            }
            if (!host.Board.InsertPagesAfterCurrent(imported)) throw new IOException("当前画板无法继续增加页面。");
        }
        finally
        {
            foreach (var page in imported)
                if (!host.Board.Pages.Contains(page.Ink)) page.Ink.Dispose();
        }
    }

    internal static double ImportScale(float width, float height, double desired)
        => Math.Min(desired, Math.Min(8192d / Math.Max(width, height), Math.Sqrt(6_000_000 / ((double)width * height))));

    internal static async Task<byte[]> RenderImportPageAsync(PdfRasterizer renderer, int index, PdfPageGeometry source,
        PdfPageGeometry expanded, PdfPageGeometry display, PdfPageSpacing spacing, double scale, CancellationToken token, Rect? region = null)
    {
        var crop = region ?? new Rect(0, 0, display.DipWidth, display.DipHeight);
        var cropRect = new Windows.Foundation.Rect(crop.Left, crop.Top, crop.Width, crop.Height);
        if (source == display) return await renderer.RenderAsync(index, source, cropRect, scale, token);

        var transform = expanded.TransformTo(display);
        var lanes = spacing.Lanes(source);
        var bounds = new Windows.Foundation.Rect(0, 0, source.DipWidth, source.DipHeight);
        if (region.HasValue)
        {
            Matrix3x2.Invert(transform, out var inverse);
            var a = Vector2.Transform(new(crop.Left, crop.Top), inverse);
            var b = Vector2.Transform(new(crop.Right, crop.Bottom), inverse);
            var extent = Rect.Empty;
            foreach (var lane in lanes)
            foreach (var (slice, shift) in lane.ContentSlices(source.DipHeight))
            {
                var visible = new Rect(Math.Max(slice.Left, Math.Min(a.X, b.X)), Math.Max(slice.Top, Math.Min(a.Y, b.Y) - shift),
                    Math.Min(slice.Right, Math.Max(a.X, b.X)), Math.Min(slice.Bottom, Math.Max(a.Y, b.Y) - shift));
                if (visible.Width > 0 && visible.Height > 0) extent = extent.Union(visible);
            }
            bounds = extent.IsEmpty ? default : new(extent.Left, extent.Top, extent.Width, extent.Height);
        }
        using var bitmap = bounds.Width > 0 && bounds.Height > 0
            ? await renderer.RenderBitmapAsync(index, source, bounds, scale, token) : null;
        token.ThrowIfCancellationRequested();
        using var target = new CanvasRenderTarget(renderer.Device, (float)Math.Ceiling(crop.Width * scale), (float)Math.Ceiling(crop.Height * scale), 96);
        using (var draw = target.CreateDrawingSession())
        {
            draw.Clear(Microsoft.UI.Colors.White);
            draw.Transform = transform * Matrix3x2.CreateTranslation(-crop.Left, -crop.Top) * Matrix3x2.CreateScale((float)scale);
            if (bitmap is not null) PdfWindow.DrawSpacingBitmap(draw, bitmap, bounds, source, lanes);
        }
        using var output = new InMemoryRandomAccessStream();
        await target.SaveAsync(output, CanvasBitmapFileFormat.Png).AsTask();
        token.ThrowIfCancellationRequested();
        output.Seek(0);
        using var reader = new DataReader(output);
        uint count = checked((uint)output.Size);
        await reader.LoadAsync(count).AsTask(token);
        var bytes = new byte[count];
        reader.ReadBytes(bytes);
        return bytes;
    }

    public void Dispose()
    {
        if (_disposed) return; _disposed = true;
        _readingTimer?.Stop();
        _lifetime.Cancel();
        EndOperation();
        _window?.ForceClose(); _window = null;
    }
}
