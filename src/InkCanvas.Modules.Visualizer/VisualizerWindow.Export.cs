using System.Numerics;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Input;
using InkCanvas.Core.Localization;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using System.Runtime.InteropServices.WindowsRuntime;
using WinRT.Interop;

namespace InkCanvas.Modules.Visualizer;

internal sealed partial class VisualizerWindow
{
    internal void UseNativeFrame()
    {
        _chromeFrame = WindowFrame.Attach(this, _root);
        _chromeFrame.Header.MinHeight = 40;
        _chromeFrame.ShowTitleBar(true);
        _chromeFrame.UseMica();
    }

    private void ReturnToBoard()
    {
        if (!_openedFromBoard || _closed || _busy) return;
        Close();
        _host.ShowBoard();
    }

    private async Task<ScanImage> DecodeAsync(IRandomAccessStream stream, CancellationToken token)
    {
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(token);
        uint maximum = Math.Max(decoder.PixelWidth, decoder.PixelHeight);
        if (maximum == 0 || maximum > 30000) throw new InvalidDataException(Loc.T("modules.other.visualizer.export.resolutionUnsupported"));
        double ratio = Math.Min(1, 2800d / maximum);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
            new BitmapTransform
            {
                ScaledWidth = Math.Max(2, (uint)(decoder.PixelWidth * ratio)),
                ScaledHeight = Math.Max(2, (uint)(decoder.PixelHeight * ratio)),
                InterpolationMode = BitmapInterpolationMode.Fant
            }, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask(token);
        return ReadBitmap(bitmap);
    }

