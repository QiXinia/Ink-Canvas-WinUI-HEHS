using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Authentication;
using System.Security.Cryptography;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace InkCanvas.Modules.InkCast;

public sealed class InkCastModule : IApplicationModule, IBoardExperimentChartViewer
{
    private InkCastWindow _window;
    private ExperimentPresentationWindow _boardChart;
    private ICanvasToolsHost _host;
    private readonly InkCastTransportRegistry _transports = new();

    public void Start(IModuleContext context)
    {
        var host = context.GetService<ICanvasToolsHost>();
        _host = host;
        context.Export<IInkCastTransportRegistry>(_transports);
        if (host is IInkCastBoardChartHost charts)
        {
            context.Export<IBoardExperimentChartViewer>(this);
            context.RegisterCommand(new("open-chart", Loc.T("app.presentation.openBoardChart"), Loc.T("app.presentation.selectBoardChart"),
                Glyphs.Info, CommandPlacement.Extension, ShowOnDesktop: false), () =>
            {
                if (charts.CaptureSelectedChart() is not { } chart) return charts.ShowChartSelectionHintAsync();
                ((IBoardExperimentChartViewer)this).Open(chart);
                return Task.CompletedTask;
            });
        }
        context.RegisterCommand(new("open", Loc.T("app.inkCast.title"), Loc.T("app.inkCast.notice"), "\uE8CE",
            CommandPlacement.Insert, ShowOnDesktop: false), () =>
        {
            if (_window is null)
            {
                _window = new InkCastWindow(host, _transports, () => ResolveCloudPresentations(context));
                _window.Closed += (_, _) => _window = null;
            }
            _window.Activate();
            return Task.CompletedTask;
        });
    }

    internal static ICloudPresentationService ResolveCloudPresentations(IModuleContext context)
    {
        if (!context.Dependencies.Any(dependency => dependency is
            { Id: "inkcanvas.cloud-sync", Optional: true, Capability: "presentation.cloud.v1", Available: true }))
            return null;
        try { return context.GetService<ICloudPresentationService>(); }
        catch (InvalidOperationException) { return null; }
    }

    bool IBoardExperimentChartViewer.Open(BoardExperimentChartHandle chart)
    {
        if (_host is null || chart?.Chart is null) return false;
        _boardChart?.Close();
        var window = new ExperimentPresentationWindow(_host, disconnect: null, boardChart: chart);
        _boardChart = window;
        window.Closed += (_, _) => { if (ReferenceEquals(_boardChart, window)) _boardChart = null; };
        window.Activate();
        return true;
    }

    public void Stop()
    {
        _host = null;
        _boardChart?.Close();
        _window?.RevokeSharing();
    }
}

internal sealed partial class InkCastWindow : Window
{
    private readonly ICanvasToolsHost _host;
    private readonly Func<ICloudPresentationService> _resolveCloudPresentations;
    private readonly TextBlock _status = Label("");
    private readonly Button _insert;
    private readonly List<Button> _commands = [];
    private readonly StackPanel _main = new() { Spacing = 12 };
    private readonly Viewbox _preview = new() { Height = 160, Visibility = Visibility.Collapsed };
    private readonly ScrollViewer _body = new();
    private readonly CancellationTokenSource _authorizationLifetime = new();
    private InkSurface _ink;
    private InkAction _pending;
    private CanvasToolTarget _target;
    private int _layer;
    private bool _closed;
    private bool _sharingRevoked;
    private Action _clearRemotePresentation;

    internal InkCastWindow(ICanvasToolsHost host, InkCastTransportRegistry transports, Func<ICloudPresentationService> resolveCloudPresentations)
    {
        _host = host;
        _transports = transports;
        _resolveCloudPresentations = resolveCloudPresentations;
        Title = Loc.T("app.inkCast.title");
        var files = new WrapPanel();
        files.Children.Add(Command(Loc.T("dialogs.common.import") + " · .inkaction.json", ImportAsync));
        files.Children.Add(Command(Loc.T("app.inkCast.export"), ExportAsync));
        _insert = Command(Loc.T("app.construction.insertBoard"), InsertAsync);
        _insert.Visibility = Visibility.Collapsed;
        _main.Children.Add(Label(Loc.T("app.inkCast.file"), 19));
        _main.Children.Add(Label(Loc.T("app.inkCast.notice")));
        _main.Children.Add(files);
        _main.Children.Add(_status);
        _main.Children.Add(_preview);
        _main.Children.Add(_insert);
        BuildPairingControls();
        _body.Content = new StackPanel { Padding = new Thickness(20), Children = { _main, _pairing } };
        Content = _body;
        host.ConfigureNormalWindow(this, 610, 690);
        WindowFrame.Attach(this, _body).UseMica();
        Closed += (_, _) =>
        {
            _closed = true;
            _authorizationLifetime.Cancel();
            _authorizationLifetime.Dispose();
            StopPairing();
            _pending = null;
            _ink?.Dispose();
            _transports.Changed -= RefreshTransportOptions;
        };
    }

