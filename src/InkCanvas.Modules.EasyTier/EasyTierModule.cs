using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;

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
        var operationToken = lifetime.Token;
        var rpc = new NumberBox
        {
            Header = Loc.T("app.easyTier.rpcPort"), Value = _rpcPort, Minimum = 1024, Maximum = 65535,
            MinHeight = 44, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
        };
        var refresh = new Button { Content = Loc.T("app.easyTier.refreshPeers"), MinHeight = 44, VerticalAlignment = VerticalAlignment.Bottom };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var peers = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 340, Visibility = Visibility.Collapsed };
        var import = new Button { Content = Loc.T("app.easyTier.importCli"), MinHeight = 44 };
        var release = new HyperlinkButton
        {
            Content = Loc.T("app.easyTier.cliReleaseLink", EasyTierPeers.Version), MinHeight = 44,
            NavigateUri = new Uri($"https://github.com/EasyTier/EasyTier/releases/tag/v{EasyTierPeers.Version}"),
        };
        var setup = new StackPanel { Spacing = 8, Visibility = Visibility.Collapsed, Children =
        {
            new TextBlock { Text = Loc.T("app.easyTier.cliSetupHint"), TextWrapping = TextWrapping.Wrap },
            new WrapPanel { Spacing = 8, Children = { release, import } },
        } };
        var layout = new StackPanel { Spacing = 12, Children =
        {
            new TextBlock { Text = Loc.T("app.easyTier.peerHint"), TextWrapping = TextWrapping.Wrap },
            new WrapPanel { Spacing = 8, Children = { rpc, refresh } },
            peers,
            status,
            setup,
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
        peers.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = refresh.IsEnabled && peers.SelectedItem is not null;
        refresh.Click += async (_, _) => await RefreshAsync();
        import.Click += async (_, _) => await ImportCliAsync();
        layout.Loaded += async (_, _) => await RefreshAsync();
        ContentDialogResult result;
        try { result = await dialog.ShowAsync().AsTask().WaitAsync(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (dialog.IsLoaded) dialog.Hide();
            throw;
        }
        finally { lifetime.Cancel(); }
        token.ThrowIfCancellationRequested();
        return result == ContentDialogResult.Primary && selected is not null
            ? new(selected.Device, selected.Local, selected.Remote, () => EasyTierPeers.RouteValid(selected))
            : null;

        async Task RefreshAsync()
        {
            if (operationToken.IsCancellationRequested || !refresh.IsEnabled) return;
            SetBusy(true);
            peers.Items.Clear();
            peers.Visibility = Visibility.Collapsed;
            setup.Visibility = Visibility.Collapsed;
            status.Text = "";
            if (rpc.Value is >= 1024 and <= 65535) _rpcPort = (int)rpc.Value;
            try
            {
                var available = await EasyTierPeers.DiscoverAsync(_rpcPort, operationToken);
                if (operationToken.IsCancellationRequested) return;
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
                if (peers.Items.Count > 0) peers.Visibility = Visibility.Visible;
                else ShowSetup("app.easyTier.noPeers");
            }
            catch (OperationCanceledException) when (operationToken.IsCancellationRequested) { }
            catch (OperationCanceledException) { ShowSetup("app.easyTier.unavailable"); }
            catch (InvalidOperationException error)
            {
                ShowSetup(error.Message is "app.easyTier.missingCli" or "app.easyTier.untrustedCli"
                    ? error.Message : "app.easyTier.unavailable");
            }
            finally
            {
                if (!operationToken.IsCancellationRequested) SetBusy(false);
            }
        }

        async Task ImportCliAsync()
        {
            if (operationToken.IsCancellationRequested || !import.IsEnabled) return;
            SetBusy(true);
            try
            {
                var picker = new FileOpenPicker();
                picker.FileTypeFilter.Add(".zip");
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(owner));
                var file = await picker.PickSingleFileAsync().AsTask(operationToken);
                if (file is null || operationToken.IsCancellationRequested) return;

                status.Text = Loc.T("app.easyTier.importingCli");
                await EasyTierCliInstaller.ImportAsync(file.Path, EasyTierCliInstaller.InstallationDirectory, operationToken);
                if (operationToken.IsCancellationRequested) return;
                status.Text = Loc.T("app.easyTier.importedCli");
                setup.Visibility = Visibility.Collapsed;
            }
            catch (OperationCanceledException) when (operationToken.IsCancellationRequested) { }
            catch (Exception error) when (error is COMException or OperationCanceledException or InvalidOperationException
                or UnauthorizedAccessException)
            {
                if (operationToken.IsCancellationRequested) return;
                status.Text = (error as InvalidOperationException)?.Message switch
                {
                    EasyTierCliInstaller.InvalidArchive => Loc.T(EasyTierCliInstaller.InvalidArchive),
                    EasyTierCliInstaller.Conflict => Loc.T(EasyTierCliInstaller.Conflict, EasyTierCliInstaller.InstallationDirectory),
                    _ => Loc.T(EasyTierCliInstaller.ImportFailed),
                };
            }
            finally
            {
                if (!operationToken.IsCancellationRequested) SetBusy(false);
            }
        }

        void ShowSetup(string statusKey)
        {
            if (operationToken.IsCancellationRequested) return;
            status.Text = Loc.T(statusKey);
            setup.Visibility = Visibility.Visible;
        }

        void SetBusy(bool busy)
        {
            refresh.IsEnabled = rpc.IsEnabled = import.IsEnabled = !busy;
            dialog.IsPrimaryButtonEnabled = !busy && peers.SelectedItem is not null;
        }
    }
}
