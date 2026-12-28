using System.Runtime.InteropServices.WindowsRuntime;
using InkCanvas.Controls.Controls;
using InkCanvas.Controls.Theming;
using InkCanvas.Core.Localization;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using QRCoder;

namespace InkCanvas.Modules.InkCast;

internal sealed partial class InkCastWindow
{
    private readonly StackPanel _pairing = new() { Visibility = Visibility.Collapsed, Spacing = 12 };
    private readonly ComboBox _addresses = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Image _qr = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _pairingText = new() { IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap };
    private readonly Expander _details = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _peer = Label("", 17);
    private readonly TextBlock _number = Label("", 40);
    private readonly TextBlock _transfer = Label("", 17);
    private readonly Button _allow = new() { MinHeight = 44, Visibility = Visibility.Collapsed };
    private readonly Button _stop = new() { MinHeight = 44 };
    private readonly TextBlock _instructions = Label("");
    private bool _pages, _controlling;
    private string _pairedAddress;
    private CancellationTokenSource _cancel;
    private TaskCompletionSource<bool> _approval;

    private void BuildPairingControls()
    {
        _main.Children.Add(Label(Loc.T("settings.classroom.inkCast.section"), 19));
        _main.Children.Add(Label(Loc.T("app.inkCast.pairHint")));
        _addresses.Header = Loc.T("app.inkCast.address");
        BuildTransportOptions();
        _main.Children.Add(_addresses);
        _main.Children.Add(new WrapPanel
        {
            Children =
            {
                Command(Loc.T("app.inkCast.receive"), () => PairAsync(false)),
                Command(Loc.T("controls.assistant.send"), () => PairAsync(true)),
                Command(Loc.T("app.inkCast.pages"), () => PairAsync(false, pages: true)),
                Command(Loc.T("app.inkCast.media"), () => PairAsync(false, presentation: true)),
                Command(Loc.T("app.inkCast.live"), () => PairAsync(false, presentation: true, live: true))
            }
        });
        BuildPresentationControls();
        _details.Header = Loc.T("app.inkCast.pair");
        _details.Content = _pairingText;
        AutomationProperties.SetName(_qr, Loc.T("app.inkCast.scan"));
        _number.HorizontalAlignment = HorizontalAlignment.Center;
        _number.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        _peer.TextAlignment = TextAlignment.Center;
        _number.FlowDirection = FlowDirection.LeftToRight;
        _pairingText.FlowDirection = FlowDirection.LeftToRight;
        _qr.FlowDirection = FlowDirection.LeftToRight;
        _stop.MinWidth = 112;
        _allow.MinWidth = 112;
        AutomationProperties.SetLiveSetting(_number, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        _allow.Click += (_, _) =>
        {
            _allow.IsEnabled = false;
            _approval?.TrySetResult(true);
        };
        _stop.Click += (_, _) => StopPairing();
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Spacing = 8,
            Children = { _allow, _pauseProjection, _stop } };
        var verification = new Border
        {
            CornerRadius = new CornerRadius(12), Padding = new Thickness(14),
            BorderThickness = new Thickness(1),
            Child = new StackPanel { Spacing = 10, Children = { _peer, _number, actions } }
        };
        void ApplyTheme()
        {
            int theme = verification.ActualTheme == ElementTheme.Dark ? 2 : 1;
            verification.Background = PopupBrushes.WindowSurface(theme);
            verification.BorderBrush = PopupBrushes.ToolPanelBorder(theme);
            _peer.Foreground = PopupBrushes.Foreground(theme);
            _number.Foreground = theme == 1 ? PopupBrushes.Accent() : PopupBrushes.BadgeForeground(theme);
        }
        verification.Loaded += (_, _) => ApplyTheme();
        verification.ActualThemeChanged += (_, _) => ApplyTheme();
        _pairing.Children.Add(_transfer);
        _pairing.Children.Add(_instructions);
        _pairing.Children.Add(verification);
        _pairing.Children.Add(_qr);
        _pairing.Children.Add(_details);
    }

    private void StopPairing()
    {
        _cancel?.Cancel();
        _approval?.TrySetResult(false);
        ForgetTicket();
    }

