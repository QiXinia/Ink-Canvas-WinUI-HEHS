using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Presentation;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.InkCast;

internal sealed partial class InkCastWindow
{
    private ICloudPresentationService CloudPresentations => _resolveCloudPresentations();

    private void BuildCloudPresentationControls()
    {
        var panel = new StackPanel { Spacing = 8, Children =
        {
            Label(Loc.T("app.presentation.cloud"), 19),
            new WrapPanel { Spacing = 8, Children =
            {
                Command(Loc.T("app.presentation.cloudWatch"), ChooseCloudPresentationAsync),
                Command(Loc.T("app.presentation.cloudPublish"), ChooseCloudProjectionAsync),
            } },
        } };
        void RefreshAvailability() => panel.Visibility = CloudPresentations is null ? Visibility.Collapsed : Visibility.Visible;
        RefreshAvailability();
        Activated += (_, _) => RefreshAvailability();
        _main.Children.Add(panel);
    }

    private ICloudPresentationConnection ConnectCloud()
    {
        var service = CloudPresentations;
        var connection = service?.OpenPresentationConnection();
        if (connection is null && !_closed)
            _status.Text = Loc.T(service is null ? "app.presentation.accessLost" : "modules.other.cloudSync.service.loginRequired");
        return connection;
    }

    private async Task ChooseCloudPresentationAsync()
    {
        ClearPreview();
        var connection = ConnectCloud();
        if (connection is null) return;
        using var discovery = CancellationTokenSource.CreateLinkedTokenSource(connection.AccountLifetime);
        _cancel = discovery;
        CloudPresentation[] sessions;
        try { sessions = await connection.ListAsync(discovery.Token); }
        catch (UnauthorizedAccessException)
        {
            if (!_closed) _status.Text = Loc.T("app.presentation.accessLost");
            return;
        }
        finally { _cancel = null; }
        if (_closed || discovery.IsCancellationRequested) return;
        if (sessions.Length == 0)
        {
            _status.Text = Loc.T("app.presentation.cloudEmpty");
            return;
        }
        var choices = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = sessions,
            DisplayMemberPath = nameof(CloudPresentation.Title), SelectedIndex = 0 };
        var dialog = new ContentDialog
        {
            XamlRoot = _body.XamlRoot, Title = Loc.T("app.presentation.cloudSessions"), Content = choices,
            PrimaryButtonText = Loc.T("app.presentation.cloudWatch"), CloseButtonText = Loc.T("dialogs.common.cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && !_closed && !connection.AccountLifetime.IsCancellationRequested
            && choices.SelectedItem is CloudPresentation selected)
            await WatchCloudAsync(connection, selected);
    }

