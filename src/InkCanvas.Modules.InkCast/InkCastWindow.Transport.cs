using System.Net;
using System.Net.NetworkInformation;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.InkCast;

internal sealed partial class InkCastWindow
{
    private readonly InkCastTransportRegistry _transports;
    private readonly ComboBox _routes = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _routeLabel = Label("");
    private readonly WrapPanel _peerSelection = new() { Spacing = 8, Visibility = Visibility.Collapsed };
    private InkCastTransportRegistry.Registration _transport;
    private InkCastTransportRoute _selectedPeer;

    private void BuildTransportOptions()
    {
        _routes.Header = Loc.T("app.easyTier.route");
        _routes.SelectionChanged += (_, _) =>
        {
            if (_routes.SelectedItem is not ComboBoxItem item) return;
            var transport = item.Tag as InkCastTransportRegistry.Registration;
            if (!ReferenceEquals(transport, _transport))
            {
                _transport = transport;
                _selectedPeer = null;
                _routeLabel.Text = "";
            }
            _addresses.Visibility = transport is null ? Visibility.Visible : Visibility.Collapsed;
            _peerSelection.Visibility = transport is null ? Visibility.Collapsed : Visibility.Visible;
        };
        _peerSelection.Children.Add(Command(Loc.T("app.easyTier.choosePeer"), ChooseTransportPeerAsync));
        _peerSelection.Children.Add(_routeLabel);
        _main.Children.Add(_routes);
        _main.Children.Add(_peerSelection);
        _transports.Changed += RefreshTransportOptions;
        RefreshTransportOptions();
    }

    private void RefreshTransportOptions()
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(RefreshTransportOptions);
            return;
        }
        if (_closed) return;
        string previousAddress = _addresses.SelectedItem as string;
        string[] addresses;
        try { addresses = InkCastSession.LocalAddresses(_transports.OwnsInterface).Select(ip => ip.ToString()).ToArray(); }
        catch (NetworkInformationException) { addresses = [IPAddress.Loopback.ToString()]; }
        _addresses.ItemsSource = addresses;
        _addresses.SelectedIndex = Math.Max(0, Array.IndexOf(addresses, previousAddress));
        var currentProvider = _transport;
        _routes.Items.Clear();
        _routes.Items.Add(new ComboBoxItem { Content = Loc.T("app.easyTier.lan") });
        foreach (var registration in _transports.Providers)
            _routes.Items.Add(new ComboBoxItem { Content = registration.Provider.Name, Tag = registration });
        var selected = _routes.Items.OfType<ComboBoxItem>().FirstOrDefault(item => ReferenceEquals(item.Tag, currentProvider));
        _routes.SelectedItem = selected ?? _routes.Items[0];
        _routes.Visibility = _transports.Providers.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task ChooseTransportPeerAsync()
    {
        if (_transport is not { } transport) return;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(transport.Lifetime);
        _cancel = cancellation;
        try
        {
            var peer = await transport.Provider.SelectRouteAsync(this, cancellation.Token);
            if (_closed || cancellation.IsCancellationRequested || !ReferenceEquals(transport, _transport) || peer is null) return;
            _selectedPeer = peer;
            _routeLabel.Text = $"{peer.Name} · {peer.Remote}";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally { _cancel = null; }
    }

    private bool TryPairEndpoint(out IPAddress local, out InkCastBoundRoute route)
    {
        route = null;
        if (_transport is null)
        {
            if (_addresses.SelectedItem is string text && IPAddress.TryParse(text, out local)) return true;
            throw new InvalidOperationException();
        }

        local = null;
        if (_selectedPeer is null)
        {
            _status.Text = Loc.T("app.easyTier.choosePeer");
            return false;
        }
        route = new(_selectedPeer.Local, _selectedPeer.Remote, _selectedPeer.IsCurrent, _transport.Lifetime);
        if (!InkCastSession.IsPrivate(route.Local) || !InkCastSession.IsPrivate(route.Remote) || route.Local.Equals(route.Remote)
            || !InkCastSession.RouteValid(route))
        {
            _status.Text = Loc.T("app.easyTier.routeLost");
            return false;
        }
        local = route.Local;
        return true;
    }
}
