using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.AiAssistant.Providers;

internal sealed class AiConnectionSettingsView : Grid
{
    private readonly AiConnectionStore _store;
    private readonly ComboBox _connections = new() { PlaceholderText = Loc.T("modules.ai.connectionSettings.selectSavedConnection"), HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 0 };
    private readonly NavigationView _navigation = new()
    {
        IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed, IsSettingsVisible = false,
        IsTitleBarAutoPaddingEnabled = false, OpenPaneLength = 168, CompactPaneLength = 48,
        ExpandedModeThresholdWidth = 700, CompactModeThresholdWidth = 460,
    };
    private readonly StackPanel _presets = new() { Spacing = 8 };
    private readonly StackPanel _apiPage = new() { Spacing = 12 };
    private readonly StackPanel _modelsPage = new() { Spacing = 12 };
    private readonly StackPanel _capabilitiesPage = new() { Spacing = 12 };
    private readonly StackPanel _savedConnection = new() { Spacing = 8 };
    private readonly TextBox _presetSearch = new() { PlaceholderText = Loc.T("modules.ai.connectionSettings.searchProviders"), MaxLength = 100 };
    private readonly Grid _presetCards = new() { ColumnSpacing = 8, RowSpacing = 6 };
    private readonly ContentControl _provider = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly HyperlinkButton _documentation = new() { Content = Loc.T("modules.ai.connectionSettings.apiDocs") };
    private readonly ComboBox _format = new() { Header = Loc.T("modules.ai.connectionSettings.apiFormat"), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _name = new() { Header = Loc.T("modules.ai.connectionSettings.connectionName"), MaxLength = 96 };
    private readonly TextBox _address = new() { Header = Loc.T("modules.ai.connectionSettings.apiUrl"), PlaceholderText = "https://gateway.example/v1" };
    private readonly TextBox _modelsAddress = new() { Header = Loc.T("modules.ai.connectionSettings.modelListUrl"), PlaceholderText = Loc.T("modules.ai.connectionSettings.modelListUrlHint") };
    private readonly PasswordBox _key = new() { Header = "API Key", PasswordRevealMode = PasswordRevealMode.Peek };
    private readonly AutoSuggestBox _model = new() { Header = Loc.T("modules.ai.connectionSettings.currentModel"), TextMemberPath = nameof(AiModel.Id), MaxSuggestionListHeight = 240,
        PlaceholderText = Loc.T("modules.ai.connectionSettings.modelSearchPlaceholder") };
    private readonly StackPanel _modelRows = new() { Spacing = 4 };
    private readonly ToggleSwitch _images = new() { Header = Loc.T("modules.ai.connectionSettings.imageInput"), OnContent = Loc.T("modules.ai.connectionSettings.sendImages"), OffContent = Loc.T("modules.ai.connectionSettings.fallbackToText") };
    private readonly ToggleSwitch _files = new() { Header = Loc.T("modules.ai.connectionSettings.pdfInput"), OnContent = Loc.T("modules.ai.connectionSettings.sendPdf"), OffContent = Loc.T("modules.ai.connectionSettings.extractTextOnly") };
    private readonly ComboBox _reasoning = new() { Header = Loc.T("modules.ai.connectionSettings.reasoningSupport"), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ToggleSwitch _search = new() { Header = Loc.T("modules.ai.connectionSettings.webSearch"), OnContent = Loc.T("modules.ai.connectionSettings.enable"), OffContent = Loc.T("modules.ai.connectionSettings.disable") };
    private readonly NumberBox _maxTokens = new() { Header = Loc.T("modules.ai.connectionSettings.maxOutputTokens"), Minimum = 256, Maximum = 131072,
        Value = 8192, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
    private readonly InfoBar _status = new() { IsClosable = true };
    private readonly Button _fetch = AssistantWindow.IconButton(Loc.T("modules.ai.connectionSettings.fetchModels"), Symbol.Download);
    private readonly Button _test = new() { Content = Loc.T("modules.ai.connectionSettings.testConnection"), MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _save = new() { Content = Loc.T("modules.ai.connectionSettings.saveAndUse"), MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _delete = new() { Content = Loc.T("modules.ai.connectionSettings.deleteConnection"), MinHeight = 40 };
    private readonly TextBlock _active = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13, Opacity = .78 };
    private readonly List<AiModel> _savedModels = new();
    private IReadOnlyList<AiModel> _discovered = Array.Empty<AiModel>();
    private CancellationTokenSource _request;
    private AiConnection _editing;
    private readonly List<(NavigationViewItem Item, ScrollViewer View, FrameworkElement Body, TextBlock Empty)> _pages = new();
    private bool _loading;
    private int _generation;
    public AiConnectionSettingsView(AiConnectionStore store)
    {
        _store = store;
        RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        foreach (var format in Enum.GetValues<AiApiFormat>()) _format.Items.Add(AiProviderCatalog.FormatName(format));
        foreach (string label in new[] { Loc.T("modules.ai.connectionSettings.autoDetect"), Loc.T("modules.ai.connectionSettings.supported"), Loc.T("modules.ai.connectionSettings.unsupported") }) _reasoning.Items.Add(label);
        var supplierPage = new StackPanel { Spacing = 14 };
        _savedConnection.Children.Add(Heading(Loc.T("modules.ai.connectionSettings.savedConnections")));
        _savedConnection.Children.Add(Row(_connections, _delete));
        supplierPage.Children.Add(_savedConnection);
        supplierPage.Children.Add(_presets);
        BuildPresets();
        BuildPages();

        var pageHost = new Grid();
        RegisterPage(Loc.T("modules.ai.connectionSettings.provider"), Symbol.Contact, supplierPage);
        RegisterPage(Loc.T("modules.ai.connectionSettings.apiAndAuth"), Symbol.Permissions, _apiPage);
        RegisterPage(Loc.T("modules.ai.connectionSettings.model"), Symbol.List, _modelsPage);
        RegisterPage(Loc.T("modules.ai.connectionSettings.capabilities"), Symbol.Setting, _capabilitiesPage);
        _navigation.Content = pageHost;
        _navigation.SelectionChanged += (_, _) => UpdatePage();
        Children.Add(_navigation);
        var footer = new StackPanel { Spacing = 8, Padding = new Thickness(20, 6, 20, 16) };
        footer.Children.Add(_status);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(_test); actions.Children.Add(_save);
        footer.Children.Add(Row(_active, actions));
        Grid.SetRow(footer, 1);
        Children.Add(footer);

        SetNames();
        RenderPresets();
        if ((_store.Active ?? _store.State.Connections.FirstOrDefault()) is { } saved) Load(saved);
        else SetBusy(false);
        RefreshConnections();
        SelectPage(0);

        _connections.SelectionChanged += (_, _) =>
        {
            if (_loading || _connections.SelectedItem is not ComboBoxItem { Tag: string id }) return;
            if (_store.State.Connections.FirstOrDefault(connection => connection.Id == id) is { } connection)
            {
                Load(connection);
                SelectPage(1);
            }
        };
        _format.SelectionChanged += (_, _) => { InvalidateDiscovery(); UpdateSearch(); };
        _address.TextChanged += (_, _) => InvalidateDiscovery();
        _modelsAddress.TextChanged += (_, _) => InvalidateDiscovery();
        _key.PasswordChanged += (_, _) => InvalidateDiscovery();
        _model.TextChanged += (_, args) =>
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput) SuggestModels(_model.Text);
        };
        Loaded += (_, _) => { _store.Changed += RefreshConnections; RefreshConnections(); };
        Unloaded += (_, _) => { _store.Changed -= RefreshConnections; CancelRequest(); };

        void RegisterPage(string name, Symbol symbol, FrameworkElement body)
        {
            var item = new NavigationViewItem { Content = name, Icon = new SymbolIcon(symbol) };
            var empty = new TextBlock { Text = Loc.T("modules.ai.connectionSettings.selectProviderFirst"), TextWrapping = TextWrapping.Wrap };
            var panel = new StackPanel { Spacing = 12, MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(20, 8, 20, 24), Children = { empty, body } };
            var scroll = new ScrollViewer { Content = panel, HorizontalScrollMode = ScrollMode.Disabled,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _navigation.MenuItems.Add(item);
            _pages.Add((item, scroll, body, empty));
            pageHost.Children.Add(scroll);
        }
    }

    private void SelectPage(int index)
    {
        _navigation.SelectedItem = _pages[index].Item;
        UpdatePage();
    }

    private void UpdatePage()
    {
        for (int i = 0; i < _pages.Count; i++)
        {
            var (item, view, body, empty) = _pages[i];
            view.Visibility = Equals(_navigation.SelectedItem, item) ? Visibility.Visible : Visibility.Collapsed;
            bool needsConnection = i > 0 && _editing is null;
            empty.Visibility = needsConnection ? Visibility.Visible : Visibility.Collapsed;
            body.Visibility = needsConnection ? Visibility.Collapsed : Visibility.Visible;
        }
        _navigation.Header = new TextBlock { Text = (_navigation.SelectedItem as NavigationViewItem)?.Content?.ToString(),
            FontSize = 26, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    }

    private void BuildPresets()
    {
        _presets.Children.Add(Heading(Loc.T("modules.ai.connectionSettings.addFromPreset")));
        _presetCards.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        _presetCards.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var custom = new Button { Content = Loc.T("modules.ai.connectionSettings.useCustomApi"), MinHeight = 40 };
        AutomationProperties.SetName(custom, Loc.T("modules.ai.connectionSettings.useCustomApi"));
        custom.Click += (_, _) => BeginConnection(AiProviderCatalog.Presets.Single(provider => provider.Id == "custom"));
        _presetSearch.MinHeight = 40;
        _presets.Children.Add(Row(_presetSearch, custom));
        _presets.Children.Add(_presetCards);
        _presetSearch.TextChanged += (_, _) => RenderPresets();
    }

    private void RenderPresets()
    {
        _presetCards.Children.Clear();
        _presetCards.RowDefinitions.Clear();
        string query = _presetSearch.Text.Trim();
        int index = 0;
        foreach (var preset in AiProviderCatalog.Presets.Where(item => item.Id != "custom"
            && (item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || item.Id.Contains(query, StringComparison.OrdinalIgnoreCase))))
        {
            var card = new Button { Content = ProviderIcon.Label(preset.Icon, preset.Name), HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left, MinHeight = 48, Padding = new Thickness(8, 4, 8, 4), CornerRadius = new CornerRadius(8) };
            AutomationProperties.SetName(card, Loc.T("modules.ai.connectionSettings.usePresetPrefix") + preset.Name);
            card.Click += (_, _) => BeginConnection(preset);
            if (index % 2 == 0) _presetCards.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Grid.SetRow(card, index / 2); Grid.SetColumn(card, index % 2);
            _presetCards.Children.Add(card);
            index++;
        }
        if (index == 0) _presetCards.Children.Add(new TextBlock { Text = Loc.T("modules.ai.connectionSettings.noMatchingProvider"), TextWrapping = TextWrapping.Wrap, Opacity = .78 });
    }

    private void BuildPages()
    {
        foreach (var control in new FrameworkElement[] { _provider, _name, _address, _format, _key, _modelsAddress, _documentation })
            _apiPage.Children.Add(control);
        var next = new Button { Content = Loc.T("modules.ai.connectionSettings.selectModel"), MinHeight = 40 };
        next.Click += (_, _) => SelectPage(2);
        _apiPage.Children.Add(next);
        _modelsPage.Children.Add(Row(_model, _fetch));
        var add = new Button { Content = Loc.T("modules.ai.connectionSettings.addToModels"), MinHeight = 40 };
        AutomationProperties.SetName(add, Loc.T("modules.ai.connectionSettings.addCurrentModel"));
        add.Click += (_, _) => Execute(() =>
        {
            RememberModel(_model.Text.Trim());
            RenderSavedModels();
            Report(Loc.T("modules.ai.connectionSettings.modelAdded"), false);
        });
        _modelsPage.Children.Add(add);
        _modelsPage.Children.Add(_modelRows);
        _capabilitiesPage.Children.Add(new TextBlock { Text = Loc.T("modules.ai.connectionSettings.sharedSettings"), Opacity = .78, TextWrapping = TextWrapping.Wrap });
        foreach (var control in new FrameworkElement[] { _maxTokens, _images, _files, _reasoning, _search })
            _capabilitiesPage.Children.Add(control);
        _save.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        _fetch.Click += async (_, _) => await RequestAsync(fetch: true);
        _test.Click += async (_, _) => await RequestAsync(fetch: false);
        _save.Click += (_, _) => Execute(() =>
        {
            string id = _model.Text.Trim();
            if (id.Length == 0 && _savedModels.Count == 1) id = _savedModels[0].Id;
            RememberModel(id);
            _store.Save(Read() with { Model = id, SavedModels = _savedModels.ToArray() }, _key.Password);
            Load(_store.Active);
            RefreshConnections();
            Report(Loc.T("modules.ai.connectionSettings.savedNextMessage"), false);
        });
        _delete.Click += async (_, _) =>
        {
            if (_editing is null || !_store.State.Connections.Any(connection => connection.Id == _editing.Id)) return;
            string id = _editing.Id;
            var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = Loc.T("modules.ai.connectionSettings.deleteAiConnection"),
                Content = Loc.T("modules.ai.connectionSettings.deleteConfirm"), PrimaryButtonText = Loc.T("modules.ai.connectionSettings.delete"), CloseButtonText = Loc.T("modules.ai.connectionSettings.cancel"),
                DefaultButton = ContentDialogButton.Close };
            LocalizedTypography.Apply(dialog);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            Execute(() =>
            {
                _store.Delete(id);
                if (_store.State.Connections.FirstOrDefault() is { } next) Load(_store.Active ?? next);
                else
                {
                    _editing = null;
                    _key.Password = "";
                    _savedConnection.Visibility = Visibility.Collapsed;
                    SetBusy(false);
                    UpdatePage();
                }
                RefreshConnections();
                Report(Loc.T("modules.ai.connectionSettings.connectionDeleted"), false);
            });
        };
    }

    private void BeginConnection(AiProviderPreset preset)
    {
        Load(preset.Create());
        RefreshConnections();
        SelectPage(1);
        _key.Focus(FocusState.Programmatic);
    }

    private void Load(AiConnection connection)
    {
        CancelRequest();
        _loading = true;
        _status.IsOpen = false;
        _editing = connection;
        _discovered = Array.Empty<AiModel>();
        _savedModels.Clear();
        _savedModels.AddRange(connection.ModelChoices());
        try
        {
            var preset = AiProviderCatalog.Presets.FirstOrDefault(item => item.Id == connection.Provider);
            _provider.Content = ProviderIcon.Label(preset?.Icon ?? "newapi", preset?.Name ?? connection.Name);
            _documentation.NavigateUri = Uri.TryCreate(preset?.Documentation, UriKind.Absolute, out var link) ? link : null;
            _documentation.Visibility = _documentation.NavigateUri is null ? Visibility.Collapsed : Visibility.Visible;
            _name.Text = connection.Name; _address.Text = connection.BaseUrl; _modelsAddress.Text = connection.ModelsUrl;
            _format.SelectedIndex = (int)connection.Format;
            _model.Text = connection.Model;
            _model.IsSuggestionListOpen = false;
            RenderSavedModels();
            _maxTokens.Value = connection.MaxOutputTokens; _images.IsOn = connection.SendImages; _files.IsOn = connection.SendFiles;
            _reasoning.SelectedIndex = connection.Reasoning switch { "supported" => 1, "unsupported" => 2, _ => 0 };
            _search.IsOn = connection.Search; UpdateSearch();
            _key.Password = _store.Key(connection.Id);
        }
        catch (System.Runtime.InteropServices.COMException) { _key.Password = ""; Report(Loc.T("modules.ai.connectionSettings.credentialsUnreadable"), true); }
        finally { _loading = false; SetBusy(false); UpdatePage(); }
    }

    private AiConnection Read() => _editing with { Name = _name.Text.Trim(), BaseUrl = _address.Text.Trim(),
        ModelsUrl = _modelsAddress.Text.Trim(), Format = (AiApiFormat)_format.SelectedIndex,
        Model = _model.Text.Trim(), Search = _search.IsOn, SendImages = _images.IsOn, SendFiles = _files.IsOn,
        Reasoning = _reasoning.SelectedIndex switch { 1 => "supported", 2 => "unsupported", _ => "auto" },
        MaxOutputTokens = double.IsFinite(_maxTokens.Value) ? (int)_maxTokens.Value : 8192 };

    private void RememberModel(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 512) throw new ArgumentException(Loc.T("modules.ai.connectionSettings.selectValidModel"));
        if (_savedModels.Any(model => model.Id == id)) return;
        _savedModels.Add(_discovered.FirstOrDefault(model => model.Id == id) ?? new(id, id));
    }

    private void SuggestModels(string query)
    {
        _model.ItemsSource = _savedModels.Concat(_discovered).DistinctBy(model => model.Id)
            .Where(model => model.Label.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)).Take(80).ToArray();
    }

    private void RenderSavedModels()
    {
        _modelRows.Children.Clear();
        if (_savedModels.Count > 0) _modelRows.Children.Add(Heading(Loc.T("modules.ai.connectionSettings.availableModels")));
        foreach (var model in _savedModels)
        {
            var pick = new Button { Content = new TextBlock { Text = model.Label, TextTrimming = TextTrimming.CharacterEllipsis },
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, MinHeight = 40 };
            AutomationProperties.SetName(pick, Loc.T("modules.ai.connectionSettings.useModelPrefix") + model.Id);
            pick.Click += (_, _) => _model.Text = model.Id;
            var remove = AssistantWindow.IconButton(Loc.T("modules.ai.connectionSettings.removeModelPrefix") + model.Id, Symbol.Cancel);
            remove.Click += (_, _) =>
            {
                _savedModels.Remove(model);
                if (_model.Text == model.Id) _model.Text = _savedModels.FirstOrDefault()?.Id ?? "";
                RenderSavedModels();
            };
            _modelRows.Children.Add(Row(pick, remove));
        }
        SuggestModels("");
    }

    private void UpdateSearch()
    {
        if (_editing is null || _format.SelectedIndex < 0) return;
        bool available = AiProviderCatalog.SupportsSearch(Read());
        _search.IsEnabled = available;
        if (!available) _search.IsOn = false;
        AssistantWindow.SetToolTip(_search, available ? Loc.T("modules.ai.connectionSettings.webSearchProviderInfo") : Loc.T("modules.ai.connectionSettings.webSearchUnsupported"));
    }

    private void RefreshConnections()
    {
        var state = _store.State;
        bool loading = _loading;
        _loading = true;
        try
        {
            _connections.Items.Clear();
            foreach (var connection in state.Connections)
            {
                string icon = AiProviderCatalog.Presets.FirstOrDefault(provider => provider.Id == connection.Provider)?.Icon ?? "newapi";
                var item = new ComboBoxItem { Tag = connection.Id, Content = ProviderIcon.Label(icon, connection.Name) };
                _connections.Items.Add(item);
                if (connection.Id == _editing?.Id) _connections.SelectedItem = item;
            }
            _connections.IsEnabled = state.Connections.Count > 0;
            _savedConnection.Visibility = state.Connections.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            _delete.IsEnabled = _connections.SelectedItem is not null;
            var active = state.Connections.FirstOrDefault(connection => connection.Id == state.ActiveId);
            if (active is not null && active.Id == _editing?.Id && _model.Text == _editing.Model && active.Model != _editing.Model)
            {
                _model.Text = active.Model;
                _editing = _editing with { Model = active.Model };
            }
            _active.Text = active is null ? Loc.T("modules.ai.connectionSettings.noModelSelected") : Loc.T("modules.ai.connectionSettings.currentUsing", active.Name, active.Model);
        }
        finally { _loading = loading; }
    }

    private void InvalidateDiscovery()
    {
        if (_loading || _editing is null) return;
        CancelRequest();
        _discovered = Array.Empty<AiModel>();
        _model.IsSuggestionListOpen = false;
        SuggestModels("");
        _status.IsOpen = false;
    }

    private void CancelRequest()
    {
        _generation++;
        _request?.Cancel();
        SetBusy(false);
    }

    private async Task RequestAsync(bool fetch)
    {
        _request?.Cancel();
        using var cancellation = new CancellationTokenSource();
        _request = cancellation;
        int generation = ++_generation;
        SetBusy(true);
        Report(fetch ? Loc.T("modules.ai.connectionSettings.fetchingModels") : Loc.T("modules.ai.connectionSettings.testingConnection"), false);
        try
        {
            var connection = Read();
            using var client = new AiProviderClient();
            if (fetch)
            {
                var models = await client.ModelsAsync(connection, _key.Password, cancellation.Token);
                if (generation != _generation) return;
                _discovered = models;
                SuggestModels("");
                if (ReferenceEquals(_navigation.SelectedItem, _pages[2].Item))
                {
                    _model.Focus(FocusState.Programmatic);
                    _model.IsSuggestionListOpen = true;
                }
                Report(Loc.T("modules.ai.connectionSettings.modelsFound", models.Count), false);
            }
            else
            {
                await client.CompleteAsync(connection with { Search = false, MaxOutputTokens = 256 }, _key.Password,
                    new("Reply briefly.", "Reply OK.", Array.Empty<Core.AiAssistant.AssistantMessage>(), Array.Empty<string>()), cancellation.Token);
                if (generation == _generation) Report(Loc.T("modules.ai.connectionSettings.testSuccess"), false);
            }
        }
        catch (OperationCanceledException) { if (generation == _generation) Report(Loc.T("modules.ai.connectionSettings.testTimeout"), true); }
        catch (Exception error)
        {
            if (generation == _generation) Report(error is HttpRequestException or InvalidDataException or ArgumentException
                ? error.Message : Loc.T("modules.ai.connectionSettings.testFailed"), true);
        }
        finally { if (generation == _generation) SetBusy(false); if (ReferenceEquals(_request, cancellation)) _request = null; }
    }

    private void SetBusy(bool busy) { _fetch.IsEnabled = _test.IsEnabled = _save.IsEnabled = !busy && _editing is not null; }
    private void Execute(Action action)
    {
        try { action(); }
        catch (Exception error) { Report(error is ArgumentException ? error.Message : Loc.T("modules.ai.connectionSettings.saveConnectionFailed"), true); }
    }
    private void Report(string message, bool error)
    { _status.Message = message; _status.Severity = error ? InfoBarSeverity.Error : InfoBarSeverity.Informational; _status.IsOpen = true; }

    private static Grid Row(FrameworkElement content, FrameworkElement action)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        action.VerticalAlignment = VerticalAlignment.Bottom;
        row.Children.Add(content);
        Grid.SetColumn(action, 1); row.Children.Add(action);
        return row;
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };

    private void SetNames()
    {
        foreach (var (control, name) in new (DependencyObject, string)[] { (_connections, Loc.T("modules.ai.connectionSettings.savedConnectionName")), (_presetSearch, Loc.T("modules.ai.connectionSettings.searchProviders")),
            (_name, Loc.T("modules.ai.connectionSettings.connectionName")), (_address, Loc.T("modules.ai.connectionSettings.apiUrl")), (_modelsAddress, Loc.T("modules.ai.connectionSettings.modelListUrl")), (_format, Loc.T("modules.ai.connectionSettings.apiFormat")),
            (_key, "API Key"), (_model, Loc.T("modules.ai.connectionSettings.model")), (_fetch, Loc.T("modules.ai.connectionSettings.fetchModels")), (_test, Loc.T("modules.ai.connectionSettings.testConnection")), (_save, Loc.T("modules.ai.connectionSettings.saveAndUse")),
            (_delete, Loc.T("modules.ai.connectionSettings.deleteConnection")), (_images, Loc.T("modules.ai.connectionSettings.sendScreenshots")), (_search, Loc.T("modules.ai.connectionSettings.webSearch")) }) AutomationProperties.SetName(control, name);
    }
}