    private async Task WatchCloudAsync(ICloudPresentationConnection connection, CloudPresentation session)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(connection.AccountLifetime);
        var target = _host.CaptureTarget();
        Window viewer = null;
        InkCastPresentationWindow screen = null;
        ExperimentPresentationWindow chart = null;
        var accountRegistration = default(CancellationTokenRegistration);
        var stationAppWindow = AppWindow;
        _cancel = lifetime;
        _clearRemotePresentation = () =>
        {
            screen?.StreamEnded("app.inkCast.disabled", discard: true);
            chart?.StreamEnded("app.inkCast.disabled", discard: true);
        };
        string ended = "app.presentation.ended";
        bool discard = false;
        stationAppWindow.Changed += WatchStationVisibility;
        try
        {
            ShowCloudControls(session.Title, "app.presentation.noData", publishing: false);
            int revision = 0;
            while (true)
            {
                var frame = await connection.ReceiveAsync(session, revision, lifetime.Token);
                lifetime.Token.ThrowIfCancellationRequested();
                if (frame is null) { discard = true; return; }
                if (frame.Revision > revision)
                {
                    if (viewer is null)
                    {
                        if (session.Kind == "lab") viewer = chart = new ExperimentPresentationWindow(_host, StopWatching, PublishExperimentAsync);
                        else viewer = screen = new InkCastPresentationWindow(_host, target, live: true, screen: true, disconnect: StopWatching);
                        var viewerAppWindow = viewer.AppWindow;
                        viewerAppWindow.Changed += WatchVisibility;
                        Closed += CloseViewer;
                        viewer.Closed += (_, _) =>
                        {
                            accountRegistration.Dispose();
                            viewerAppWindow.Changed -= WatchVisibility;
                            Closed -= CloseViewer;
                            viewer = null;
                            StopWatching();
                        };
                        accountRegistration = connection.AccountLifetime.Register(() => DispatcherQueue.TryEnqueue(() => viewer?.Close()));
                        viewer.Activate();
                    }
                    if (chart is not null) chart.ShowFrame(frame.Experiment);
                    else await screen.ShowAsync(new(InkCastContent.ScreenJpeg, "", frame.Jpeg), lifetime.Token);
                    revision = frame.Revision;
                    _peer.Text = Loc.T(session.Kind == "lab" ? "app.presentation.labRunning" : "app.presentation.screenShare");
                }
                await Task.Delay(450, lifetime.Token);
            }
        }
        catch (OperationCanceledException) when (connection.AccountLifetime.IsCancellationRequested)
        { ended = "app.presentation.accessLost"; discard = true; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (OperationCanceledException) { ended = "app.presentation.timedOut"; discard = true; }
        catch (UnauthorizedAccessException) { ended = "app.presentation.accessLost"; discard = true; }
        catch (InvalidDataException) { ended = "app.presentation.invalid"; discard = true; }
        catch (Exception error) when (error is IOException or System.Net.Http.HttpRequestException
            or System.Runtime.InteropServices.COMException or InvalidOperationException)
        { ended = "app.inkCast.failed"; discard = true; }
        finally
        {
            stationAppWindow.Changed -= WatchStationVisibility;
            _cancel = null;
            _clearRemotePresentation = null;
            if (_sharingRevoked)
            {
                accountRegistration.Dispose();
                ended = "app.inkCast.disabled";
                discard = true;
            }
            screen?.StreamEnded(ended, discard);
            chart?.StreamEnded(ended, discard);
            RestorePresentationControls(ended);
        }

        void CloseViewer(object sender, WindowEventArgs args)
        {
            if (screen?.HasDetachedAnnotations != true) viewer?.Close();
        }

        void StopWatching()
        {
            if (ReferenceEquals(_cancel, lifetime)) lifetime.Cancel();
        }

        void WatchVisibility(AppWindow window, AppWindowChangedEventArgs args)
        {
            if (!window.IsVisible || window.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized })
                StopWatching();
        }

