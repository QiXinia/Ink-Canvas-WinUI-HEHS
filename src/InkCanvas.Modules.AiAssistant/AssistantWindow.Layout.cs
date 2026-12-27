using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace InkCanvas.Modules.AiAssistant;

public sealed partial class AssistantWindow
{
    private void BuildLayout()
    {
        _root.ColumnDefinitions.Add(_historyColumn);
        _root.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_chatPane, 1);
        _root.Children.Add(_chatPane);
        _chatPane.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _chatPane.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        _chatPane.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var header = new Grid { ColumnSpacing = 4 };
        header.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.Children.Add(_chats); AutomationProperties.SetName(_chats, Loc.T("modules.ai.layout.conversationHistory"));
        var wideHeader = new Grid { ColumnSpacing = 8, Visibility = Visibility.Collapsed };
        wideHeader.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        wideHeader.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        wideHeader.Children.Add(_historyToggle);
        Grid.SetColumn(_chatTitle, 1);
        wideHeader.Children.Add(_chatTitle);
        _wideChatHeader = wideHeader;
        header.Children.Add(wideHeader);
        _historyToggle.Click += (_, _) => { _historyHidden = !_historyHidden; UpdateHistoryPane(); };
        _chats.SelectionChanged += (_, _) =>
        {
            if (_chats.SelectedItem is AssistantChat chat) SelectChat(chat);
        };
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        _compactCreate.Click += (_, _) => CreateChat();
        var more = IconButton(Loc.T("modules.ai.layout.conversationManagement"), Symbol.More);
        var menu = new MenuFlyout();
        var rename = new MenuFlyoutItem { Text = Loc.T("modules.ai.layout.renameTitle") };
        rename.Click += async (_, _) =>
        {
            var chat = _chat;
            var name = new TextBox { Text = chat.Title, MaxLength = 80 };
            var dialog = new ContentDialog { XamlRoot = _root.XamlRoot, Title = Loc.T("modules.ai.layout.renameTitle"), Content = name,
                PrimaryButtonText = Loc.T("modules.ai.layout.save"), CloseButtonText = Loc.T("modules.ai.layout.cancel"), DefaultButton = ContentDialogButton.Primary };
            LocalizedTypography.Apply(dialog);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(name.Text)) return;
            chat.Title = name.Text.Trim(); chat.UpdatedAt = DateTimeOffset.Now; RefreshChat(chat); Changed?.Invoke();
        };
        var delete = new MenuFlyoutItem { Text = Loc.T("modules.ai.layout.deleteTitle") };
        delete.Click += async (_, _) =>
        {
            var chat = _chat;
            var workspace = _workspace;
            var dialog = new ContentDialog { XamlRoot = _root.XamlRoot, Title = Loc.T("modules.ai.layout.deleteTitle"), Content = Loc.T("modules.ai.layout.deleteMessage", chat.Title),
                PrimaryButtonText = Loc.T("modules.ai.layout.delete"), CloseButtonText = Loc.T("modules.ai.layout.cancel"), DefaultButton = ContentDialogButton.Close };
            LocalizedTypography.Apply(dialog);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || !ReferenceEquals(workspace, _workspace)) return;
            ConversationChanging?.Invoke();
            if (!ReferenceEquals(workspace, _workspace)) return;
            workspace.Chats.Remove(chat);
            BindChat(workspace.Chats.LastOrDefault() ?? workspace.CreateChat()); Changed?.Invoke();
        };
        menu.Items.Add(rename); menu.Items.Add(delete); menu.Items.Add(new MenuFlyoutSeparator());
        MenuFlyoutItem Menu(string text, Action action)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }
        Menu(Loc.T("modules.ai.layout.dockLeft"), () => DockPanel(false)); Menu(Loc.T("modules.ai.layout.dockRight"), () => DockPanel(true)); Menu(Loc.T("modules.ai.layout.collapseToEdge"), CollapseToEdge);
        var fullScreenItem = Menu(Loc.T("modules.ai.layout.fullScreen"), ToggleFullScreen);
        menu.Opening += (_, _) => fullScreenItem.Text = IsFullScreen ? Loc.T("modules.ai.layout.exitFullScreen") : Loc.T("modules.ai.layout.fullScreen");
        more.Flyout = menu;
        _pinButton = IconButton(Loc.T("modules.ai.layout.unpin"), Symbol.Pin); _pinButton.Click += (_, _) => TogglePin();
        _exitFullScreen = IconButton(Loc.T("modules.ai.layout.exitFullScreenEsc"), Symbol.BackToWindow);
        _exitFullScreen.Visibility = Visibility.Collapsed;
        _exitFullScreen.Click += (_, _) => ExitFullScreen();
        actions.Children.Add(_compactCreate); actions.Children.Add(_pinButton); actions.Children.Add(more); actions.Children.Add(_exitFullScreen);
        Grid.SetColumn(actions, 1); header.Children.Add(actions); _chatPane.Children.Add(header);
        var body = new Grid(); body.Children.Add(_conversation); body.Children.Add(_empty);
        AutomationProperties.SetName(_conversation, Loc.T("modules.ai.layout.conversation")); Grid.SetRow(body, 1); _chatPane.Children.Add(body);
        var composer = new StackPanel { Spacing = 8 }; composer.Children.Add(_error);
        composer.Children.Add(new ScrollViewer { Content = _attachments, MaxHeight = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        var input = new StackPanel { Spacing = 4 }; input.Children.Add(_input);
        var row = new Grid(); row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var add = IconButton(Loc.T("modules.ai.layout.addImageOrFile"), Symbol.Attach, Microsoft.UI.Xaml.Controls.Primitives.PlacementMode.Top);
        add.Click += async (_, _) => await PickAttachmentsAsync();
        var capture = IconButton(Loc.T("modules.ai.layout.referenceWorkspace"), Symbol.Link, Microsoft.UI.Xaml.Controls.Primitives.PlacementMode.Top);
        capture.Click += (_, _) => CaptureRequested?.Invoke();
        _attachmentButtons.Add(add); _attachmentButtons.Add(capture);
        var reason = IconButton(Loc.T("modules.ai.layout.thinkingSettings"), Symbol.Emoji2,
            Microsoft.UI.Xaml.Controls.Primitives.PlacementMode.Top);
        reason.Content = new FontIcon { Glyph = Glyphs.Hint, FontFamily = IconFontStyle.Font, FontSize = 20 };
        var settings = new StackPanel { Width = 320, Spacing = 8 };
        var thinkingOption = new Grid { ColumnSpacing = 8 };
        thinkingOption.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        thinkingOption.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var thinkingLabel = new TextBlock
        {
            Text = Loc.T("modules.ai.window.thinking"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        thinkingOption.Children.Add(thinkingLabel);
        _thinking.Header = null;
        _thinking.HorizontalAlignment = HorizontalAlignment.Stretch;
        _thinking.MinWidth = 0;
        Grid.SetColumn(_thinking, 1);
        thinkingOption.Children.Add(_thinking);
        settings.Children.Add(thinkingOption);

        var effortOption = new Grid { ColumnSpacing = 8 };
        effortOption.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        effortOption.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var effortLabel = new TextBlock
        {
            Text = Loc.T("modules.ai.window.thinkingEffort"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        effortOption.Children.Add(effortLabel);
        foreach (string label in new[] { Loc.T("modules.ai.layout.effortLow"), Loc.T("modules.ai.layout.effortHigh"), Loc.T("modules.ai.layout.effortMax") }) _effort.Items.Add(label);
        _effort.Header = null;
        _effort.HorizontalAlignment = HorizontalAlignment.Stretch;
        _effort.MinWidth = 0;
        Grid.SetColumn(_effort, 1);
        effortOption.Children.Add(_effort);
        settings.Children.Add(effortOption);
        reason.Flyout = new Flyout { Content = settings };
        _thinking.Toggled += (_, _) =>
        {
            _effort.IsEnabled = _thinking.IsOn;
            if (_binding || _chat is null) return;
            _chat.Thinking = _thinking.IsOn; Changed?.Invoke();
        };
        _effort.SelectionChanged += (_, _) =>
        {
            if (_binding || _chat is null) return;
            _chat.Effort = _effort.SelectedIndex switch { 0 => "low", 2 => "xhigh", _ => "high" }; Changed?.Invoke();
        };
        buttons.Children.Add(add); buttons.Children.Add(capture); buttons.Children.Add(reason); row.Children.Add(buttons);
        var send = new Grid(); send.Children.Add(_send); send.Children.Add(_stop); Grid.SetColumn(send, 1); row.Children.Add(send);
        _send.Click += (_, _) => Send(); _stop.Click += (_, _) => StopRequested?.Invoke(); _stop.Visibility = Visibility.Collapsed;
        input.Children.Add(row);
        var border = (Border)XamlReader.Load("""
            <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Style="{StaticResource IcModuleCardStyle}" Padding="8" CornerRadius="12" />
            """);
        border.Child = input;
        composer.Children.Add(border); composer.Children.Add(_modelPicker); Grid.SetRow(composer, 2); _chatPane.Children.Add(composer);
        AutomationProperties.SetName(_input, Loc.T("modules.ai.layout.messageContent"));
        _input.TextChanged += (_, _) => { if (_binding || _chat is null) return; _chat.Draft = _input.Text; Changed?.Invoke(); };
        _input.TextCompositionStarted += (_, _) => _composing = true;
        _input.TextCompositionEnded += (_, _) => DispatcherQueue.TryEnqueue(() => _composing = false);
        _input.KeyDown += (_, args) =>
        {
            bool shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (args.Key != VirtualKey.Enter || shift || _composing) return;
            Send(); args.Handled = true;
        };
        _root.KeyDown += (_, args) =>
        {
            if (args.Key == VirtualKey.F11)
            {
                if (!_composing) ToggleFullScreen();
                args.Handled = true;
                return;
            }
            if (args.Key == VirtualKey.Escape && IsFullScreen && !_composing
                && VisualTreeHelper.GetOpenPopupsForXamlRoot(_root.XamlRoot).Count == 0)
            {
                ExitFullScreen();
                args.Handled = true;
            }
        };
        _root.SizeChanged += (_, args) => UpdateResponsiveLayout(args.NewSize.Width);
    }

    internal static TouchIconButton IconButton(string name, Symbol symbol,
        Microsoft.UI.Xaml.Controls.Primitives.PlacementMode placement = Microsoft.UI.Xaml.Controls.Primitives.PlacementMode.Bottom)
    {
        var button = new TouchIconButton { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40,
            CornerRadius = new CornerRadius(8), Padding = new Thickness(8), BorderThickness = new Thickness(0), Content = new SymbolIcon(symbol) };
        AutomationProperties.SetName(button, name); SetToolTip(button, name, placement); return button;
    }

    internal static void SetToolTip(DependencyObject target, string text,
        Microsoft.UI.Xaml.Controls.Primitives.PlacementMode placement = Microsoft.UI.Xaml.Controls.Primitives.PlacementMode.Bottom)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            ToolTipService.SetToolTip(target, null);
            return;
        }

        var content = new TextBlock
        {
            Text = text,
            MaxWidth = 320,
            MaxHeight = 96,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTipService.SetPlacement(target, placement);
        ToolTipService.SetToolTip(target, new ToolTip { Content = content, MaxWidth = 340, MaxHeight = 112 });
    }
}

