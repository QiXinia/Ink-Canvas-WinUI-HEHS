using InkCanvas.Core.Ink;
using InkCanvas.Core.Settings;
using InkCanvas.Features.Board;
using InkCanvas.Ink;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace InkCanvas.Host.Contracts;

/// <summary>A trusted native document module owns its pages and persistence.</summary>
public interface IDocumentWorkspace
{
    Window Window { get; }
    InkController Controller { get; }
    GestureSettings Gestures { get; }
    bool SupportsViewRotation { get; }
    bool CanEdit => true;
    event Action ControllerChanged;
    event Action InputBegan;
    void ApplySettings();
    void ClearCanvas(bool inkOnly) { if (inkOnly) Controller.ClearHandwriting(); else Controller.Clear(); }
    Task<bool> SaveAsync(bool saveAs = false);
    Task<bool> CloseAsync();
}

public interface IDocumentWorkspaceHost
{
    IAiDocumentBridge DocumentAi => null;
    Window Owner { get; }
    bool IsBoardOpen => false;
    AppSettings Settings { get; }
    string DataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "InkCanvas");
    Rect ToolbarScreenBounds { get; }
    BoardService Board { get; }
    void ConfigureWindow(Window window, int width = 1120, int height = 820);
    void ConfigureWindow(Window window, int width, int height, bool topmost) => ConfigureWindow(window, width, height);
    void ConfigureController(InkController controller);
    Task<BoardImageAsset> PickImageAsync(Window owner, Vector2 viewport, Matrix3x2 view, CancellationToken token) => Task.FromResult<BoardImageAsset>(null);
    Task<bool> CloseActiveDocumentAsync() => Task.FromResult(true);
    Task<bool> CloseActiveBoardAsync() => Task.FromResult(true);
    void SavePreferences() { }
    void ShowDocumentNotice(string title, string message) { }
    void OfferResume(string title, string description, Func<Task> resume, Func<Task> dismiss) { }
    void Attach(IDocumentWorkspace workspace);
    void Detach(IDocumentWorkspace workspace);
    void ShowBoard();
}

public interface IDocumentToolbar
{
    FlyoutBase CreateToolbarOptions(FrameworkElement anchor);
}

public interface IPdfWorkspaceService
{
    Task OpenAsync(string path = null);
    Task ImportToBoardAsync(string path = null);
}

public interface IPdfFileService
{
    bool SupportsClassification => false;
    Task<BoardArchiveMetadata> ReadClassificationAsync(string path, CancellationToken token) => Task.FromResult<BoardArchiveMetadata>(null);
    Task WriteClassificationAsync(string path, string level, string subject, long length, DateTime modified, CancellationToken token)
        => Task.FromException(new NotSupportedException("当前 PDF 模块不支持学科分类。"));
    Task<bool> OpenAsync(string path);
    Task<(int PageCount, byte[] Png)> PreviewAsync(string path, int page, CancellationToken token);
    Task ExportAsync(BoardService board, string path, bool entireBoard, CancellationToken token = default);
}

public interface IPdfResumeService
{
    Task InitializeResumeAsync(bool allowRestore);
    Task FlushResumeAsync();
}
