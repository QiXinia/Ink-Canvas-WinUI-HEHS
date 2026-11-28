using System.Numerics;
using InkCanvas.Core.Ink;
using InkCanvas.Features.Board;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace InkCanvas.Modules.InfiniteBoard;

internal sealed partial class InfiniteBoardWindow
{
    private Rect ContentBounds()
    {
        var bounds = Controller.Document.Bounds;
        foreach (var element in _board.GetSelectionElements())
            if (element.IsPresent && Usable(element.Bounds)) bounds = bounds.Union(element.Bounds);
        return bounds;
    }

    private async Task ExportPngAsync(bool viewport = false, Rect? area = null)
    {
        if (!CanChangeCanvas) return;
        var token = _lifetime.Token;
        SetBusy(true);
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = _path is null ? "无边画布" : Path.GetFileNameWithoutExtension(_path) };
            picker.FileTypeChoices.Add("PNG 图像", [".png"]);
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            string path = (await picker.PickSaveFileAsync())?.Path;
            if (path is null || _closed) return;
            if (!await ExportToAsync(path, viewport, area, token))
                Error("无法导出图像", new InvalidOperationException("当前画布没有可导出的内容。"));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { Error("无法导出图像", ex); }
        finally { SetBusy(false); }
    }

    internal async Task<bool> ExportToAsync(string path, bool viewport, Rect? region, CancellationToken token)
    {
        Rect area = region ?? ContentBounds();
        if (viewport && !TryViewportBounds(out area)) return false;
        if (!Usable(area)) return false;
        if (!viewport && region is null) area = area.Inflate(24);
        var size = viewport ? Controller.ViewCenter * 2 : new Vector2(area.Width, area.Height);
        float factor = Math.Min(1.5f, 4096 / Math.Max(size.X, size.Y));
        int width = Math.Clamp((int)Math.Ceiling(size.X * factor), 1, 4096);
        int height = Math.Clamp((int)Math.Ceiling(size.Y * factor), 1, 4096);
        var view = viewport
            ? Controller.ViewTransform * Matrix3x2.CreateScale(factor)
            : Matrix3x2.CreateTranslation(-area.Left, -area.Top) * Matrix3x2.CreateScale(factor);
        byte[] bytes = await BoardPreview.RenderRegionAsync(_board, area, width, height, view, _surface.ClearColor, draw =>
        {
            draw.Transform = view;
            try { DrawPaperPattern(draw, area, ViewScale(view)); }
            finally { draw.Transform = Matrix3x2.Identity; }
        }, token);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, token);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
        return true;
    }
}