        void WatchStationVisibility(AppWindow window, AppWindowChangedEventArgs args)
        {
            if (viewer is null) WatchVisibility(window, args);
        }
    }

    private async Task ChooseCloudProjectionAsync()
    {
        ClearPreview();
        var connection = ConnectCloud();
        if (connection is null) return;
        try
        {
            using var source = await SelectProjectionSourceAsync();
            if (source is not null && !connection.AccountLifetime.IsCancellationRequested)
                await PublishCloudAsync(connection, source, experiment: null, CancellationToken.None);
        }
        catch (ProjectionUnavailableException) { if (!_closed) _status.Text = Loc.T("app.presentation.captureUnavailable"); }
    }

    private async Task PublishExperimentAsync(ExperimentFrame frame, CancellationToken token)
    {
        if (_closed || _cancel is not null) throw new InvalidOperationException();
        Activate();
        var connection = ConnectCloud();
        if (connection is null) return;
        var confirm = new ContentDialog
        {
            XamlRoot = _body.XamlRoot, Title = Loc.T("app.presentation.cloudShareLab"), Content = Loc.T("app.presentation.cloudLabHint"),
            PrimaryButtonText = Loc.T("app.presentation.start"), CloseButtonText = Loc.T("dialogs.common.cancel"), DefaultButton = ContentDialogButton.Close,
        };
        if (await confirm.ShowAsync() == ContentDialogResult.Primary && !_closed && !connection.AccountLifetime.IsCancellationRequested)
            await PublishCloudAsync(connection, source: null, frame, token);
    }

    private async Task PublishCloudAsync(ICloudPresentationConnection connection, ProjectionSource source, ExperimentFrame experiment, CancellationToken owner)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(connection.AccountLifetime, owner);
        using var stopCapture = lifetime.Token.Register(() => StopProjectionCapture(source));
        lifetime.CancelAfter(TimeSpan.FromMinutes(30));
        CloudPresentation session = null;
        string title = experiment?.Title ?? Loc.T("app.presentation.screenShare");
        string ended = "app.presentation.ended";
        var window = AppWindow;
        var presenter = window.Presenter as OverlappedPresenter;
        _cancel = lifetime;
        window.Changed += StopWhenHidden;
        _pauseProjection.Click += TogglePause;
        try
        {
            ShowCloudControls(title, "app.presentation.noData", publishing: true);
            if (presenter is not null) presenter.IsAlwaysOnTop = true;
            session = await connection.StartAsync(source is null ? "lab" : "screen", title, lifetime.Token);
            for (int revision = 1; ; revision++)
            {
                lifetime.Token.ThrowIfCancellationRequested();
                CloudPresentationFrame frame;
                if (source is not null)
                {
                    _pauseProjection.Visibility = Visibility.Visible;
                    ShowProjectionState(source);
                    frame = new(revision, await source.NextFrameAsync(lifetime.Token));
                    ShowProjectionState(source);
                }
                else
                {
                    _peer.Text = Loc.T("app.presentation.labFrozen");
                    frame = new(revision, Experiment: experiment with { Seq = revision, Running = false });
                }
                await connection.PublishAsync(session, frame, lifetime.Token);
                await Task.Delay(source is null ? 2500 : 375, lifetime.Token);
            }
        }
        catch (OperationCanceledException) when (connection.AccountLifetime.IsCancellationRequested) { ended = "app.presentation.accessLost"; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (OperationCanceledException) { ended = "app.presentation.timedOut"; }
        catch (ProjectionUnavailableException) { ended = "app.presentation.captureUnavailable"; }
        catch (InvalidDataException) { ended = "app.presentation.invalid"; }
        catch (UnauthorizedAccessException) { ended = "app.presentation.accessLost"; }
        catch (Exception error) when (error is IOException or System.Net.Http.HttpRequestException
            or System.Runtime.InteropServices.COMException or InvalidOperationException)
        { ended = "app.inkCast.failed"; }
        finally
        {
            source?.Dispose();
            window.Changed -= StopWhenHidden;
            _pauseProjection.Click -= TogglePause;
            if (!_closed && presenter is not null) presenter.IsAlwaysOnTop = false;
            if (session is not null)
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try { await connection.StopAsync(session, cleanup.Token); }
                catch (Exception error) when (error is IOException or OperationCanceledException or System.Net.Http.HttpRequestException
                    or InvalidOperationException or InvalidDataException or UnauthorizedAccessException) { }
            }
            _cancel = null;
            RestorePresentationControls(ended);
        }

        void TogglePause(object sender, RoutedEventArgs args)
        {
            source?.TogglePause();
            if (source is not null) ShowProjectionState(source);
        }

        void StopWhenHidden(AppWindow appWindow, AppWindowChangedEventArgs args)
        {
            if (!appWindow.IsVisible || presenter?.State == OverlappedPresenterState.Minimized) lifetime.Cancel();
        }
    }

    private void ShowCloudControls(string title, string status, bool publishing)
    {
        ForgetTicket();
        _transfer.Text = Loc.T("app.presentation.cloud");
        _instructions.Text = title;
        _peer.Text = Loc.T(status);
        _number.Visibility = _allow.Visibility = Visibility.Collapsed;
        _stop.Content = Loc.T(publishing ? "app.presentation.stop" : "controls.desktopMcp.disconnect");
        _main.Visibility = Visibility.Collapsed;
        _pairing.Visibility = Visibility.Visible;
        _body.ChangeView(null, 0, null);
    }
}
