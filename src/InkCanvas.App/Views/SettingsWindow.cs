using System.Diagnostics;
using InkCanvas.App.Services;
using InkCanvas.Controls.Animation;
using InkCanvas.Controls.Controls;
using InkCanvas.Controls.Theming;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace InkCanvas.App.Views;

/// <summary>Standard settings window with on-demand category pages.</summary>
public sealed partial class SettingsWindow : Window
{
    private static FontFamily IconFont => IconFontStyle.Font;
    private static readonly Style SettingsCardStyle = (Style)XamlReader.Load("""
        <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Border">
            <Setter Property="Background" Value="{ThemeResource CardBackgroundFillColorDefaultBrush}" />
            <Setter Property="BorderBrush" Value="{ThemeResource CardStrokeColorDefaultBrush}" />
        </Style>
        """);
    private static readonly string[] SilenceTimes = BuildSilenceTimes();
    private readonly AppServices _services;
    private readonly UpdateCoordinator _updater;
    private readonly IShellActions _shell;
    private StackPanel _content;
    private WindowWorkspace _workspace;
    private TextBlock _updateStatus;
    private readonly List<Action> _refreshControls = new();
    private readonly List<Action> _refreshStrokePreviews = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _notificationTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _textCommitTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _numericCommitTimer;
    private bool _synchronizingControls, _building, _closed, _committing, _rebuildPending, _updateProgressRefreshPending;
    private int _theme;
    private InfoBar _notification;
    private readonly MinSizeHook _minSize;

    public SettingsWindow(AppServices services, UpdateCoordinator updater = null, IShellActions shell = null)
        : this(services, updater, shell, null) { }

    public SettingsWindow(AppServices services, UpdateCoordinator updater, IShellActions shell, string rosterDirectory)
        : this(services, updater, shell, rosterDirectory, null) { }

    internal SettingsWindow(AppServices services, UpdateCoordinator updater, IShellActions shell, string rosterDirectory, string initialCategory)
    {
        _services = services;
        _rosterDirectory = rosterDirectory ?? LotteryWindow.DataDir;
        services.Plugins.Changed += RefreshExtensionsPage;
        services.Modules.Changed += RefreshExtensionsPage;
        services.ModuleSettings.Changed += RefreshModuleSettings;
        services.ExtensionUpdates.Changed += RefreshRepositoryUpdates;
        services.ExtensionUpdates.ProgressChanged += QueueUpdateProgressRefresh;
        _updater = updater;
        if (_updater is not null)
        {
            _updater.StatusChanged += RefreshUpdateControls;
            _updater.ProgressChanged += QueueUpdateProgressRefresh;
        }
        _shell = shell;
        Title = Loc.T("settings.window.title");
        _notificationTimer = DispatcherQueue.CreateTimer();
        _notificationTimer.Interval = TimeSpan.FromSeconds(3);
        _notificationTimer.IsRepeating = false;
        _notificationTimer.Tick += (_, _) => _notification.IsOpen = false;
        _textCommitTimer = DispatcherQueue.CreateTimer();
        _textCommitTimer.Interval = TimeSpan.FromMilliseconds(300);
        _textCommitTimer.IsRepeating = false;
        _textCommitTimer.Tick += (_, _) => Commit();
        _numericCommitTimer = DispatcherQueue.CreateTimer();
        _numericCommitTimer.Interval = TimeSpan.FromMilliseconds(80);
        _numericCommitTimer.IsRepeating = false;
        _numericCommitTimer.Tick += (_, _) => Commit();
        _availabilityTimer = DispatcherQueue.CreateTimer();
        _availabilityTimer.Interval = TimeSpan.FromSeconds(2);
        _availabilityTimer.Tick += (_, _) => { if (!_closed && !_building && !_committing) RefreshControls(); };
        _availabilityTimer.Start();
        InitializeSearch();
        WindowChrome.MakeStandard(this, topmost: false);
        BuildContent(initialCategory);
        _minSize = new MinSizeHook(this, 640, 360);
        AppWindow.Closing += OnRosterSettingsClosing;
        Closed += (_, _) =>
        {
            bool pending = _textCommitTimer.IsRunning || _numericCommitTimer.IsRunning;
            _closed = true;
            _rosterEditor?.Close();
            _services.Plugins.Changed -= RefreshExtensionsPage;
            _services.Modules.Changed -= RefreshExtensionsPage;
            _services.ModuleSettings.Changed -= RefreshModuleSettings;
            _services.ExtensionUpdates.Changed -= RefreshRepositoryUpdates;
            _services.ExtensionUpdates.ProgressChanged -= QueueUpdateProgressRefresh;
            if (_updater is not null)
            {
                _updater.StatusChanged -= RefreshUpdateControls;
                _updater.ProgressChanged -= QueueUpdateProgressRefresh;
            }
            _notificationTimer.Stop();
            _textCommitTimer.Stop();
            _numericCommitTimer.Stop();
            _availabilityTimer.Stop();
            CloseSearch();
            _minSize.Dispose();
            if (pending) _services.ApplySettings();
            _services.SaveSettings();
            if (pending) SettingsChanged?.Invoke();
        };
    }

