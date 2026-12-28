using InkCanvas.App.Services;
using InkCanvas.Features.Board;

namespace InkCanvas.App.Views;

public sealed partial class BoardWindow
{
    private bool TryOpenExperimentChart(BoardImageAsset image) =>
        _shell is ShellController shell && shell.OpenBoardExperimentChart(this, image);
}
