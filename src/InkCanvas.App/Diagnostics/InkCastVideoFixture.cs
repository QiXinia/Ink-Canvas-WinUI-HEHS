using System.Numerics;
using System.Reflection;
using System.Text.Json;
using InkCanvas.App.Services;
using InkCanvas.App.Views;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Features.Board;
using InkCanvas.Ink;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.App.Diagnostics;

/// <summary>Only runs in --inkcastcheck device mode with an isolated blank board.</summary>
internal sealed class InkCastVideoFixture : IDisposable
{
    internal const string Variable = "INKCANVAS_INKCAST_VIDEO_QA";
    private readonly ShellController _shell;
    private readonly Window _station;
    private readonly BoardWindow _boardWindow;
    private readonly BoardService _board;
    private readonly InkController _page;
    private readonly string _mode;
    private Window _viewer;
    private Image _picture;
    private long _pictureRegistration;
    private bool _painting, _disposed, _stationClosed;
    private int _phase, _displayed;
    private bool _viewerWasClosed, _pictureCleared;

    internal InkCastVideoFixture(ShellController shell, Window station, string mode)
    {
        if (mode is not ("screen" or "project")) throw new InvalidOperationException("Invalid video test mode.");
        _shell = shell;
        _station = station;
        _mode = mode;
        _board = shell.Services.Board;
        _boardWindow = shell.MainBoardWindow;
        _page = _board.Current;
        if (_boardWindow is not { AvailableForPageControl: true, BusyForPageControl: false })
            throw new InvalidOperationException("The isolated whiteboard is not available.");
        if (mode == "project" && (_board.CurrentImages.Count != 0 || _board.CurrentMedia.Count != 0 || _page.Document.Strokes.Count != 0
            || _board.CurrentTextObjects.Count != 0 || _board.CurrentFormulaObjects.Count != 0))
            throw new InvalidOperationException("The video fixture requires the isolated blank board.");

        string command = Loc.T(mode == "project" ? "app.presentation.project" : "app.presentation.screenReceive");
        var selected = Field<List<Button>>(station, "_commands").Single(button => Equals(button.Content, command));
        AutomationProperties.SetAutomationId(selected, "InkCastVideoQaStart");
        AutomationProperties.SetAutomationId(Field<Button>(station, "_allow"), "InkCastVideoQaApprove");
        AutomationProperties.SetAutomationId(Field<Button>(station, "_stop"), "InkCastVideoQaStop");
        foreach (Button button in Field<List<Button>>(station, "_commands"))
            if (!ReferenceEquals(button, selected)) button.Visibility = Visibility.Collapsed;
        station.Closed += MarkStationClosed;

        if (mode == "project")
        {
            Draw(1);
            _page.Document.Changed += RejectMutation;
            _board.ImagesChanged += RejectMutation;
            _board.NativeObjectsChanged += RejectMutation;
            _board.PageChanged += RejectMutation;
            _board.BackgroundChanged += RejectMutation;
            _boardWindow.Closed += CloseStation;
        }
        else _shell.WindowOpened += ObserveViewer;
    }

    internal string Mode => _mode;

    internal string Reply(string request)
    {
        if (request == "video-advance" && _mode == "project" && _phase < 3 && Projecting() && !Paused()) Draw(_phase + 1);
        return JsonSerializer.Serialize(new
        {
            Mode = _mode,
            Phase = _phase,
            DisplayedFrames = _displayed,
            PairingOrActive = Field<CancellationTokenSource>(_station, "_cancel") is not null,
            Projecting = Projecting(),
            Paused = Paused(),
            ViewerOpen = _viewer is not null,
            HasPicture = _picture?.Source is not null,
            ViewerWasClosed = _viewerWasClosed,
            PictureCleared = _pictureCleared,
        });
    }

    private bool Projecting() => _mode == "project" &&
        Field<Button>(_station, "_pauseProjection") is { IsEnabled: true, Visibility: Visibility.Visible };

    private bool Paused() => Projecting() && Equals(Field<Button>(_station, "_pauseProjection").Content, Loc.T("app.presentation.resume"));