    private AppSettings S => _services.Settings;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _availabilityTimer;
    private int BrushTheme => _theme == 0
        ? (Application.Current.RequestedTheme == ApplicationTheme.Dark ? 2 : 1) : _theme;
    public event Action SettingsChanged;
    internal void SelectCategory(string category) => _workspace.SelectPage(ResolveCategory(category));

    private void Commit()
    {
        if (_closed || _building || _committing || _synchronizingControls) return;
        _committing = true;
        try
        {
            _textCommitTimer.Stop();
            _numericCommitTimer.Stop();
            _services.ApplySettings();
            _services.SaveSettings();
            if (S.Appearance.Theme != _theme) QueueRebuild();
            else RefreshControls();
            SettingsChanged?.Invoke();
        }
        finally { _committing = false; }
    }

    private void QueueNumericCommit()
    {
        if (!_numericCommitTimer.IsRunning) _numericCommitTimer.Start();
    }

    private void QueueRebuild()
    {
        if (_rebuildPending) return;
        _rebuildPending = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _rebuildPending = false;
            if (!_closed) RebuildContent();
        });
    }

    private void RefreshControls()
    {
        _synchronizingControls = true;
        try { foreach (var refresh in _refreshControls) refresh(); }
        finally { _synchronizingControls = false; }
    }

    private void RebuildContent() => BuildContent(null);

    private void BuildContent(string initialCategory)
    {
        var navigation = _workspace?.NavigationStack ?? new[] { Loc.T("settings.nav.general") };
        string selectedPage = _workspace?.SelectedPage;
        string searchText = _search?.Text ?? "";
        _theme = S.Appearance.Theme;
        _searchIndexed = false;
        _searchEntries.Clear();
        _moduleSettingsPages = _services.ModuleSettings.Pages;
        _workspace = new WindowWorkspace
        {
            IsTitleBarAutoPaddingEnabled = false,
            IsBackNavigationEnabled = true,
            OpenPaneWidth = 272,
            ExpandedPaneThreshold = 800,
            NavigationItemMinHeight = 44,
        };
        _workspace.Resources["NavigationViewHeaderMargin"] = new Thickness(24, 24, 24, 12);
        _workspace.Resources["NavigationViewContentBackground"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _workspace.Resources["NavigationViewContentGridBorderBrush"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        string group = null;
        foreach (var page in SettingsCategoryCatalog.Pages)
        {
            if (group != page.GroupId)
            {
                group = page.GroupId;
                _workspace.AddGroup(page.Group);
            }
            _workspace.AddPage(page.Name, page.Glyph, () => BuildPage(page.Name));
            if (page.Id == "about") AddGuidePages();
        }
        if (_moduleSettingsPages.Count > 0) _workspace.AddGroup(Loc.T("settings.nav.groupPlugins"));
        foreach (var page in _moduleSettingsPages)
            _workspace.AddPage(page.Name, page.Glyph, () => BuildPage(page.Name));
        _workspace.SearchBox = CreateSearchBox(searchText);
        _notification = new InfoBar { IsOpen = false, IsClosable = true, Severity = InfoBarSeverity.Success, Margin = new Thickness(24) };
        var root = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        root.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.Children.Add(_workspace);
        _updateCard = new UpdateStatusCard(BrushTheme) { Margin = new Thickness(24, 8, 24, 16), MaxWidth = 1000, HorizontalAlignment = HorizontalAlignment.Stretch };
        _updateCard.CancelRequested += () =>
        { if (_services.ExtensionUpdates.IsBusy && _updater?.IsBusy != true) _services.ExtensionUpdates.Cancel(); else _updater?.Cancel(); };
        Grid.SetRow(_updateCard, 1);
        root.Children.Add(_updateCard);
        RefreshUpdateStatus();
        root.KeyDown += SearchKeyDown;
        _notification.VerticalAlignment = VerticalAlignment.Bottom;
        root.Children.Add(_notification);
        WindowFrame.Attach(this, root).UseMica();
        WindowChrome.ApplyTheme(this, _theme);
        var availablePages = Categories.ToHashSet(StringComparer.Ordinal);
        var history = navigation.Where(availablePages.Contains);
        if (initialCategory is not null && ResolveCategory(initialCategory) is { } category && availablePages.Contains(category)
            && category != Loc.T("settings.nav.general"))
            history = history.Append(category);
        if (selectedPage is not null && !availablePages.Contains(selectedPage))
            history = history.Append(Loc.T("settings.nav.modules"));
        _workspace.RestoreNavigation(history.ToArray());
        if (_workspace.SelectedPage is null) _workspace.SelectPage(Loc.T("settings.nav.modules"));
        LocalizedTypography.Apply(root);
    }

    private UIElement BuildPage(string category)
    {
        _building = true;
        try
        {
            _buildingCategory = category;
            string categoryId = CategoryId(category);
            if (!_indexingSearch && categoryId != "modules") { _repositoryStatus = null; _repositoryRefreshers.Clear(); }
            if (!_indexingSearch) _storagePageGeneration++;
            if (!_indexingSearch) _updateStatus = null;
            if (!_indexingSearch) { ResetSearchHighlight(); _searchTargets.Clear(); }
            _refreshControls.Clear();
            _refreshStrokePreviews.Clear();
            _content = new StackPanel { Spacing = 4, MaxWidth = 1000, HorizontalAlignment = HorizontalAlignment.Stretch };
            BuildCategory(categoryId);
            LocalizedTypography.Apply(_content);
            return _content;
        }
        finally { _building = false; }
    }

    private string CategoryId(string category)
    {
        if (_moduleSettingsPages.Any(page => page.Name == category)) return category;
        if (category == Loc.T("settings.about.guide.title")) return "guide";
        if (category == Loc.T("settings.guide.writing.title")) return "writingGuide";
        return SettingsCategoryCatalog.Resolve(category);
    }

    private void ShowNotification(string text, InfoBarSeverity severity = InfoBarSeverity.Success)
    {
        _notification.Severity = severity;
        _notification.Message = text;
        _notification.IsOpen = true;
        _notificationTimer.Stop();
        _notificationTimer.Start();
    }

    // ---- 顶部卡片：重启软件 / 重置设置 / 关闭软件 ----------------------------

    private UIElement BuildTopCard()
    {
        var text = new TextBlock
        {
            Text = Loc.T("settings.topCard.note"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
            Foreground = SecondaryText(),
        };
        var buttons = new Grid
        {
            ColumnSpacing = 8,
        };
        for (int index = 0; index < 3; index++) buttons.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        buttons.Children.Add(TopCardButton(Loc.T("settings.topCard.restart"), "\uF1A0", 16, RestartApp));
        buttons.Children.Add(TopCardButton(Loc.T("settings.topCard.reset"), "\uF191", 18, ResetSettings));
        buttons.Children.Add(TopCardButton(Loc.T("settings.topCard.exit"), "\uF619", 18, ExitApp));
        for (int index = 0; index < buttons.Children.Count; index++) Grid.SetColumn((FrameworkElement)buttons.Children[index], index);

        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(text);
        panel.Children.Add(buttons);

        return Searchable(Card(panel), Loc.T("settings.topCard.searchTitle"));
    }

    private Button TopCardButton(string label, string glyph, double glyphSize, Action onClick)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(new FontIcon
        {
            Glyph = glyph,
            FontFamily = IconFont,
            FontSize = glyphSize,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = PopupBrushes.Foreground(BrushTheme),
        });
        row.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = PopupBrushes.Foreground(BrushTheme),
        });
        var button = new Button
        {
            Content = row,
            MinWidth = 0,
            MinHeight = 40,
            Padding = new Thickness(12, 8, 12, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        Accessible(button, label);
        button.Click += (_, _) => onClick();
        return button;
    }

    private void RestartApp()
    {
        if (_shell is ShellController controller) { controller.Restart(); return; }
        // 原版 BtnRestart_Click：Process.Start(exe, "-m") 后退出。-m 在移植版被忽略（无互斥），保留参数以对齐原版。
        try
        {
            string exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) throw new InvalidOperationException("缺少程序路径");
            if (_services.ExtensionInstalls.Pending.Count > 0) { using var helper = Features.Update.UpdateService.LaunchRestart(); }
            else Process.Start(new ProcessStartInfo(exe, "-m") { UseShellExecute = true });
        }
        catch
        {
            ShowNotification(Loc.T("settings.notice.restartFailed"));
            return;
        }
        ExitApp();
    }

    private void ResetSettings()
    {
        _numericCommitTimer.Stop();
        _textCommitTimer.Stop();
        S.ResetToRecommendation();
        // 原版重置后强制开启开机自启（ToggleSwitchRunAtStartup.IsOn = true）。
        Platform.System.AutoStartService.SetEnabled(true, Environment.ProcessPath ?? "InkCanvas.exe");
        _services.ApplySettings();
        _services.SaveSettings();
        SettingsChanged?.Invoke();
        // 与主题切换一致：延迟到下一调度帧重建，避免在按钮 Click 事件内拆毁自身。
        QueueRebuild();
    }

    private void ExitApp()
    {
        // ShellController.Exit：保存、清理、Dispose 后退出；绕过退出确认（原版 CloseIsFromButton）。
        if (_shell is not null) { _shell.Exit(); return; }
        if (_updater?.ExitForInstall is not null) { _updater.ExitForInstall(); return; }
        Close();
        Application.Current.Exit();
    }

    private void BuildCategory(string category)
    {
        switch (category)
        {
            case "general": BuildGeneralSettings(); break;
            case "writing": BuildWritingSettings(); break;
            case "canvas": BuildCanvasSettings(); break;
            case "touch": BuildTouchSettings(); break;
            case "appearance": BuildAppearanceSettings(); break;
            case "presentation": BuildPresentationSettings(); break;
            case "lottery": BuildLotterySettings(); break;
            case "modules": BuildExtensionsCategory(); break;
            case "archive": BuildArchiveSettings(); break;
            case "storage": BuildStorageSettings(); break;
            case "about": BuildAboutSettings(); break;
            case "guide": BuildGuide(); break;
            case "shortcuts": BuildShortcutSettings(); break;
            case "writingGuide": BuildWritingGuide(); break;
            default:
                if (_moduleSettingsPages.FirstOrDefault(page => page.Name == category) is { } page)
                    BuildModuleSettings(page);
                break;
        }
    }

    private static string[] BuildSilenceTimes()
    {
        var times = new string[72];
        for (int i = 0; i < times.Length; i++)
            times[i] = $"{i * 20 / 60:00}:{i * 20 % 60:00}";
        return times;
    }

    private void RefreshUpdateControls()
    {
        RefreshUpdateStatus();
        if (!_closed && !_building && !_committing) RefreshControls();
    }

    private void QueueUpdateProgressRefresh()
    {
        if (_closed || _updateProgressRefreshPending) return;
        _updateProgressRefreshPending = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _updateProgressRefreshPending = false;
            if (_closed) return;
            RefreshRepositoryStatus();
            RefreshUpdateStatus();
        });
    }

    private void RefreshUpdateStatus()
    {
        if (_closed) return;
        if (_updateStatus is not null)
        {
            string text = (_updater?.Status ?? Loc.T("settings.update.notStarted"))
                + (_updater?.LastCheckUtc is DateTime lastCheck ? "\n" + Loc.T("settings.update.lastChecked", lastCheck.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")) : "");
            if (_updateStatus.Text != text) _updateStatus.Text = text;
        }
        if (_updateCard is null) return;
        var progress = _updater?.Progress;
        bool active = _updater?.IsBusy == true;
        string status = _updater?.Status ?? Loc.T("settings.update.notStarted");
        bool canCancel = _updater?.CanCancel == true;
        var extensions = _services.ExtensionUpdates;
        if (_updater?.IsSyncingExtensions == true && extensions.IsBusy)
        { progress = extensions.Progress; status = extensions.Status; }
        else if (!active && (extensions.IsBusy || extensions.Progress.Stage is Features.Update.UpdateStage.Failed or Features.Update.UpdateStage.Waiting))
        { progress = extensions.Progress; active = extensions.IsBusy; status = extensions.Status; canCancel = active && progress.Stage != Features.Update.UpdateStage.Installing; }
        var visibility = active || progress?.Stage is Features.Update.UpdateStage.Failed or Features.Update.UpdateStage.Waiting
            ? Visibility.Visible : Visibility.Collapsed;
        if (_updateCard.Visibility != visibility) _updateCard.Visibility = visibility;
        string details = progress?.Source;
        if (progress?.DownloadedBytes > 0)
            details = string.Join(" · ", new[] { details, FormatBytes(progress.DownloadedBytes)
                + (progress.TotalBytes > 0 ? " / " + FormatBytes(progress.TotalBytes) : ""),
                progress.BytesPerSecond > 0 ? FormatBytes((long)progress.BytesPerSecond) + Loc.T("settings.update.perSecond") : null }.Where(value => value is not null));
        _updateCard.Update(status, details, progress?.Fraction,
            active && progress?.Stage is Features.Update.UpdateStage.Checking or Features.Update.UpdateStage.Downloading
                or Features.Update.UpdateStage.Verifying or Features.Update.UpdateStage.Preparing
                or Features.Update.UpdateStage.SwitchingSource, canCancel);
    }

    private FrameworkElement PathShortcuts()
    {
        var panel = new Grid { ColumnSpacing = 8 };
        panel.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        panel.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var drive = new Button { Content = "D:\\Ink Canvas", MinHeight = 40, MinWidth = 0, Padding = new Thickness(8, 4, 8, 4), HorizontalAlignment = HorizontalAlignment.Stretch };
        Accessible(drive, Loc.T("settings.path.driveAccessible"));
        drive.Click += (_, _) => { S.Automation.AutoSavedStrokesLocation = @"D:\Ink Canvas"; Commit(); };
        var documents = new Button { Content = Loc.T("settings.path.documents"), MinHeight = 40, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        Accessible(documents, Loc.T("settings.path.documentsAccessible"));
        documents.Click += (_, _) =>
        {
            S.Automation.AutoSavedStrokesLocation = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            Commit();
        };
        panel.Children.Add(drive);
        Grid.SetColumn(documents, 1);
        panel.Children.Add(documents);
        return panel;
    }

    private FrameworkElement QuickValues(string label, double[] values, Action<double> set,
        Func<double, string> format = null)
    {
        var row = new Grid { ColumnSpacing = 4 };
        foreach (double value in values)
        {
            row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            string text = format?.Invoke(value) ?? $"{value:0}%";
            var button = new Button { Content = text, MinHeight = 40, MinWidth = 0, FontSize = 12,
                Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Stretch };
            Accessible(button, $"{label} {text}");
            button.Click += (_, _) => { set(value); Commit(); };
            Grid.SetColumn(button, row.Children.Count);
            row.Children.Add(button);
        }
        return row;
    }

    private UIElement LinkRow(string url, string credit)
    {
        var panel = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Stretch };
        var link = new HyperlinkButton
        {
            Content = new TextBlock { Text = url, TextWrapping = TextWrapping.Wrap },
            NavigateUri = new Uri(url),
            Padding = new Thickness(0),
            MinHeight = 40,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        Accessible(link, url);
        panel.Children.Add(link);
        panel.Children.Add(new TextBlock
        {
            Text = credit,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = SecondaryText(),
        });
        return Card(panel);
    }

    // ---- row helpers ------------------------------------------------------

    private SolidColorBrush SecondaryText() => new(PopupBrushes.IsDark(BrushTheme)
        ? Color.FromArgb(0xA8, 255, 255, 255)
        : Color.FromArgb(0x9E, 0, 0, 0));

    private Border Card(UIElement child) => new()
    {
        Style = SettingsCardStyle,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(16),
        HorizontalAlignment = HorizontalAlignment.Stretch,
        Child = child,
    };

    private UIElement ToggleRow(string header, Func<bool> get, Action<bool> set,
        bool enabled = true, string disabledReason = null, string note = null, string settingId = null)
    {
        var toggle = new ToggleSwitch
        {
            IsOn = get(),
            OnContent = Loc.T("settings.row.on"),
            OffContent = Loc.T("settings.row.off"),
            IsEnabled = enabled,
            MinWidth = 0,
            MinHeight = 40,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        Accessible(toggle, header, enabled ? null : disabledReason);
        toggle.Toggled += (_, _) =>
        {
            if (_building || _synchronizingControls || !toggle.IsEnabled || toggle.IsOn == get()) return;
            set(toggle.IsOn);
            Commit();
        };
        _refreshControls.Add(() => toggle.IsOn = get());
        return RequireSetting(settingId ?? header, Searchable(Card(Row(header, toggle, note ?? (enabled ? null : disabledReason))), header, note ?? disabledReason));
    }

    private UIElement SliderRow(string header, Func<double> get, double min, double max,
        Action<double> set, double step = 1, double[] presets = null, string presetsLabel = null, Func<double, string> formatPreset = null, string unit = "", string settingId = null)
    {
        var readout = new TextBlock
        {
            Text = get().ToString("0.##") + unit,
            MinWidth = 48,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = PopupBrushes.Foreground(BrushTheme),
        };
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            StepFrequency = step,
            Value = Math.Clamp(get(), min, max),
            MinWidth = 100,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        Accessible(slider, header, Loc.T("settings.row.sliderRange", $"{min:0.##}{unit}", $"{max:0.##}{unit}", $"{step:0.##}{unit}"));
        slider.ValueChanged += (_, e) =>
        {
            readout.Text = e.NewValue.ToString("0.##") + unit;
            if (_building || _synchronizingControls || !slider.IsEnabled || Math.Abs(e.NewValue - get()) < .0001) return;
            set(e.NewValue);
            foreach (var refresh in _refreshStrokePreviews) refresh();
            QueueNumericCommit();
        };
        _refreshControls.Add(() =>
        {
            slider.Value = Math.Clamp(get(), min, max);
            readout.Text = get().ToString("0.##") + unit;
        });
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(slider, 0);
        Grid.SetColumn(readout, 1);
        row.Children.Add(slider);
        row.Children.Add(readout);
        var editor = new StackPanel { Spacing = 8, Children = { row } };
        if (presets is not null) editor.Children.Add(QuickValues(presetsLabel, presets, set, formatPreset));
        var card = Searchable(Card(Row(header, editor, editorWidth: 300)), header);
        if (presets is not null) Searchable(card, presetsLabel, string.Join(" ", presets.Select(value => formatPreset?.Invoke(value) ?? $"{value:0}%")));
        return RequireSetting(settingId ?? header, card);
    }

    private UIElement ComboRow(string header, IReadOnlyList<string> options, Func<int> get, Action<int> set, Func<int, UIElement> optionContent = null, string settingId = null)
    {
        var combo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 0,
            MinHeight = 40,
        };
        for (int index = 0; index < options.Count; index++)
        {
            if (optionContent is null) combo.Items.Add(options[index]);
            else
            {
                var item = new ComboBoxItem { Content = optionContent(index) };
                AutomationProperties.SetName(item, options[index]);
                combo.Items.Add(item);
            }
        }
        // Set the index after items are present and before subscribing: WinUI otherwise
        // coerces it back to -1, and the initial change must not commit.
        combo.SelectedIndex = Math.Clamp(get(), 0, options.Count - 1);
        Accessible(combo, header);
        combo.SelectionChanged += (_, _) =>
        {
            if (_building || _synchronizingControls || !combo.IsEnabled || combo.SelectedIndex < 0 || combo.SelectedIndex == get()) return;
            set(combo.SelectedIndex);
            Commit();
        };
        _refreshControls.Add(() => combo.SelectedIndex = Math.Clamp(get(), 0, options.Count - 1));
        return RequireSetting(settingId ?? header, Searchable(Card(Row(header, combo, editorWidth: 240)), header, string.Join(" ", options)));
    }

    private UIElement TextRow(string header, Func<string> get, Action<string> set, FrameworkElement shortcuts = null)
    {
        var box = new TextBox
        {
            Text = get() ?? string.Empty,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 0,
            MinHeight = 40,
        };
        Accessible(box, header);
        box.TextChanging += (_, _) =>
        {
            if (_building || _synchronizingControls || box.Text == get()) return;
            set(box.Text);
            _textCommitTimer.Stop();
            _textCommitTimer.Start();
        };
        box.LostFocus += (_, _) =>
        {
            if (!_synchronizingControls && _textCommitTimer.IsRunning) Commit();
        };
        _refreshControls.Add(() =>
        {
            string text = get() ?? string.Empty;
            if (box.Text != text) box.Text = text;
        });
        var editor = new StackPanel { Spacing = 8, Children = { box } };
        if (shortcuts is not null) editor.Children.Add(shortcuts);
        return Searchable(Card(Row(header, editor, editorWidth: 320)), header);
    }

    private UIElement ButtonRow(string header, string description, Action onClick, string actionLabel = null, string settingId = null)
    {
        var button = new Button
        {
            Content = actionLabel ?? DefaultActionLabel(header),
            MinWidth = 100,
            MinHeight = 40,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        Accessible(button, header, description);
        button.Click += (_, _) => { if (button.IsEnabled) onClick(); };
        return RequireSetting(settingId ?? header, Searchable(Card(Row(header, button, description)), header, description));
    }

    private UIElement InfoRow(string text) => new TextBlock
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Foreground = SecondaryText(),
        FontSize = 12,
        LineHeight = 18,
        Margin = new Thickness(4, 6, 4, 10),
    };

    private SettingsRow Row(string header, FrameworkElement control, string note = null, double editorWidth = 0)
        => new(header, control, BrushTheme, note, editorWidth);

    private void AddSection(string title)
    {
        _content.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = PopupBrushes.Foreground(BrushTheme), Margin = new Thickness(4, _content.Children.Count == 0 ? 0 : 20, 0, 6) });
    }

    private static void Accessible(DependencyObject control, string name, string helpText = null)
    {
        AutomationProperties.SetName(control, name);
        if (!string.IsNullOrWhiteSpace(helpText)) AutomationProperties.SetHelpText(control, helpText);
    }

    private static string DefaultActionLabel(string header)
    {
        if (header == Loc.T("settings.about.checkUpdate.title") || header == Loc.T("settings.extensions.checkUpdate"))
            return Loc.T("settings.common.checkUpdate");
        if (header == Loc.T("settings.about.versions.title") || header == Loc.T("settings.about.changelog.title")
            || header == Loc.T("settings.about.guide.title"))
            return Loc.T("settings.row.view");
        if (header == Loc.T("settings.extensions.openUserDir.title"))
            return Loc.T("settings.common.openFolder");
        if (header == Loc.T("settings.common.rebindPosition"))
            return Loc.T("settings.common.rebind");
        return Loc.T("settings.row.open");
    }

    private static string OptionalText(OptionalOperation operation) => operation switch
    {
        OptionalOperation.Yes => Loc.T("settings.row.yes"),
        OptionalOperation.No => Loc.T("settings.row.no"),
        _ => Loc.T("settings.row.askEveryTime"),
    };
}
