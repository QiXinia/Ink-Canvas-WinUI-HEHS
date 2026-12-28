using System.Runtime.InteropServices;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics.Capture;
using WinRT.Interop;

namespace InkCanvas.Modules.InkCast;

internal sealed partial class InkCastWindow
{
    private readonly Button _pauseProjection = new() { MinHeight = 44, Visibility = Visibility.Collapsed };

    private void BuildPresentationControls()
    {
        _main.Children.Add(new WrapPanel
        {
            Spacing = 8,
            Children =
            {
                Command(Loc.T("app.presentation.screenReceive"), () => PairPresentationAsync(InkCastLiveMode.Screen)),
                Command(Loc.T("app.presentation.project"), ChooseProjectionAsync),
                Command(Loc.T("app.presentation.lab"), () => PairPresentationAsync(InkCastLiveMode.Lab)),
            }
        });
        BuildCloudPresentationControls();
    }

    private async Task ChooseProjectionAsync()
    {
        try
        {
            using var source = await SelectProjectionSourceAsync();
            if (source is not null) await PairPresentationAsync(InkCastLiveMode.Project, source);
        }
        catch (ProjectionUnavailableException) { if (!_closed) _status.Text = Loc.T("app.presentation.captureUnavailable"); }
    }

    private async Task<ProjectionSource> SelectProjectionSourceAsync()
    {
        var board = (_host as IInkCastPresentationHost)?.CapturePresentationBoard();
        bool canCaptureScreen = GraphicsCaptureSession.IsSupported();
        if (!canCaptureScreen && board is null) throw new ProjectionUnavailableException();

        var choice = new ContentDialog
        {
            XamlRoot = _body.XamlRoot,
            Title = Loc.T("app.presentation.chooseSource"),
            Content = Loc.T("app.presentation.confirmPrivacy"),
            PrimaryButtonText = canCaptureScreen ? Loc.T("app.presentation.chooseScreen") : "",
            SecondaryButtonText = board is not null ? Loc.T("app.presentation.shareBoard") : "",
            CloseButtonText = Loc.T("dialogs.common.cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        var result = await choice.ShowAsync();
        if (_closed || result == ContentDialogResult.None) return null;
        if (result == ContentDialogResult.Secondary) return new ProjectionSource(Loc.T("board.window.title"), board);
        try
        {
            var picker = new GraphicsCapturePicker();
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var item = await picker.PickSingleItemAsync();
            return !_closed && item is not null ? new ProjectionSource(item) : null;
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException)
        { throw new ProjectionUnavailableException(); }
    }

    private async Task PairPresentationAsync(InkCastLiveMode mode, ProjectionSource source = null)
    {
        ClearPreview();
        if (!TryPairEndpoint(out var local, out var route)) return;

        bool projecting = mode == InkCastLiveMode.Project;
        bool lab = mode == InkCastLiveMode.Lab;
        var board = projecting ? null : _host.CaptureTarget();
        using var lifetime = new CancellationTokenSource();
        InkCastPresentationWindow screen = null;
        ExperimentPresentationWindow chart = null;
        string ended = "app.presentation.ended";
        var appWindow = AppWindow;
        var presenter = appWindow.Presenter as OverlappedPresenter;
        using var session = new InkCastSession(local, present: projecting ? null : ShowAsync,
            liveMode: mode, project: projecting ? ProjectAsync : null, route: route, exclude: _transports.OwnsInterface);
        _cancel = lifetime;
        _pauseProjection.Click += TogglePause;
        if (projecting) appWindow.Changed += CheckIndicator;
        try
        {
            string label = projecting ? "app.presentation.project" : lab ? "app.presentation.lab" : "app.presentation.screenReceive";
            string hint = projecting ? "app.presentation.projectHint" : lab ? "app.presentation.labHint" : "app.presentation.screenHint";
            ShowPresentationTicket(session, label, hint);
            await session.ExchangeAsync(ConfirmPeerAsync, lifetime.Token);
        }
        catch (OperationCanceledException) when (route is not null && !InkCastSession.RouteValid(route)) { ended = "app.easyTier.routeLost"; }
        catch (OperationCanceledException) when (!lifetime.IsCancellationRequested) { ended = "app.presentation.timedOut"; }
        catch (OperationCanceledException) { }
        catch (ProjectionUnavailableException) { ended = "app.presentation.captureUnavailable"; }
        catch (InvalidDataException) { ended = "app.presentation.invalid"; }
        catch (Exception error) when (error is IOException or COMException or UnauthorizedAccessException
            or System.Net.Sockets.SocketException or System.Security.Authentication.AuthenticationException)
        { ended = "app.inkCast.failed"; }
        finally
        {
            _cancel = null;
            _approval = null;
            _pairedAddress = null;
            _pauseProjection.Click -= TogglePause;
            if (projecting) appWindow.Changed -= CheckIndicator;
            if (!_closed && projecting && presenter is not null) presenter.IsAlwaysOnTop = false;
            screen?.StreamEnded(ended);
            chart?.StreamEnded(ended);
            RestorePresentationControls(ended);
        }

        void StopIfCurrent()
        {
            if (ReferenceEquals(_cancel, lifetime)) StopPairing();
        }

        void TogglePause(object sender, RoutedEventArgs args)
        {
            if (source is null || !ReferenceEquals(_cancel, lifetime)) return;
            source.TogglePause();
            ShowProjectionState(source);
        }

        void CheckIndicator(AppWindow window, AppWindowChangedEventArgs args)
        {
            if (presenter?.State == OverlappedPresenterState.Minimized) StopIfCurrent();
        }

        Task ShowAsync(InkCastPresentation item, CancellationToken token) => OnPresentationUiAsync(async () =>
        {
            token.ThrowIfCancellationRequested();
            if (_closed || !ReferenceEquals(_cancel, lifetime)) throw new OperationCanceledException(token);
            if (lab)
            {
                if (chart is null)
                {
                    chart = new ExperimentPresentationWindow(_host, board, StopIfCurrent,
                        CloudPresentations is null ? null : PublishExperimentAsync);
                    chart.Activate();
                }
                chart.ShowFrame(item.Experiment);
            }
            else
            {
                if (screen is null)
                {
                    screen = new InkCastPresentationWindow(_host, board, live: true, screen: true, disconnect: StopIfCurrent);
                    screen.Closed += (_, _) => StopIfCurrent();
                    screen.Activate();
                }
                await screen.ShowAsync(item, token);
            }
            _number.Visibility = _allow.Visibility = Visibility.Collapsed;
            _peer.Text = Loc.T(lab ? "app.presentation.labRunning" : "app.presentation.screenShare");
            _stop.Content = Loc.T("controls.desktopMcp.disconnect");
            return true;
        }, token);

        Task<byte[]> ProjectAsync(CancellationToken token) => OnPresentationUiAsync(async () =>
        {
            if (_closed || !ReferenceEquals(_cancel, lifetime)) throw new OperationCanceledException(token);
            if (presenter is not null) presenter.IsAlwaysOnTop = true;
            _pauseProjection.Visibility = Visibility.Visible;
            _number.Visibility = _allow.Visibility = Visibility.Collapsed;
            _stop.Content = Loc.T("app.presentation.stop");
            ShowProjectionState(source);
            var frame = await source.NextFrameAsync(token);
            ShowProjectionState(source);
            return frame;
        }, token);
    }

    private void ShowPresentationTicket(InkCastSession session, string label, string hint)
    {
        _transfer.Text = Loc.T(label) + " · " + session.Endpoint;
        _instructions.Text = Loc.T(hint);
        _allow.Content = Loc.T("app.inkCast.approve");
        _stop.Content = Loc.T("app.inkCast.stop");
        _allow.Visibility = _number.Visibility = Visibility.Collapsed;
        _peer.Text = Loc.T("app.inkCast.scan");
        _pairingText.Text = session.Ticket;
        _qr.Source = DrawCode(session.Ticket);
        _details.Visibility = _qr.Visibility = Visibility.Visible;
        _main.Visibility = Visibility.Collapsed;
        _pairing.Visibility = Visibility.Visible;
        _body.ChangeView(null, 0, null);
    }

    private void ShowProjectionState(ProjectionSource source)
    {
        if (_closed) return;
        _pauseProjection.IsEnabled = source.CanPause;
        _pauseProjection.Content = Loc.T(source.Paused ? "app.presentation.resume" : "app.presentation.pause");
        _peer.Text = Loc.T(source.Paused ? "app.presentation.paused" : "app.presentation.projecting");
        _instructions.Text = source.Name;
    }

    private void RestorePresentationControls(string status)
    {
        if (_closed) return;
        ForgetTicket();
        _pauseProjection.Visibility = Visibility.Collapsed;
        _peer.Text = _number.Text = _transfer.Text = "";
        _pairing.Visibility = Visibility.Collapsed;
        _main.Visibility = Visibility.Visible;
        _status.Text = Loc.T(status);
        _body.ChangeView(null, 0, null);
    }

    private Task<T> OnPresentationUiAsync<T>(Func<Task<T>> work, CancellationToken token)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(async () =>
        {
            if (token.IsCancellationRequested) { result.TrySetCanceled(token); return; }
            try { result.TrySetResult(await work()); }
            catch (Exception error) { result.TrySetException(error); }
        })) result.TrySetCanceled(token);
        return result.Task;
    }
}