    private void ForgetTicket()
    {
        _qr.Source = null;
        _qr.Visibility = Visibility.Collapsed;
        _details.Visibility = Visibility.Collapsed;
        _details.IsExpanded = false;
        _pairingText.Text = "";
    }

    private async Task PairAsync(bool sending, bool pages = false, bool presentation = false, bool live = false)
    {
        ClearPreview();
        if (!TryPairEndpoint(out var local, out var route)) return;
        var turn = pages ? (_host as IBoardPageControlHost)?.CaptureBoardNavigation() : null;
        if (pages && turn is null)
        {
            _status.Text = Loc.T("app.inkCast.pageUnavailable");
            return;
        }
        var outgoing = sending ? Capture() : null;
        if (sending && outgoing is null) return;
        using var lifetime = new CancellationTokenSource();
        CanvasToolTarget target = presentation ? _host.CaptureTarget() : null;
        InkCastPresentationWindow viewer = null;
        bool routeLost = false;
        using var session = new InkCastSession(local, outgoing, pages: pages ? NavigateAsync : null,
            present: presentation ? ShowContentAsync : null, live: live, route: route, exclude: _transports.OwnsInterface);
        DispatcherTimer monitor = null;
        _cancel = lifetime;
        _clearRemotePresentation = () => viewer?.StreamEnded("app.inkCast.disabled", discard: true);
        _pages = pages;
        try
        {
            _transfer.Text = (presentation ? Loc.T(live ? "app.inkCast.live" : "app.inkCast.media") :
                pages ? Loc.T("app.inkCast.pages") :
                sending ? Loc.T("controls.assistant.send") + " · " + Summary(outgoing) :
                Loc.T("app.inkCast.receive")) + " · " + session.Endpoint;
            _instructions.Text = Loc.T(presentation ? "app.inkCast.mediaHint" : pages ? "app.inkCast.pageHint" : "app.inkCast.pairHint");
            _allow.Content = Loc.T(pages ? "app.inkCast.pageApprove" : "app.inkCast.approve");
            _stop.Content = Loc.T("app.inkCast.stop");
            _allow.Visibility = _number.Visibility = Visibility.Collapsed;
            _peer.Text = Loc.T("app.inkCast.scan");
            _pairingText.Text = session.Ticket;
            _qr.Source = DrawCode(session.Ticket);
            _details.Visibility = _qr.Visibility = Visibility.Visible;
            _main.Visibility = Visibility.Collapsed;
            _pairing.Visibility = Visibility.Visible;
            _body.ChangeView(null, 0, null);
            if (pages)
            {
                // Revocation must also work while waiting for approval or while
                // the mobile device is idle. The handle is bound to this board.
                monitor = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                monitor.Tick += CheckBoard;
                monitor.Start();
            }
            var incoming = await session.ExchangeAsync(ConfirmPeerAsync, lifetime.Token);
            if (_closed || lifetime.IsCancellationRequested) return;
            if (presentation) _status.Text = Loc.T(live ? "app.inkCast.liveEnded" : "app.inkCast.receivedMedia");
            else if (pages) _status.Text = Loc.T("app.inkCast.pageEnded");
            else if (incoming is not null) Stage(incoming);
            else _status.Text = Loc.T("app.inkCast.sent");
        }
        catch (OperationCanceledException) when (route is not null && !InkCastSession.RouteValid(route))
        {
            routeLost = true;
            if (!_closed) _status.Text = Loc.T("app.easyTier.routeLost");
        }
        catch (Exception ex) when (pages && ex is OperationCanceledException or IOException or InvalidDataException)
        {
            if (!_closed) _status.Text = Loc.T("app.inkCast.pageEnded");
        }
        finally
        {
            if (monitor is not null)
            {
                monitor.Stop();
                monitor.Tick -= CheckBoard;
            }
            _pages = _controlling = false;
            _pairedAddress = null;
            _cancel = null;
            _approval = null;
            _clearRemotePresentation = null;
            string ended = _sharingRevoked ? "app.inkCast.disabled" : routeLost ? "app.easyTier.routeLost" : null;
            viewer?.StreamEnded(ended, discard: _sharingRevoked || routeLost);
            if (!_closed)
            {
                ForgetTicket();
                _peer.Text = _number.Text = _transfer.Text = "";
                _pairing.Visibility = Visibility.Collapsed;
                _main.Visibility = Visibility.Visible;
                _body.ChangeView(null, 0, null);
            }
        }

        Task ShowContentAsync(InkCastPresentation item, CancellationToken token)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!DispatcherQueue.TryEnqueue(async () =>
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    if (_closed || !ReferenceEquals(_cancel, lifetime)) throw new OperationCanceledException(token);
                    if (viewer is null)
                    {
                        viewer = new InkCastPresentationWindow(_host, target, live,
                            hasRoute: route is null ? null : () => InkCastSession.RouteValid(route));
                        if (live)
                        {
                            viewer.Closed += (_, _) => { if (ReferenceEquals(_cancel, lifetime)) StopPairing(); };
                            _allow.Visibility = Visibility.Collapsed;
                            _stop.Content = Loc.T("controls.desktopMcp.disconnect");
                        }
                        viewer.Activate();
                    }
                    await viewer.ShowAsync(item, token);
                    completion.TrySetResult();
                }
                catch (Exception error) { completion.TrySetException(error); }
            })) completion.TrySetCanceled();
            return completion.Task;
        }

        void CheckBoard(object sender, object args)
        {
            if (_closed || lifetime.IsCancellationRequested) return;
            try
            {
                var status = turn(0);
                if (status is null) StopPairing();
                else if (_controlling) ShowPage(status);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                StopPairing();
            }
        }

        Task<InkCastPageState> NavigateAsync(int step, CancellationToken token)
        {
            var response = new TaskCompletionSource<InkCastPageState>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!DispatcherQueue.TryEnqueue(() =>
            {
                if (_closed || token.IsCancellationRequested || !ReferenceEquals(_cancel, lifetime))
                {
                    response.TrySetCanceled();
                    return;
                }
                try
                {
                    var status = turn(step);
                    if (status is not null) ShowPage(status);
                    response.TrySetResult(status is null ? null : new InkCastPageState(status.Index, status.Count, status.Busy));
                }
                catch (Exception ex) { response.TrySetException(ex); }
            })) response.TrySetCanceled();
            return response.Task;
        }
    }

    private void ShowPage(BoardPageStatus status)
    {
        if (!_controlling)
        {
            _controlling = true;
            _allow.Visibility = Visibility.Collapsed;
            _stop.Content = Loc.T("controls.desktopMcp.disconnect");
        }
        var position = $"{status.Index} / {status.Count}";
        var caption = _pairedAddress + " · " + Loc.T(status.Busy ? "app.inkCast.pageBusy" : "app.inkCast.pages");
        if (_number.Text != position) _number.Text = position;
        if (_peer.Text != caption) _peer.Text = caption;
    }

    private Task<bool> ConfirmPeerAsync(InkCastPeer peer, CancellationToken token)
    {
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            if (_closed || token.IsCancellationRequested)
            {
                decision.TrySetResult(false);
                return;
            }
            ForgetTicket();
            _approval = decision;
            _pairedAddress = peer.Address.ToString();
            _peer.Text = _pairedAddress + " · " + Loc.T(_pages ? "app.inkCast.pageVerify" : "app.inkCast.verify");
            _number.Text = peer.Number;
            _allow.IsEnabled = true;
            _allow.Visibility = _number.Visibility = Visibility.Visible;
        })) decision.TrySetResult(false);
        return decision.Task;
    }

    private WriteableBitmap DrawCode(string ticket)
    {
        // Render directly into a transient pixel buffer. No cached PNG, path, clipboard or URL.
        using var code = QRCodeGenerator.GenerateQrCode(ticket, QRCodeGenerator.ECCLevel.M);
        var cells = code.ModuleMatrix;
        const int scale = 4;
        int side = cells.Count * scale;
        var bitmap = new WriteableBitmap(side, side);
        var pixels = new byte[side * side * 4];
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            int i = 4 * (y * side + x);
            byte value = cells[y / scale][x / scale] ? (byte)0 : (byte)255;
            pixels[i] = pixels[i + 1] = pixels[i + 2] = value;
            pixels[i + 3] = 255;
        }
        using (var buffer = bitmap.PixelBuffer.AsStream()) buffer.Write(pixels);
        bitmap.Invalidate();
        _qr.Width = Math.Min(400, side);
        return bitmap;
    }
}
