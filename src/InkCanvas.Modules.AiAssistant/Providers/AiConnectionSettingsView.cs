using InkCanvas.Controls.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.AiAssistant.Providers;

internal sealed class AiConnectionSettingsView : Grid
{
    private readonly AiConnectionStore _store;
    private readonly ComboBox _connections = new() { PlaceholderText = "选择已保存的连接", HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 0 };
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
    private readonly TextBox _presetSearch = new() { PlaceholderText = "搜索供应商", MaxLength = 100 };
    private readonly Grid _presetCards = new() { ColumnSpacing = 8, RowSpacing = 6 };
    private readonly ContentControl _provider = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly HyperlinkButton _documentation = new() { Content = "API 文档" };
    private readonly ComboBox _format = new() { Header = "API 格式", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _name = new() { Header = "连接名称", MaxLength = 96 };
    private readonly TextBox _address = new() { Header = "API 地址", PlaceholderText = "https://gateway.example/v1" };
    private readonly TextBox _modelsAddress = new() { Header = "模型列表地址", PlaceholderText = "留空时使用 API 地址下的 /models" };
    private readonly PasswordBox _key = new() { Header = "API Key", PasswordRevealMode = PasswordRevealMode.Peek };
    private readonly AutoSuggestBox _model = new() { Header = "当前模型", TextMemberPath = nameof(AiModel.Id), MaxSuggestionListHeight = 240,
        PlaceholderText = "搜索模型，或输入完整模型 ID" };
    private readonly StackPanel _modelRows = new() { Spacing = 4 };
    private readonly ToggleSwitch _images = new() { Header = "模型支持图片输入", OnContent = "发送图片附件", OffContent = "回退为文字" };
    private readonly ToggleSwitch _files = new() { Header = "模型支持 PDF 文件输入", OnContent = "发送 PDF 原文", OffContent = "仅提取可读文字" };
    private readonly ComboBox _reasoning = new() { Header = "模型思考参数支持", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ToggleSwitch _search = new() { Header = "联网搜索", OnContent = "启用", OffContent = "关闭" };
    private readonly NumberBox _maxTokens = new() { Header = "最大输出 Token", Minimum = 256, Maximum = 131072,
        Value = 8192, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
    private readonly InfoBar _status = new() { IsClosable = true };
    private readonly Button _fetch = AssistantWindow.IconButton("获取模型列表", Symbol.Download);
    private readonly Button _test = new() { Content = "测试连接", MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _save = new() { Content = "保存并使用", MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _delete = new() { Content = "删除连接", MinHeight = 40 };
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
        foreach (string label in new[] { "自动识别", "支持", "不支持" }) _reasoning.Items.Add(label);
        var supplierPage = new StackPanel { Spacing = 14 };
        _savedConnection.Children.Add(Heading("已保存的连接"));
        _savedConnection.Children.Add(Row(_connections, _delete));
        supplierPage.Children.Add(_savedConnection);
        supplierPage.Children.Add(_presets);
        BuildPresets();
        BuildPages();

        var pageHost = new Grid();
        RegisterPage("供应商", Symbol.Contact, supplierPage);
        RegisterPage("API 与认证", Symbol.Permissions, _apiPage);
        RegisterPage("模型", Symbol.List, _modelsPage);
        RegisterPage("能力设置", Symbol.Setting, _capabilitiesPage);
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
            var empty = new TextBlock { Text = "请先在「供应商」选择一条连接或预设。", TextWrapping = TextWrapping.Wrap };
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
        _presets.Children.Add(Heading("从预设添加"));
        _presetCards.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        _presetCards.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var custom = new Button { Content = "使用自定义 API 地址", MinHeight = 40 };
        AutomationProperties.SetName(custom, "使用自定义 API 地址");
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
            AutomationProperties.SetName(card, "使用预设 " + preset.Name);
            card.Click += (_, _) => BeginConnection(preset);
            if (index % 2 == 0) _presetCards.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Grid.SetRow(card, index / 2); Grid.SetColumn(card, index % 2);
            _presetCards.Children.Add(card);
            index++;
        }
        if (index == 0) _presetCards.Children.Add(new TextBlock { Text = "未找到匹配的供应商", TextWrapping = TextWrapping.Wrap, Opacity = .78 });
    }

    private void BuildPages()
    {
        foreach (var control in new FrameworkElement[] { _provider, _name, _address, _format, _key, _modelsAddress, _documentation })
            _apiPage.Children.Add(control);
        var next = new Button { Content = "选择模型", MinHeight = 40 };
        next.Click += (_, _) => SelectPage(2);
        _apiPage.Children.Add(next);
        _modelsPage.Children.Add(Row(_model, _fetch));
        var add = new Button { Content = "加入可选模型", MinHeight = 40 };
        AutomationProperties.SetName(add, "将当前模型加入列表");
        add.Click += (_, _) => Execute(() =>
        {
            RememberModel(_model.Text.Trim());
            RenderSavedModels();
            Report("模型已加入此连接的可选列表。", false);
        });
        _modelsPage.Children.Add(add);
        _modelsPage.Children.Add(_modelRows);
        _capabilitiesPage.Children.Add(new TextBlock { Text = "此连接下的模型共用这些设置。", Opacity = .78, TextWrapping = TextWrapping.Wrap });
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
            Report("已保存。下一条消息将使用所选模型。", false);
        });
        _delete.Click += async (_, _) =>
        {
            if (_editing is null || !_store.State.Connections.Any(connection => connection.Id == _editing.Id)) return;
            string id = _editing.Id;
            var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "删除 AI 连接",
                Content = "删除此连接、关联模型及其 API Key？", PrimaryButtonText = "删除", CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close };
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
                Report("连接已删除。", false);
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
        catch (System.Runtime.InteropServices.COMException) { _key.Password = ""; Report("无法读取凭据，请重新输入 API Key 后保存。", true); }
        finally { _loading = false; SetBusy(false); UpdatePage(); }
    }

    private AiConnection Read() => _editing with { Name = _name.Text.Trim(), BaseUrl = _address.Text.Trim(),
        ModelsUrl = _modelsAddress.Text.Trim(), Format = (AiApiFormat)_format.SelectedIndex,
        Model = _model.Text.Trim(), Search = _search.IsOn, SendImages = _images.IsOn, SendFiles = _files.IsOn,
        Reasoning = _reasoning.SelectedIndex switch { 1 => "supported", 2 => "unsupported", _ => "auto" },
        MaxOutputTokens = double.IsFinite(_maxTokens.Value) ? (int)_maxTokens.Value : 8192 };

    private void RememberModel(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 512) throw new ArgumentException("请选择模型，或输入有效的模型 ID。");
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
        if (_savedModels.Count > 0) _modelRows.Children.Add(Heading("此连接的可选模型"));
        foreach (var model in _savedModels)
        {
            var pick = new Button { Content = new TextBlock { Text = model.Label, TextTrimming = TextTrimming.CharacterEllipsis },
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, MinHeight = 40 };
            AutomationProperties.SetName(pick, "使用模型 " + model.Id);
            pick.Click += (_, _) => _model.Text = model.Id;
            var remove = AssistantWindow.IconButton("移除模型 " + model.Id, Symbol.Cancel);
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
        ToolTipService.SetToolTip(_search, available ? "由供应商执行联网检索，结果取决于所选模型。" : "此供应商与协议组合尚未配置联网搜索参数。");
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
            _active.Text = active is null ? "尚未选择模型" : $"当前使用  {active.Name} · {active.Model}";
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
        Report(fetch ? "正在获取模型列表…" : "正在测试连接…", false);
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
                Report($"找到 {models.Count} 个模型。可搜索后选取，或手动填写模型 ID。", false);
            }
            else
            {
                await client.CompleteAsync(connection with { Search = false, MaxOutputTokens = 256 }, _key.Password,
                    new("Reply briefly.", "Reply OK.", Array.Empty<Core.AiAssistant.AssistantMessage>(), Array.Empty<string>()), cancellation.Token);
                if (generation == _generation) Report("连接与模型调用成功。", false);
            }
        }
        catch (OperationCanceledException) { if (generation == _generation) Report("连接超时，请重试。", true); }
        catch (Exception error)
        {
            if (generation == _generation) Report(error is HttpRequestException or InvalidDataException or ArgumentException
                ? error.Message : "连接失败，请检查接口、模型和 API Key。", true);
        }
        finally { if (generation == _generation) SetBusy(false); if (ReferenceEquals(_request, cancellation)) _request = null; }
    }

    private void SetBusy(bool busy) { _fetch.IsEnabled = _test.IsEnabled = _save.IsEnabled = !busy && _editing is not null; }
    private void Execute(Action action)
    {
        try { action(); }
        catch (Exception error) { Report(error is ArgumentException ? error.Message : "无法保存连接，请检查配置目录和 Windows 凭据管理器。", true); }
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
        foreach (var (control, name) in new (DependencyObject, string)[] { (_connections, "已保存连接"), (_presetSearch, "搜索供应商"),
            (_name, "连接名称"), (_address, "API 地址"), (_modelsAddress, "模型列表地址"), (_format, "API 格式"),
            (_key, "API Key"), (_model, "模型"), (_fetch, "获取模型列表"), (_test, "测试连接"), (_save, "保存并使用"),
            (_delete, "删除连接"), (_images, "发送截图给模型"), (_search, "联网搜索") }) AutomationProperties.SetName(control, name);
    }
}