    private void ObserveViewer(Window window)
    {
        if (window.GetType().Name != "InkCastPresentationWindow" || !Field<bool>(window, "_screen")) return;
        DetachViewer();
        _viewer = window;
        _viewerWasClosed = _pictureCleared = false;
        _picture = Field<Image>(window, "_image");
        AutomationProperties.SetAutomationId(Field<Button>(window, "_disconnect"), "InkCastVideoQaDisconnect");
        _pictureRegistration = _picture.RegisterPropertyChangedCallback(Image.SourceProperty, (sender, _) =>
        {
            if (((Image)sender).Source is not null) _displayed++;
        });
        _viewer.Closed += OnViewerClosed;
    }

    private void OnViewerClosed(object sender, WindowEventArgs args)
    {
        var picture = _picture;
        DetachViewer();
        _viewerWasClosed = true;
        _station.DispatcherQueue.TryEnqueue(() => _pictureCleared = picture.Source is null);
    }

    private void DetachViewer()
    {
        if (_viewer is null) return;
        _viewer.Closed -= OnViewerClosed;
        _picture.UnregisterPropertyChangedCallback(Image.SourceProperty, _pictureRegistration);
        _viewer = null;
        _picture = null;
    }

    private void Draw(int phase)
    {
        if (!ReferenceEquals(_page, _board.Current)) throw new InvalidOperationException("The synthetic page is no longer current.");
        float width = (float)_boardWindow.PresentationSurface.ActualWidth;
        float height = (float)_boardWindow.PresentationSurface.ActualHeight;
        if (width < 200 || height < 160 || !Matrix3x2.Invert(_page.ViewTransform, out var screenToInk))
            throw new InvalidOperationException("The synthetic whiteboard is not ready.");
        _painting = true;
        try
        {
            _board.Background = BoardBackground.White;
            _page.Document.Clear();
            InkColor color = phase switch
            {
                1 => new(255, 208, 24, 30),
                2 => new(255, 14, 79, 203),
                _ => new(255, 13, 121, 55),
            };
            Vector2[] outline = phase switch
            {
                1 => new Vector2[] { new(.18f, .25f), new(.55f, .25f), new(.55f, .70f), new(.18f, .70f), new(.18f, .25f) },
                2 => [new(.36f, .19f), new(.58f, .72f), new(.15f, .72f), new(.36f, .19f)],
                _ => Enumerable.Range(0, 33).Select(i => new Vector2(.37f + .2f * MathF.Cos(i * MathF.Tau / 32),
                    .47f + .25f * MathF.Sin(i * MathF.Tau / 32))).ToArray(),
            };
            Add(16, outline);
            for (int i = 0; i < phase; i++)
            {
                float y = .35f + .14f * i;
                Add(42, [new(.69f, y), new(.86f, y)]);
            }
            _phase = phase;
            _boardWindow.PresentationSurface.InvalidateMeasure();

            void Add(float strokeWidth, Vector2[] points)
            {
                var stroke = new InkStroke(new() { Color = color, BaseWidth = strokeWidth, TaperKind = TaperKind.None });
                foreach (var point in points)
                {
                    var world = Vector2.Transform(new(point.X * width, point.Y * height), screenToInk);
                    stroke.AddPoint(world.X, world.Y);
                }
                stroke.Complete();
                _page.Document.Add(stroke);
            }
        }
        finally { _painting = false; }
    }

    private void RejectMutation()
    {
        // Cancel the native session before another capture can use a modified test surface.
        if (!_painting && !_disposed && !_stationClosed) _station.Close();
    }

    private void CloseStation(object sender, WindowEventArgs args) => RejectMutation();
    private void MarkStationClosed(object sender, WindowEventArgs args) => _stationClosed = true;

    public void Dispose()
    {
        _disposed = true;
        _page.Document.Changed -= RejectMutation;
        _board.ImagesChanged -= RejectMutation;
        _board.NativeObjectsChanged -= RejectMutation;
        _board.PageChanged -= RejectMutation;
        _board.BackgroundChanged -= RejectMutation;
        _boardWindow.Closed -= CloseStation;
        _station.Closed -= MarkStationClosed;
        _shell.WindowOpened -= ObserveViewer;
        DetachViewer();
    }

    private static T Field<T>(Window window, string name) =>
        (T)window.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window);
}
