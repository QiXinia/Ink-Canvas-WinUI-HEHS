using System.Numerics;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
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
            var picker = new FileSavePicker { SuggestedFileName = _path is null ? Loc.T("modules.infinite.export.defaultName") : Path.GetFileNameWithoutExtension(_path) };
            picker.FileTypeChoices.Add(Loc.T("modules.infinite.export.pngFileType"), [".png"]);
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            string path = (await picker.PickSaveFileAsync())?.Path;
            if (path is null || _closed) return;
            if (!await ExportToAsync(path, viewport, area, token))
                Error(Loc.T("modules.infinite.export.failed"), new InvalidOperationException(Loc.T("modules.infinite.export.empty")));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { Error(Loc.T("modules.infinite.export.failed"), ex); }
        finally { SetBusy(false); }
    }

    internal async Task<bool> ExportToAsync(string path, bool viewport, Rect? region, CancellationToken token)
    {
        byte[] bytes = await RenderPngAsync(viewport, region, 4096, token, _preferences.Options.TransparentPng);
        if (bytes is null) return false;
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

    internal async Task<byte[]> RenderAssistantViewportAsync(CancellationToken token)
    {
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        return await RenderPngAsync(viewport: true, region: null, 1280, operation.Token);
    }

    private Task<byte[]> RenderPngAsync(bool viewport, Rect? region, int maximumEdge, CancellationToken token, bool transparent = false)
    {
        token.ThrowIfCancellationRequested();
        Rect area;
        if (viewport)
        {
            if (!TryViewportBounds(out area)) return Task.FromResult<byte[]>(null);
        }
        else area = region ?? ContentBounds();
        if (!Usable(area)) return Task.FromResult<byte[]>(null);
        if (!viewport && region is null) area = area.Inflate(24);
        var size = viewport ? Controller.ViewCenter * 2 : new Vector2(area.Width, area.Height);
        float factor = Math.Min(1.5f, maximumEdge / Math.Max(size.X, size.Y));
        int width = Math.Clamp((int)Math.Ceiling(size.X * factor), 1, maximumEdge);
        int height = Math.Clamp((int)Math.Ceiling(size.Y * factor), 1, maximumEdge);
        var view = viewport
            ? Controller.ViewTransform * Matrix3x2.CreateScale(factor)
            : Matrix3x2.CreateTranslation(-area.Left, -area.Top) * Matrix3x2.CreateScale(factor);
        var paper = _paper;
        var pattern = _patternColor;
        return BoardPreview.RenderRegionAsync(_board, area, width, height, view,
            transparent ? Microsoft.UI.Colors.Transparent : _surface.ClearColor, transparent ? null : draw =>
        {
            draw.Transform = view;
            try { DrawPaperPattern(draw, area, ViewScale(view), paper, pattern); }
            finally { draw.Transform = Matrix3x2.Identity; }
        }, token);
    }
}
