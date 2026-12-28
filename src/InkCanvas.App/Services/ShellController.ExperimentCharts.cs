using InkCanvas.App.Views;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Presentation;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;

namespace InkCanvas.App.Services;

public sealed partial class ShellController
{
    internal bool OpenBoardExperimentChart(BoardWindow board, BoardImageAsset image) =>
        Services.Modules.GetExport<IBoardExperimentChartViewer>() is { } viewer
        && CaptureBoardExperimentChart(board, image) is { } chart && viewer.Open(chart);

    private BoardExperimentChartHandle CaptureBoardExperimentChart(BoardWindow board, BoardImageAsset image)
    {
        if (_disposed || _exiting || _sideBoardTarget || board is not { AvailableForPageControl: true }
            || !ReferenceEquals(_board, board) || image?.ContentType != "image/png") return null;
        var page = board.CurrentController;
        var service = Services.Board;
        if (!ReferenceEquals(page, service.Current) || !service.CurrentImages.Contains(image)) return null;
        if (ExperimentChartMetadata.TryParse(image.Metadata) is not { } snapshot) return null;
        long generation = _boardControlGeneration;
        string lastMetadata = image.Metadata;
        byte[] lastImage = image.Data;
        return new(snapshot, lastMetadata, Update);

        bool Update(byte[] png, string metadata)
        {
            if (_disposed || _exiting || _sideBoardTarget || _boardControlGeneration != generation
                || !ReferenceEquals(_board, board) || !board.AvailableForPageControl || board.BusyForPageControl
                || !ReferenceEquals(Services.Board, service) || !ReferenceEquals(service.Current, page)
                || !ReferenceEquals(board.CurrentController, page) || page.Playback is not null || page.HasActiveInteraction
                || !service.CurrentImages.Contains(image) || image.Metadata != lastMetadata || !ReferenceEquals(image.Data, lastImage)
                || !ValidChartImage(png, metadata)) return false;

            if (image.Metadata == metadata && png.AsSpan().SequenceEqual(image.Data)) return true;
            if (!service.UpdateImage(image, png, metadata)) return false;
            lastImage = image.Data;
            lastMetadata = image.Metadata;
            return true;
        }
    }

    private static bool ValidChartImage(byte[] png, string metadata) =>
        png is { Length: > 8 and <= 2 * 1024 * 1024 }
        && png.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
        && ExperimentChartMetadata.HasChartPrefix(metadata) && metadata.Length <= ExperimentChartMetadata.MaxMetadataLength;

    private sealed partial class CanvasToolsHost
    {
        public BoardExperimentChartHandle CaptureSelectedChart()
        {
            if (shell._board is not { } board || shell._sideBoardTarget || board.CurrentController.Selection.Count != 0
                || board.CurrentController.SelectedElements is not [BoardSelectionElement { Image: { } image }]) return null;
            return shell.CaptureBoardExperimentChart(board, image);
        }

        public Task ShowChartSelectionHintAsync() => shell.NotifyAsync(Loc.T("app.presentation.openBoardChart"),
            Loc.T("app.presentation.selectBoardChart"));

        public bool InsertBoardChart(CanvasToolTarget target, string name, byte[] png, int width, int height, string metadata)
        {
            if (target is not { Kind: "board", CanEdit: true } || !IsCurrent(target) || shell._board is not { } board
                || !board.AvailableForPageControl || board.BusyForPageControl || target.Controller.HasActiveInteraction
                || target.Controller.Playback is not null || !ValidChartImage(png, metadata)) return false;
            var controller = target.Controller;
            var asset = ImageImport.Place(name, png, "image/png", new(width, height), controller.ViewCenter * 2, controller.ViewTransform);
            if (asset is null) return false;
            asset.Metadata = metadata;
            return board.InsertImage(asset);
        }
    }
}
