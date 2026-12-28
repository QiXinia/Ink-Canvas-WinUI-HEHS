using InkCanvas.Core.Ink;
using InkCanvas.Ink;
using Microsoft.UI.Xaml;

namespace InkCanvas.Host.Contracts;

public sealed record CanvasToolTarget(InkController Controller, string Kind, bool CanEdit);

public interface ICanvasToolsHost
{
    IAiDocumentBridge DocumentAi => null;
    string DataDirectory => null;
    string ArchiveDirectory => InkCanvas.Core.Settings.ArchivePolicy.DefaultDirectory;
    CanvasToolTarget CaptureTarget();
    bool IsCurrent(CanvasToolTarget target);
    void ConfigureWindow(Window window, int width = 1180, int height = 880);
    void ConfigureNormalWindow(Window window, int width = 1180, int height = 880)
    {
        ConfigureWindow(window, width, height);
        if (window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter) presenter.IsAlwaysOnTop = false;
    }
    void OpenSettingsPage(string category) { }
    void EnsureVisible(CanvasToolTarget target);
    bool CommitShape(CanvasToolTarget target, IReadOnlyList<InkStroke> strokes, IReadOnlyList<InkStroke> replaced = null);
    event Action TargetChanged;
}

/// <summary>A one-based position on the main whiteboard. No document or content is exposed.</summary>
public sealed record BoardPageStatus(int Index, int Count, bool Busy);

/// <summary>
/// Optional capability. Capture and call on the UI thread. A step of zero reads
/// the position. A null handle or result means a new pairing is required.
/// </summary>
public interface IBoardPageControlHost
{
    Func<int, BoardPageStatus> CaptureBoardNavigation();
}

public interface IInkCastPresentationHost
{
    ICloudPresentationService CloudPresentations => null;
    Func<FrameworkElement> CapturePresentationBoard() => null;
    bool InsertPresentationImage(CanvasToolTarget target, string name, byte[] png, int width, int height);
    Task OpenPresentationPdfAsync(string path);
    Task ImportPresentationPdfAsync(string path);
}

public interface IAnalyticGeometryService
{
    void Open();
}
