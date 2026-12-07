using InkCanvas.App.Services;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Update;
using InkCanvas.Core.Versioning;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.App.Views;

/// <summary>Native update confirmation, version selection and result notices.</summary>
internal sealed class UpdateWindow : Window
{
    private readonly TaskCompletionSource<ReleaseInfo> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly IReadOnlyList<ReleaseInfo> _releases;
    private readonly AppVersion _current;
    private readonly ComboBox _versions = new() { Header = Loc.T("dialogs.update.versionHeader"), MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _version = new() { FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly TextBlock _size = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly MarkdownView _notes;
    private readonly InfoBar _information = new() { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational };
    private readonly Button _accept = new() { Content = Loc.T("dialogs.update.download"), MinWidth = 132, MinHeight = 44 };
    private ReleaseInfo Selected => _versions.SelectedIndex >= 0 ? _releases[_versions.SelectedIndex] : null;
    public Task<ReleaseInfo> Result => _result.Task;

    public static UpdateWindow Confirm(ReleaseInfo release, AppVersion current, int theme)
        => new(new[] { release }, current, theme, chooseVersion: false);

    public static UpdateWindow Versions(IReadOnlyList<ReleaseInfo> releases, AppVersion current, int theme)
        => new(releases, current, theme, chooseVersion: true);

    public static UpdateWindow Notice(string title, string message, AppVersion current, int theme)
        => new(Array.Empty<ReleaseInfo>(), current, theme, chooseVersion: false, title, message);

    private UpdateWindow(IReadOnlyList<ReleaseInfo> releases, AppVersion current, int theme, bool chooseVersion,
        string noticeTitle = null, string noticeMessage = null)
    {
        _releases = releases.ToArray();
        _current = current;
        bool notice = noticeTitle is not null;
        _notes = new MarkdownView(0);
        Title = Loc.T("dialogs.update.title");
        var root = new Grid();
        root.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var content = new Grid { Padding = new Thickness(28, 20, 28, 24), RowSpacing = 20 };
        content.RowDefinitions.Add(new() { Height = GridLength.Auto });
        content.RowDefinitions.Add(new() { Height = GridLength.Auto });
        content.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.Children.Add(content);

        var header = new Grid { ColumnSpacing = 16 };
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var icon = new FontIcon { Glyph = Glyphs.Download, FontSize = 32, FontFamily = IconFontStyle.Font, Width = 44 };
        header.Children.Add(icon);
        var titles = new StackPanel { Spacing = 6 };
        titles.Children.Add(new TextBlock { Text = noticeTitle ?? Loc.T(chooseVersion ? "dialogs.update.chooseHeader" : "dialogs.update.newHeader"), FontSize = 26,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var currentVersion = new TextBlock { Text = Loc.T("dialogs.update.currentVersion", current) };
        titles.Children.Add(currentVersion);
        Grid.SetColumn(titles, 1);
        header.Children.Add(titles);
        content.Children.Add(header);

        _versions.Visibility = chooseVersion ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(_versions, Loc.T("dialogs.update.versionsAccessible"));
        foreach (var release in _releases) _versions.Items.Add(release.Tag + (release.Version == current ? Loc.T("dialogs.update.currentTag") : ""));
        _versions.SelectionChanged += (_, _) => RefreshRelease();
        Grid.SetRow(_versions, 1);
        content.Children.Add(_versions);

        var notesHeader = new Grid { ColumnSpacing = 12 };
        notesHeader.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        notesHeader.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        notesHeader.Children.Add(_version);
        Grid.SetColumn(_size, 1);
        notesHeader.Children.Add(_size);
        var notesContent = new Grid { RowSpacing = 16 };
        notesContent.RowDefinitions.Add(new() { Height = GridLength.Auto });
        notesContent.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        notesContent.Children.Add(notesHeader);
        var notesScroll = new ScrollViewer { Content = _notes, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(notesScroll, Loc.T("dialogs.update.notesAccessible"));
        Grid.SetRow(notesScroll, 1);
        notesContent.Children.Add(notesScroll);
        var card = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(20),
            BorderThickness = new Thickness(1), Child = notesContent };
        Grid.SetRow(card, 2);
        content.Children.Add(card);
        _information.Visibility = notice ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetRow(_information, 3);
        content.Children.Add(_information);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(28, 16, 28, 20) };
        var close = new Button { Content = Loc.T(notice ? "dialogs.update.closeNotice" : chooseVersion ? "dialogs.update.closeVersions" : "dialogs.update.later"), MinWidth = 112, MinHeight = 44 };
        AutomationProperties.SetName(close, close.Content.ToString());
        close.Click += (_, _) => Close();
        footer.Children.Add(close);
        _accept.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        AutomationProperties.SetName(_accept, Loc.T("dialogs.update.download"));
        _accept.Visibility = notice ? Visibility.Collapsed : Visibility.Visible;
        _accept.Click += (_, _) => { if (Selected?.IsNewerThan(_current) == true) { _result.TrySetResult(Selected); Close(); } };
        footer.Children.Add(_accept);
        var footerBorder = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = footer };
        root.ActualThemeChanged += (_, _) => ApplyColors();
        Grid.SetRow(footerBorder, 1);
        root.Children.Add(footerBorder);
        root.KeyDown += (_, args) => { if (args.Key == Windows.System.VirtualKey.Escape) { args.Handled = true; Close(); } };
        Content = root;
        LocalizedTypography.ApplyToWindow(this);
        WindowChrome.MakeStandard(this, 640, notice ? 390 : 660);
        if (AppWindow.Presenter is OverlappedPresenter presenter) { presenter.IsMaximizable = false; presenter.IsMinimizable = false; }
        WindowFrame.Attach(this, root).UseMica();
        WindowChrome.ApplyTheme(this, theme);
        ApplyColors();
        root.Loaded += (_, _) => { ApplyColors(); (_accept.IsEnabled && !notice ? _accept : close).Focus(FocusState.Programmatic); };
        Closed += (_, _) => _result.TrySetResult(null);
        if (notice)
        {
            notesHeader.Visibility = Visibility.Collapsed;
            _notes.Children.Add(new TextBlock { Text = noticeMessage, TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true, FontSize = 14 });
        }
        else
        {
            if (_releases.Count > 0) _versions.SelectedIndex = 0;
            else RefreshRelease();
        }

        void RefreshRelease()
        {
            var release = Selected;
            _version.Text = release?.Tag ?? Loc.T("dialogs.update.noVersion");
            _size.Text = release?.InstallerSize > 0
                ? Loc.T("dialogs.update.downloadSize", (release.InstallerSize / 1048576d).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture))
                : "";
            Uri.TryCreate(release?.PageUrl, UriKind.Absolute, out var pageUri);
            _notes.SetMarkdown(string.IsNullOrWhiteSpace(release?.Notes) ? Loc.T("dialogs.update.noNotes") : release.Notes, pageUri);
            _accept.IsEnabled = release?.IsNewerThan(_current) == true;
            _information.Message = release is null ? Loc.T("dialogs.update.info.noStable")
                : _accept.IsEnabled ? Loc.T("dialogs.update.info.ready")
                : release.Version == _current ? Loc.T("dialogs.update.info.current") : Loc.T("dialogs.update.info.older");
        }

        void ApplyColors()
        {
            icon.Foreground = ThemeBrushes.Resolve(root, "IcModuleAccentTextBrush");
            currentVersion.Foreground = _size.Foreground = ThemeBrushes.Resolve(root, "IcModuleTextSecondaryBrush");
            card.BorderBrush = footerBorder.BorderBrush = ThemeBrushes.Resolve(root, "IcModuleBorderBrush");
            card.Background = ThemeBrushes.Resolve(root, "IcModuleCardBackgroundBrush");
        }
    }

}