    private static TextBlock Label(string text, double size = 14) =>
        new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };

    internal void RevokeSharing()
    {
        _sharingRevoked = true;
        StopPairing();
        try { _clearRemotePresentation?.Invoke(); }
        finally { Close(); }
    }

    private Button Command(string label, Func<Task> run)
    {
        var button = new Button { Content = label, MinHeight = 42 };
        button.Click += async (_, _) =>
        {
            if (_closed || _sharingRevoked) return;
            foreach (var child in _commands) child.IsEnabled = false;
            try { await run(); }
            catch (System.Net.Http.HttpRequestException) { if (!_closed) _status.Text = Loc.T("app.inkCast.failed"); }
            catch (OperationCanceledException) { if (!_closed) _status.Text = Loc.T("app.inkCast.expired"); }
            catch (InvalidDataException) { if (!_closed) _status.Text = Loc.T("app.inkCast.invalid"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or System.Runtime.InteropServices.COMException or AuthenticationException
                                       or SocketException or CryptographicException or ArgumentException)
            { if (!_closed) _status.Text = Loc.T("app.inkCast.failed"); }
            finally
            {
                if (!_closed) foreach (var child in _commands) child.IsEnabled = true;
            }
        };
        _commands.Add(button);
        return button;
    }

    private void ClearPreview()
    {
        _pending = null;
        _preview.Visibility = _insert.Visibility = Visibility.Collapsed;
        _ink?.Controller.Document.Clear();
        _status.Text = "";
    }

    private void Stage(InkAction incoming)
    {
        _pending = incoming;
        _target = _host.CaptureTarget();
        _layer = _target.Controller.ActiveInkLayer;
        _status.Text = Summary(incoming);
        if (_ink is null)
        {
            _ink = new InkSurface { Width = 420, Height = 160, Controller = new InkController(), IsHitTestVisible = false };
            _preview.Child = _ink;
        }
        _ink.Controller.Document.Clear();
        _ink.Controller.Document.AddRange(incoming.Place(new Vector2(210, 80), Matrix3x2.Identity));
        _preview.Visibility = _insert.Visibility = Visibility.Visible;
    }

    private static string Summary(InkAction action) => Loc.T("app.inkCast.summary", action.Strokes.Length, action.PointCount);

    private async Task ImportAsync()
    {
        ClearPreview();
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".json");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var file = await picker.PickSingleFileAsync();
        if (file is null || _closed) return;
        await using var stream = File.OpenRead(file.Path);
        if (stream.Length is <= 0 or > InkAction.MaxBytes) throw new InvalidDataException();
        byte[] bytes = new byte[stream.Length];
        await stream.ReadExactlyAsync(bytes);
        if (!_closed) Stage(InkAction.Parse(bytes));
    }

    private InkAction Capture()
    {
        var target = _host.CaptureTarget();
        if (target.Kind == "screen" || target.Controller.HasActiveInteraction)
        {
            _status.Text = Loc.T("app.inkCast.empty");
            return null;
        }
        var controller = target.Controller;
        var strokes = controller.HasSelection ? controller.Selection.Take(257).ToArray() :
            controller.Document.Strokes.Where(s => s.InkLayerIndex == controller.ActiveInkLayer).Take(257).ToArray();
        if (strokes.Length != 0) return InkAction.Capture(strokes);
        _status.Text = Loc.T("app.inkCast.empty");
        return null;
    }

    private async Task ExportAsync()
    {
        ClearPreview();
        var action = Capture();
        if (action is null) return;
        byte[] bytes = action.Encode();
        var picker = new FileSavePicker { SuggestedFileName = "InkCanvas.inkaction" };
        picker.FileTypeChoices.Add(Loc.T("app.inkCast.file"), new List<string> { ".json" });
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var file = await picker.PickSaveFileAsync();
        if (file is null || _closed) return;
        await File.WriteAllBytesAsync(file.Path, bytes);
        if (!_closed) _status.Text = Loc.T("app.inkCast.file") + Loc.T("dialogs.roster.savedSuffix");
    }

    private Task InsertAsync()
    {
        if (_pending is null || !_host.IsCurrent(_target) || !_target.CanEdit || _target.Kind == "screen" ||
            _target.Controller.ActiveInkLayer != _layer || !_host.CaptureTarget().CanEdit ||
            !_host.CommitShape(_target, _pending.Place(_target.Controller.ViewCenter, _target.Controller.ViewTransform)))
        {
            _status.Text = Loc.T("app.construction.nothingToInsert");
            return Task.CompletedTask;
        }
        _pending = null;
        _host.EnsureVisible(_target);
        Close();
        return Task.CompletedTask;
    }
}
