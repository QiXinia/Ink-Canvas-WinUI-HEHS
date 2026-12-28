using System.Net.NetworkInformation;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.EasyTier;

public sealed class EasyTierModule : IApplicationModule
{
    private IDisposable _registration;

    public void Start(IModuleContext context)
    {
        _registration = context.GetService<IInkCastTransportRegistry>().Register(new EasyTierTransport());
        context.RegisterCleanup(_registration.Dispose);
    }

    public void Stop()
    {
        _registration?.Dispose();
        _registration = null;
    }
}

internal sealed class EasyTierTransport : IInkCastTransportProvider
{
    private int _rpcPort = 15888;

    public string Name => "EasyTier";
    public bool OwnsInterface(NetworkInterface adapter) => EasyTierPeers.IsEasyTier(adapter);

    public async Task<InkCastTransportRoute> SelectRouteAsync(Window owner, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (owner.Content is not FrameworkElement { XamlRoot: { } root }) return null;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var rpc = new NumberBox
        {
            Header = Loc.T("app.easyTier.rpcPort"), Value = _rpcPort, Minimum = 1024, Maximum = 65535,
            MinHeight = 44, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
        };
        var refresh = new Button { Content = Loc.T("app.easyTier.refreshPeers"), MinHeight = 44, VerticalAlignment = VerticalAlignment.Bottom };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var peers = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 340 };
        var layout = new StackPanel { Spacing = 12, Children =
        {
            new TextBlock { Text = Loc.T("app.easyTier.peerHint"), TextWrapping = TextWrapping.Wrap },
            new WrapPanel { Spacing = 8, Children = { rpc, refresh } },
            peers,
            status,
        } };
        var dialog = new ContentDialog
        {
            Title = Loc.T("app.easyTier.choosePeer"), XamlRoot = root, Content = layout,
            PrimaryButtonText = Loc.T("board.common.confirm"), CloseButtonText = Loc.T("dialogs.common.cancel"),
            IsPrimaryButtonEnabled = false, DefaultButton = ContentDialogButton.Close,
        };
        EasyTierPeer selected = null;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            selected = (peers.SelectedItem as ListViewItem)?.Tag as EasyTierPeer;
            if (selected is not null && EasyTierPeers.RouteValid(selected)) return;
            args.Cancel = true;
            selected = null;
            peers.SelectedIndex = -1;
            status.Text = Loc.T("app.easyTier.routeLost");
        };
        peers.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = peers.SelectedItem is not null;
        refresh.Click += async (_, _) => await RefreshAsync();
        layout.Loaded += async (_, _) => await RefreshAsync();
        using var cancellation = token.Register(() => owner.DispatcherQueue.TryEnqueue(dialog.Hide));
        var result = await dialog.ShowAsync();
        lifetime.Cancel();
        token.ThrowIfCancellationRequested();
        return result == ContentDialogResult.Primary && selected is not null
            ? new(selected.Device, selected.Local, selected.Remote, () => EasyTierPeers.RouteValid(selected))
            : null;

        async Task RefreshAsync()
        {
            if (lifetime.IsCancellationRequested || !refresh.IsEnabled) return;
            refresh.IsEnabled = false;
            rpc.IsEnabled = false;
            peers.Items.Clear();
            status.Text = "";
            if (rpc.Value is >= 1024 and <= 65535) _rpcPort = (int)rpc.Value;
            try
            {
                var available = await EasyTierPeers.DiscoverAsync(_rpcPort, lifetime.Token);
                if (lifetime.IsCancellationRequested) return;
                foreach (var peer in available)
                {
                    string route = Loc.T(peer.Relayed ? "app.easyTier.relay" : "app.easyTier.direct");
                    peers.Items.Add(new ListViewItem
                    {
                        Tag = peer, MinHeight = 48, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        Content = new StackPanel { Spacing = 4, Children =
                        {
                            new TextBlock { Text = $"{peer.Device} · {peer.Remote}", TextWrapping = TextWrapping.Wrap },
                            new TextBlock { Text = $"{peer.Network} · {peer.Local} · {route}", FontSize = 12, TextWrapping = TextWrapping.Wrap },
                        } },
                    });
                }
                if (peers.Items.Count == 0) status.Text = Loc.T("app.easyTier.noPeers");
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (OperationCanceledException) { status.Text = Loc.T("app.easyTier.unavailable"); }
            catch (InvalidOperationException error)
            {
                status.Text = Loc.T(error.Message is "app.easyTier.missingCli" or "app.easyTier.untrustedCli"
                    ? error.Message : "app.easyTier.unavailable");
            }
            finally
            {
                if (!lifetime.IsCancellationRequested) refresh.IsEnabled = rpc.IsEnabled = true;
            }
        }
    }
}