    private static ScanImage Resize(ScanImage source, int maximum)
    {
        double scale = Math.Min(1, maximum / (double)Math.Max(source.Width, source.Height));
        int width = Math.Max(2, (int)Math.Round(source.Width * scale));
        int height = Math.Max(2, (int)Math.Round(source.Height * scale));
        if (width == source.Width && height == source.Height) return source;
        var result = new ScanImage(width, height, new byte[width * height * 4]);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int sourceX = Math.Min(source.Width - 1, x * source.Width / width);
            int sourceY = Math.Min(source.Height - 1, y * source.Height / height);
            System.Buffer.BlockCopy(source.Pixels, (sourceY * source.Width + sourceX) * 4,
                result.Pixels, (y * width + x) * 4, 4);
        }
        return result;
    }

    private static async Task<SoftwareBitmapSource> ToBitmapSourceAsync(ScanImage image, CancellationToken token)
    {
        using var software = SoftwareBitmap.CreateCopyFromBuffer(image.Pixels.AsBuffer(),
            BitmapPixelFormat.Bgra8, image.Width, image.Height, BitmapAlphaMode.Ignore);
        using var premultiplied = SoftwareBitmap.Convert(software, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var source = new SoftwareBitmapSource();
        await source.SetBitmapAsync(premultiplied).AsTask(token);
        return source;
    }

    private async Task<ScanImage> RenderLookAsync(ScanImage source, ScanLook look, CancellationToken token)
    {
        if (look == ScanLook.Original) return source;
        var bounds = PaperScan.FullImage;
        return await Task.Run(() => PaperScan.Render(source, bounds, look, 2800, token), token);
    }

    private async Task ApplyLookAsync(ScanLook look)
    {
        if (Active is null) return;
        var item = Active;
        ScanImage source = item.Original;
        if (ReferenceEquals(item, _live))
        {
            source = _frozen;
            if (source is null && _capture is not null) source = await CapturePreviewFrameAsync(_lifetime.Token);
            if (source is null) { Toast(Loc.T("modules.other.visualizer.export.freezeFirst")); return; }
            item.Original = source;
        }
        if (source is null) return;
        item.Look = look;
        item.Rendered = await RenderLookAsync(source, look, _lifetime.Token);
        item.Bitmap = await ToBitmapSourceAsync(item.Rendered, _lifetime.Token);
        item.Id = Guid.NewGuid();
        foreach (var pane in _panes.Where(pane => ReferenceEquals(pane.Item, item))) pane.Fit(reset: true);
        Toast(Loc.T("modules.other.visualizer.export.lookApplied"));
        Refresh();
    }

    private async Task StartCorrection()
    {
        if (_correction is not null || Active?.Original is null && _capture is null) return;
        var item = Active;
        bool temporary = ReferenceEquals(item, _live);
        if (temporary)
        {
            var image = _frozen ?? await CapturePreviewFrameAsync(_lifetime.Token);
            item = await AddPhotoAsync(image, null, _lifetime.Token, _live.Ink.Document.Strokes.ToArray());
            int slot = Array.FindIndex(_panes, pane => ReferenceEquals(pane.Item, _live));
            AssignItem(slot >= 0 ? slot : _selected, item);
        }
        _correction = new(item, temporary);
        item.Corners ??= PaperScan.Detect(item.Original);
        item.Ink.Tool = InkTool.Pan;
        Refresh();
        RefreshCorrectionCorners();
        Toast(Loc.T("modules.other.visualizer.export.cornerHint"));
    }

    private async Task ApplyCorrectionAsync()
    {
        if (_correction is null || _correctionApplying) return;
        _correctionApplying = true;
        try
        {
            var session = _correction;
            var item = session.Item;
            if (!PaperScan.IsValid(item.Corners)) throw new InvalidOperationException(Loc.T("modules.other.visualizer.export.cornerInvalid"));
            var source = item.Original;
            var corners = (Vector2[])item.Corners.Clone();
            var output = await Task.Run(() => PaperScan.Render(source, corners, item.Look, 2400, _lifetime.Token), _lifetime.Token);
            var projection = ScanProjection.FromCorners(corners);
            var sourceScale = new Vector2(source.Width - 1, source.Height - 1);
            var outputScale = new Vector2(output.Width - 1, output.Height - 1);
            var ink = ReprojectInk(item.Ink.Document.Strokes,
                point => projection.FromSource(point / sourceScale) * outputScale);
            ReplaceInk(item.Ink, ink);
            item.Original = output;
            item.Rendered = output;
            item.Bitmap = await ToBitmapSourceAsync(output, _lifetime.Token);
            item.Thumbnail = await ToBitmapSourceAsync(Resize(output, 180), _lifetime.Token);
            item.Corrected = output;
            item.Corners = PaperScan.FullImage;
            item.Projection = null;
            item.Id = Guid.NewGuid();
            _correction = null;
            foreach (var pane in _panes.Where(pane => ReferenceEquals(pane.Item, item))) pane.Fit(reset: true);
            AppendThumbnailRefresh(item);
            foreach (var pane in _panes) pane.Present();
            Toast(Loc.T("modules.other.visualizer.export.corrected"));
        }
        finally
        {
            _correctionApplying = false;
            Refresh();
        }
    }

    private void CancelCorrection()
    {
        if (_correction is not { } correction) return;
        _correction = null;
        if (correction.Temporary)
        {
            _gallery.Remove(correction.Item);
            foreach (var pane in _panes)
                if (ReferenceEquals(pane.Item, correction.Item)) pane.Item = _live;
            NotifyControllerChanged();
            correction.Item.Dispose();
        }
        Refresh();
        Toast(Loc.T("modules.other.visualizer.export.correctionCanceled"));
    }

    private void Rotate(FrameItem item, int direction)
    {
        if (item is null) return;
        item.Turns = (item.Turns + direction + 4) % 4;
        item.Id = Guid.NewGuid();
        foreach (var pane in _panes.Where(pane => ReferenceEquals(pane.Item, item))) pane.Fit(reset: true);
        RefreshCorrectionCorners();
        Toast(Loc.T("modules.other.visualizer.export.rotated"));
    }

    private void Flip(FrameItem item, bool vertical)
    {
        if (item is null) return;
        if (vertical) item.FlipY = !item.FlipY;
        else item.FlipX = !item.FlipX;
        item.Id = Guid.NewGuid();
        foreach (var pane in _panes.Where(pane => ReferenceEquals(pane.Item, item))) pane.Fit(reset: true);
        RefreshCorrectionCorners();
    }

    private async Task<ScanImage> EnsureStaticLiveAsync(FrameItem item)
    {
        if (!ReferenceEquals(item, _live) || item.Rendered is not null) return item.Rendered;
        if (_capture is null) return null;
        var frame = await CapturePreviewFrameAsync(_lifetime.Token);
        var photo = await AddPhotoAsync(frame, null, _lifetime.Token, item.Ink.Document.Strokes.ToArray());
        int slot = Array.FindIndex(_panes.Take(_count).ToArray(), pane => ReferenceEquals(pane.Item, item));
        if (slot >= 0)
        {
            _panes[slot].Item = photo;
            NotifyControllerChanged();
            _panes[slot].Present();
        }
        return photo.Rendered;
    }

    private async Task<ScanImage> BuildComparisonAsync(CancellationToken token)
    {
        var images = new List<(FrameItem Item, ScanImage Image)>();
        foreach (var pane in _panes.Take(_count))
        {
            if (pane.Item is not { } item) continue;
            var image = item.Rendered;
            if (image is null && ReferenceEquals(item, _live) && _capture is not null)
            {
                var frame = await CapturePreviewFrameAsync(token);
                item.Original = frame;
                image = item.Rendered = frame;
                item.Bitmap = await ToBitmapSourceAsync(frame, token);
            }
            if (image is null) continue;
            images.Add((item, RenderAnnotated(item, image, token)));
        }
        if (images.Count < 2) throw new InvalidOperationException(Loc.T("modules.other.visualizer.export.needTwoFrames"));
        const int width = 1920, height = 1080, gap = 8;
        var result = new ScanImage(width, height, new byte[checked(width * height * 4)]);
        Array.Fill<byte>(result.Pixels, 22);
        int columns = _count == 2 ? 2 : 2;
        int rows = _count == 2 ? 1 : 2;
        int cellWidth = (width - gap * (columns + 1)) / columns;
        int cellHeight = (height - gap * (rows + 1)) / rows;
        for (int index = 0; index < images.Count && index < _count; index++)
        {
            int x = gap + index % columns * (cellWidth + gap);
            int y = gap + index / columns * (cellHeight + gap);
            BlitFit(result, images[index].Image, x, y, cellWidth, cellHeight, 12);
        }
        return result;
    }

    private async Task SaveAsync()
    {
        if (Active is null) return;
        var image = Active.Rendered ?? await EnsureStaticLiveAsync(Active);
        if (image is null) { Toast(Loc.T("modules.other.visualizer.export.freezeFirst")); return; }
        var picker = new FileSavePicker { SuggestedFileName = Active.Name };
        picker.FileTypeChoices.Add(Loc.T("modules.other.visualizer.export.pngType"), new List<string> { ".png" });
        picker.FileTypeChoices.Add(Loc.T("modules.other.visualizer.export.pdfType"), new List<string> { ".pdf" });
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var file = await picker.PickSaveFileAsync();
        if (file is null || _closed) return;
        var rendered = RenderAnnotated(Active, image, _lifetime.Token);
        if (Path.GetExtension(file.Name).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            await WritePdfAsync(file, [rendered], _lifetime.Token);
        else
            await WritePngAsync(file, rendered, _lifetime.Token);
        Toast(Loc.T("modules.other.visualizer.export.saved", file.Name));
    }

    private async Task SaveComparisonAsync()
    {
        ScanImage image;
        try { image = await BuildComparisonAsync(_lifetime.Token); }
        catch (InvalidOperationException error) { Toast(error.Message); return; }
        var picker = new FileSavePicker { SuggestedFileName = Loc.T("modules.other.visualizer.export.comparisonName") };
        picker.FileTypeChoices.Add(Loc.T("modules.other.visualizer.export.pngType"), new List<string> { ".png" });
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var file = await picker.PickSaveFileAsync();
        if (file is null) return;
        await WritePngAsync(file, image, _lifetime.Token);
        Toast(Loc.T("modules.other.visualizer.export.comparisonSaved"));
    }

    private async Task<bool> InsertAsync()
    {
        if (Active is null) return false;
        var target = _host.Board.Current;
        if (target.HasActiveInteraction || target.Playback is not null)
        { Toast(Loc.T("modules.other.visualizer.export.boardBusy")); return false; }
        var output = _count > 1
            ? await BuildComparisonAsync(_lifetime.Token)
            : RenderAnnotated(Active, Active.Rendered ?? await EnsureStaticLiveAsync(Active), _lifetime.Token);
        if (output is null) { Toast(Loc.T("modules.other.visualizer.export.noStillImage")); return false; }
        if (!ReferenceEquals(target, _host.Board.Current) || target.HasActiveInteraction || target.Playback is not null)
        { Toast(Loc.T("modules.other.visualizer.export.boardChanged")); return false; }
        if (!Matrix3x2.Invert(target.ViewTransform, out var inverse))
        { Toast(Loc.T("modules.other.visualizer.export.boardUnavailable")); return false; }
        var center = Vector2.Transform(target.ViewCenter, inverse);
        float width = Math.Min(640, output.Width), height = width * output.Height / output.Width;
        if (height > 660) { width *= 660 / height; height = 660; }
        var encoded = await EncodeAsync(output, _lifetime.Token);
        if (!_host.Board.AddImage(new BoardImageAsset
        {
            Data = encoded, Name = _count > 1 ? Loc.T("modules.other.visualizer.export.comparisonFile") : Loc.T("modules.other.visualizer.export.imageFile"),
            ContentType = "image/png", Width = width, Height = height,
            Left = center.X - width / 2, Top = center.Y - height / 2
        }))
        { Toast(Loc.T("modules.other.visualizer.export.boardRejected")); return false; }
        _host.ShowBoard();
        Toast(Loc.T("modules.other.visualizer.export.inserted"));
        return true;
    }

    private async Task ExportGalleryPdfAsync()
    {
        var pages = new List<ScanImage>();
        foreach (var item in _gallery)
        {
            var image = item.Rendered;
            if (image is null) continue;
            pages.Add(RenderAnnotated(item, image, _lifetime.Token));
        }
        if (pages.Count == 0) { Toast(Loc.T("modules.other.visualizer.export.galleryEmpty")); return; }
        var picker = new FileSavePicker { SuggestedFileName = Loc.T("modules.other.visualizer.export.galleryPdfName") };
        picker.FileTypeChoices.Add(Loc.T("modules.other.visualizer.export.pdfType"), new List<string> { ".pdf" });
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var file = await picker.PickSaveFileAsync();
        if (file is null) return;
        await WritePdfAsync(file, pages, _lifetime.Token);
        Toast(Loc.T("modules.other.visualizer.export.pdfExported", pages.Count));
    }

internal object AssistantScanState()
    {
        var item = Active;
        return new { open = !_closed, busy = _busy, cameraPreview = _capture is not null,
            corrected = item?.Corrected is not null, scanId = item?.Id,
            width = item?.Rendered?.Width, height = item?.Rendered?.Height, layout = _count };
    }

    internal async Task<AssistantToolResult> RunAssistantScanAsync(string action, Guid? scanId, string option, CancellationToken token)
    {
        if (_closed || _busy || Interacting || _correction is not null
            || Active is null && action != "open_image")
            throw new InvalidOperationException(Loc.T("modules.other.visualizer.export.noActiveFrame"));
        if (scanId is { } id && Active?.Id != id)
            throw new InvalidOperationException(Loc.T("modules.other.visualizer.export.scanChanged"));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        _busy = true;
        Refresh();
        bool inserted = false;
        byte[] preview = null;
        try
        {
            switch (action)
            {
                case "open_image":
                    var file = await StorageFile.GetFileFromPathAsync(option).AsTask(linked.Token);
                    ChooseItem(await ImportAsync(file, linked.Token));
                    break;
                case "preview":
                    var image = Active.Rendered ?? await EnsureStaticLiveAsync(Active);
                    if (image is null) throw new InvalidOperationException(Loc.T("modules.other.visualizer.export.stillRequired"));
                    preview = await EncodeAsync(RenderAnnotated(Active, image, linked.Token), linked.Token);
                    break;
                case "correct":
                    if (option is not null)
                        await ApplyLookAsync(option switch
                        {
                            "original" => ScanLook.Original,
                            "color" => ScanLook.Color,
                            "mono" => ScanLook.Monochrome,
                            _ => throw new ArgumentException(Loc.T("modules.other.visualizer.export.invalidStyle"))
                        });
                    await StartCorrection();
                    await ApplyCorrectionAsync();
                    break;
                case "insert":
                    inserted = await InsertAsync();
                    break;
                default:
                    throw new ArgumentException(Loc.T("modules.other.visualizer.assistant.invalidAction"));
            }
        }
        finally
        {
            _busy = false;
            Refresh();
        }
        return new(System.Text.Json.JsonSerializer.Serialize(new { scan = AssistantScanState(), inserted }), preview);
    }


    private async Task WritePngAsync(StorageFile file, ScanImage image, CancellationToken token)
    {
        using var stream = await EncodeStreamAsync(image, token);
        using var output = await file.OpenAsync(FileAccessMode.ReadWrite);
        output.Size = 0;
        await RandomAccessStream.CopyAndCloseAsync(stream.GetInputStreamAt(0), output.GetOutputStreamAt(0));
    }

    private async Task WritePdfAsync(StorageFile file, IReadOnlyList<ScanImage> pages, CancellationToken token)
    {
        using var output = new MemoryStream();
        using (var document = new PdfDocument())
        {
            foreach (var image in pages)
            {
                token.ThrowIfCancellationRequested();
                using var png = await EncodeStreamAsync(image, token);
                var bytes = new byte[checked((int)png.Size)];
                using (var reader = new DataReader(png.GetInputStreamAt(0)))
                {
                    await reader.LoadAsync((uint)bytes.Length).AsTask(token);
                    reader.ReadBytes(bytes);
                }
                using var data = new MemoryStream(bytes, writable: false);
                using var bitmap = XImage.FromStream(data);
                var page = document.AddPage();
                page.Width = XUnit.FromPoint(image.Width * .75);
                page.Height = XUnit.FromPoint(image.Height * .75);
                using var graphics = XGraphics.FromPdfPage(page);
                graphics.DrawImage(bitmap, 0, 0, page.Width.Point, page.Height.Point);
            }
            document.Save(output, false);
        }
        using var target = await file.OpenAsync(FileAccessMode.ReadWrite);
        target.Size = 0;
        using var writer = new DataWriter(target.GetOutputStreamAt(0));
        writer.WriteBytes(output.ToArray());
        await writer.StoreAsync().AsTask(token);
        await writer.FlushAsync().AsTask(token);
    }

    private static async Task<InMemoryRandomAccessStream> EncodeStreamAsync(ScanImage image, CancellationToken token)
    {
        var stream = new InMemoryRandomAccessStream();
        try
        {
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream).AsTask(token);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
                (uint)image.Width, (uint)image.Height, 96, 96, image.Pixels);
            await encoder.FlushAsync().AsTask(token);
            stream.Seek(0);
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    private async Task<byte[]> EncodeAsync(ScanImage image, CancellationToken token)
    {
        using var stream = await EncodeStreamAsync(image, token);
        var result = new byte[checked((int)stream.Size)];
        using var reader = new DataReader(stream.GetInputStreamAt(0));
        await reader.LoadAsync((uint)result.Length).AsTask(token);
        reader.ReadBytes(result);
        return result;
    }
}

