using InkCanvas.Core.Presentation;

namespace InkCanvas.Host.Contracts;

/// <summary>The opened image's local metadata and its scoped, undoable replacement command.</summary>
public sealed record BoardExperimentChartHandle(ExperimentChartMetadata Chart, string Metadata, Func<byte[], string, bool> Update);

public interface IBoardExperimentChartViewer
{
    bool Open(BoardExperimentChartHandle chart);
}

public interface IInkCastBoardChartHost
{
    BoardExperimentChartHandle CaptureSelectedChart();
    Task ShowChartSelectionHintAsync();
    bool InsertBoardChart(CanvasToolTarget target, string name, byte[] png, int width, int height, string metadata);
}
