using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace InkCanvas.Modules.AiAssistant;

public sealed partial class AssistantWindow
{
    private const double WideWindowWidth = 880;
    private readonly ColumnDefinition _historyColumn = new() { Width = new GridLength(0) };
    private readonly Button _compactCreate = IconButton(Loc.T("modules.ai.historyPanel.newConversation"), Symbol.Add);
    private readonly Button _historyToggle = IconButton(Loc.T("modules.ai.historyPanel.collapse"), Symbol.ClosePane);
    private readonly TextBlock _chatTitle = new() { VerticalAlignment = VerticalAlignment.Center,
        FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private Grid _wideChatHeader;
    private Border _historyPane;
    private ListView _historyList;
    private TextBox _historySearch;
    private TextBlock _noMatches;
    private AssistantChat[] _orderedChats = [];
    private bool _wideWindow, _historyHidden, _filteringHistory;

    private sealed record HistoryItem(AssistantChat Chat, string Date)
    {
        public string Title => Chat.Title;
        public override string ToString() => Title;
    }

    private void UpdateResponsiveLayout(double width)
    {
        bool wide = width >= WideWindowWidth;
        if (_wideWindow == wide) return;
        _wideWindow = wide;
        _chats.Visibility = wide ? Visibility.Collapsed : Visibility.Visible;
        _wideChatHeader.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        UpdateHistoryPane();
    }

    private void UpdateHistoryPane()
    {
        bool show = _wideWindow && !_historyHidden;
        if (show && _historyPane is null) BuildHistoryPane();
        if (_historyPane is not null) _historyPane.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _historyColumn.Width = new GridLength(show ? 256 : 0);
        _compactCreate.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        string label = show ? Loc.T("modules.ai.historyPanel.collapse") : Loc.T("modules.ai.historyPanel.expand");
        _historyToggle.Content = new SymbolIcon(show ? Symbol.ClosePane : Symbol.OpenPane);
        AutomationProperties.SetName(_historyToggle, label);
        SetToolTip(_historyToggle, label);
        if (show) RefreshHistoryList(revealSelection: true);
        ScrollToEnd();
    }

    private void BuildHistoryPane()
    {
        _historyPane = (Border)XamlReader.Load("""
            <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Style="{StaticResource IcModuleCardStyle}" Margin="0,0,12,0" Padding="12" />
            """);
        AutomationProperties.SetName(_historyPane, Loc.T("modules.ai.historyPanel.title"));
        var layout = new Grid { RowSpacing = 12 };
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        var heading = new TextBlock { Text = Loc.T("modules.ai.historyPanel.conversations"), FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        var add = new Button
        {
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
            MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children =
                { new SymbolIcon(Symbol.Add), new TextBlock { Text = Loc.T("modules.ai.historyPanel.newConversation"), VerticalAlignment = VerticalAlignment.Center } } },
        };
        AutomationProperties.SetName(add, Loc.T("modules.ai.historyPanel.newConversation"));
        add.Click += (_, _) => CreateChat();
        layout.Children.Add(new StackPanel { Spacing = 10, Children = { heading, add } });

        _historySearch = new TextBox { PlaceholderText = Loc.T("modules.ai.historyPanel.searchPlaceholder"), MinHeight = 36, MaxLength = 100 };
        AutomationProperties.SetName(_historySearch, Loc.T("modules.ai.historyPanel.searchPlaceholder"));
        _historySearch.TextChanged += (_, _) => RefreshHistoryList();
        Grid.SetRow(_historySearch, 1);
        layout.Children.Add(_historySearch);

        _historyList = new ListView
        {
            SelectionMode = ListViewSelectionMode.Single, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            ItemTemplate = (DataTemplate)XamlReader.Load("""
                <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                    <StackPanel Spacing="2" Margin="0,6">
                        <TextBlock Text="{Binding Title}" TextTrimming="CharacterEllipsis">
                            <ToolTipService.ToolTip>
                                <ToolTip DataContext="{Binding}" MaxWidth="340" MaxHeight="112">
                                    <TextBlock Text="{Binding Title}" MaxWidth="320" MaxHeight="96"
                                               TextWrapping="Wrap" TextTrimming="CharacterEllipsis" />
                                </ToolTip>
                            </ToolTipService.ToolTip>
                        </TextBlock>
                        <TextBlock Text="{Binding Date}" Style="{StaticResource IcModuleCaptionStyle}" />
                    </StackPanel>
                </DataTemplate>
                """),
        };
        AutomationProperties.SetName(_historyList, Loc.T("modules.ai.historyPanel.listName"));
        _historyList.SelectionChanged += (_, _) =>
        {
            if (!_filteringHistory && _historyList.SelectedItem is HistoryItem item) SelectChat(item.Chat);
        };
        _noMatches = new TextBlock { Text = Loc.T("modules.ai.historyPanel.noMatches"), TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["IcModuleCaptionStyle"], Margin = new Thickness(4) };
        Grid.SetRow(_historyList, 2);
        Grid.SetRow(_noMatches, 2);
        layout.Children.Add(_historyList);
        layout.Children.Add(_noMatches);
        _historyPane.Child = layout;
        _root.Children.Add(_historyPane);
    }

    private void RefreshChatNavigation(bool refreshHistory = true)
    {
        if (refreshHistory)
        {
            _orderedChats = _workspace.Chats.OrderByDescending(chat => chat.UpdatedAt).ToArray();
            _chats.ItemsSource = _orderedChats;
        }
        _chats.SelectedItem = _chat;
        _chatTitle.Text = _chat.Title;
        SetToolTip(_chatTitle, _chat.Title);
        if (!_wideWindow || _historyHidden) return;
        if (refreshHistory) RefreshHistoryList(revealSelection: true);
        else if (_historyList.ItemsSource is HistoryItem[] items)
            _historyList.SelectedItem = items.FirstOrDefault(item => ReferenceEquals(item.Chat, _chat));
    }

    private void RefreshHistoryList(bool revealSelection = false)
    {
        string query = _historySearch.Text.Trim();
        var today = DateTime.Today;
        var items = _orderedChats.Where(chat => chat.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(chat =>
            {
                var time = chat.UpdatedAt.LocalDateTime;
                return new HistoryItem(chat, time.ToString(time.Date == today ? "HH:mm" : time.Year == today.Year ? "M月d日" : "yyyy年M月d日"));
            }).ToArray();
        var selected = items.FirstOrDefault(item => ReferenceEquals(item.Chat, _chat));
        _filteringHistory = true;
        try
        {
            _historyList.ItemsSource = items;
            _historyList.SelectedItem = selected;
        }
        finally { _filteringHistory = false; }
        _noMatches.Visibility = items.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (revealSelection && selected is not null) _historyList.ScrollIntoView(selected);
    }

    private void SelectChat(AssistantChat chat)
    {
        if (_binding || ReferenceEquals(chat, _chat)) return;
        var workspace = _workspace;
        SaveDraftBeforeSwitch();
        if (!ReferenceEquals(workspace, _workspace)) return;
        BindChat(chat, refreshHistory: false);
        Changed?.Invoke();
    }

    private void CreateChat()
    {
        if (_workspace is null) return;
        if (_historySearch is not null) _historySearch.Text = "";
        SaveDraftBeforeSwitch();
        BindChat(_workspace.CreateChat());
        Changed?.Invoke();
        _input.Focus(FocusState.Programmatic);
    }

    private void SaveDraftBeforeSwitch()
    {
        if (_chat is not null) _chat.Draft = _input.Text;
        ConversationChanging?.Invoke();
    }
}
