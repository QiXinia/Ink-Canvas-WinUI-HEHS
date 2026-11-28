using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Xaml;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace InkCanvas.App.Services;

public sealed partial class ShellController
{
    private async Task UseBoardFormatAsync(bool save)
    {
        if (DocumentActive || Services.Modules.GetExport<IBoardFormatExtension>() is not { } format) return;
        var owner = (Window)_board ?? _bar;
        if (owner is null) return;
        var board = _board is not null ? Services.Board : Services.ScreenImages;
        var current = board.Current;
        bool entireBoard = ReferenceEquals(board, Services.Board);
        try
        {
            if (save)
            {
                var picker = new FileSavePicker { SuggestedFileName = "Ink Canvas " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") };
                picker.FileTypeChoices.Add(format.Label, new List<string> { format.Extension });
                InitializeWithWindow.Initialize(picker, WindowChrome.GetHwnd(owner));
                var file = await picker.PickSaveFileAsync();
                if (file is null || !IsCurrent()) return;
                var indices = entireBoard ? Enumerable.Range(0, board.PageCount) : new[] { board.CurrentIndex };
                var snapshots = indices.Select(index =>
                {
                    var page = board.GetPageInfo(index);
                    return new BoardFormatPage(Guid.NewGuid(), page.Controller.ViewTransform, page.Background, page.Controller.Document.InkLayerCount,
                        page.Controller.Document.Strokes.Select(stroke => stroke.Clone()).ToArray(),
                        page.Images.Select(image => image.Copy(copyData: false)).ToArray());
                }).ToArray();
                await format.WriteAsync(file.Path, snapshots);
                return;
            }

            var open = new FileOpenPicker();
            open.FileTypeFilter.Add(format.Extension);
            InitializeWithWindow.Initialize(open, WindowChrome.GetHwnd(owner));
            var selected = await open.PickSingleFileAsync();
            if (selected is null || !IsCurrent()) return;
            var apply = await Services.PrepareInkOpenAsync(selected.Path, board, entireBoard);
            if (!IsCurrent()) return;
            if (board.HasContent && !await Views.YesOrNoWindow.AskAsync(owner, "打开将替换当前白板或屏幕批注，是否继续？")) return;
            if (IsCurrent()) apply();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (!_disposed) await NotifyAsync(save ? "导出失败" : "打开失败", ex.GetBaseException().Message);
        }

        bool IsCurrent() => !_disposed && !DocumentActive && owner == ((Window)_board ?? _bar) && current == board.Current;
    }
}
