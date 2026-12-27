using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.Modules.Library;

internal sealed partial class LibraryWindow
{
    private readonly Grid _selectedDetails = new();
    private readonly StackPanel _previewSection = new() { Spacing = 16 };
    private readonly StackPanel _noSelection = new() { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _description = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13, Visibility = Visibility.Collapsed };
    private readonly Border _suggestion = new() { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
        Padding = new Thickness(12), Visibility = Visibility.Collapsed };
    private readonly TextBox _suggestedTitle = new() { Header = Loc.T("modules.library.inspector.suggestedName"), MaxLength = 100 };
    private readonly ComboBox _suggestedSubject = new() { Header = Loc.T("modules.library.inspector.suggestedSubject"), HorizontalAlignment = HorizontalAlignment.Stretch };
    private string[] _suggestedSubjectValues = Array.Empty<string>();
    private readonly TextBlock _subjectLabel = new() { TextWrapping = TextWrapping.Wrap };
    private string _suggestionLevel;
    private readonly TextBox _suggestedDescription = new() { Header = Loc.T("modules.library.inspector.summary"), TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 88, MaxHeight = 180 };
    private readonly TouchIconButton _previousPage = IconButton(Loc.T("modules.library.inspector.previousPage"), Glyphs.ChevronLeft);
    private readonly TouchIconButton _nextPage = IconButton(Loc.T("modules.library.inspector.nextPage"), Glyphs.ChevronRight);
    private TouchIconButton _favorite;
    private Button _describe, _applySuggestion;
    private AiDocumentResult _aiSuggestion;
    private string _suggestionPath;
    private long _suggestionLength;
    private DateTime _suggestionWritten;
    private bool _analyzing, _applyingSuggestion;

    private void BuildInspector()
    {
        _inspector.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        _inspector.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _noSelection.Children.Add(Icon("\uF490", 32));
        var hint = Label(Loc.T("modules.library.inspector.selectPrompt"), 14); hint.TextAlignment = TextAlignment.Center; _noSelection.Children.Add(hint);
        _inspector.Children.Add(_noSelection);
        _inspector.Children.Add(_selectedDetails);
        AutomationProperties.SetName(_noSelection, Loc.T("modules.library.inspector.noSelection"));
        _selectedDetails.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        var details = new StackPanel { Spacing = 16 };
        var previewCard = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(6) };
        _surfaces.Add((previewCard, "IcSurfaceAltBrush"));
        var previewArea = new Grid(); previewCard.Child = previewArea; previewArea.Children.Add(_preview);
        _inspector.SizeChanged += (_, _) => previewArea.Height = Math.Clamp(_inspector.ActualHeight * .56, 160, 560);
        details.Children.Add(_previewSection);
        _previewSection.Children.Add(previewCard);
        var pages = new Grid(); pages.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); pages.ColumnDefinitions.Add(new()); pages.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        pages.Children.Add(_previousPage); Grid.SetColumn(_pageText, 1); pages.Children.Add(_pageText); _pageText.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetColumn(_nextPage, 2); pages.Children.Add(_nextPage); _previewSection.Children.Add(pages);
        _previousPage.Click += async (_, _) => await RunAsync(() => _page > 0 ? LoadPageAsync(_page - 1) : Task.CompletedTask);
        _nextPage.Click += async (_, _) => await RunAsync(() => _page + 1 < _pageCount ? LoadPageAsync(_page + 1) : Task.CompletedTask);
        details.Children.Add(_previewTitle); details.Children.Add(_previewDetails); details.Children.Add(_description);
        details.Children.Add(_subjectLabel);
        _surfaces.Add((_previewDetails, "IcTextSecondaryBrush")); _surfaces.Add((_description, "IcTextSecondaryBrush"));
        _describe = TextButton(Loc.T("modules.library.inspector.aiDescribe"), Glyphs.Assistant, DescribeAsync);
        _describe.Visibility = _host.DocumentAi?.Available == true ? Visibility.Visible : Visibility.Collapsed;
        details.Children.Add(_describe);
        var suggestionContent = new StackPanel { Spacing = 10 };
        suggestionContent.Children.Add(new TextBlock { Text = Loc.T("modules.library.inspector.reviewSuggestion"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        suggestionContent.Children.Add(_suggestedTitle); suggestionContent.Children.Add(_suggestedDescription);
        suggestionContent.Children.Add(_suggestedSubject);
        var suggestions = new Grid { ColumnSpacing = 8 }; suggestions.ColumnDefinitions.Add(new()); suggestions.ColumnDefinitions.Add(new());
        _applySuggestion = TextButton(Loc.T("modules.library.inspector.apply"), Glyphs.SaveStrokes, ApplySuggestionAsync);
        _applySuggestion.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        suggestions.Children.Add(_applySuggestion);
        var cancel = TextButton(Loc.T("modules.library.inspector.cancelSuggestion"), Glyphs.Close, () => { _aiSuggestion = null; _suggestion.Visibility = Visibility.Collapsed; return Task.CompletedTask; });
        Grid.SetColumn(cancel, 1); suggestions.Children.Add(cancel); suggestionContent.Children.Add(suggestions);
        _suggestion.Child = suggestionContent; details.Children.Add(_suggestion); _surfaces.Add((_suggestion, "IcSurfaceAltBrush"));
        var management = new Grid { ColumnSpacing = 6 };
        for (int i = 0; i < 3; i++) management.ColumnDefinitions.Add(new());
        _favorite = ManagementButton(Loc.T("modules.library.inspector.favorite"), "\uF719", () => ToggleFavoriteAsync(_files.SelectedItem as LibraryEntry));
        management.Children.Add(_favorite);
        var rename = ManagementButton(Loc.T("modules.library.window.rename"), "\uF674", RenameAsync); Grid.SetColumn(rename, 1); management.Children.Add(rename);
        var move = ManagementButton(Loc.T("modules.library.inspector.move"), "\uE65A", () => TransferAsync(false)); Grid.SetColumn(move, 2); management.Children.Add(move);
        details.Children.Add(management);
        var more = TextButton(Loc.T("modules.library.inspector.more"), "\uE833", () => Task.CompletedTask);
        var menu = new MenuFlyout();
        AddMenuItem(menu, Loc.T("modules.library.inspector.classify"), Symbol.Edit, () => ClassifyAsync(_files.SelectedItem as LibraryEntry));
        AddMenuItem(menu, Loc.T("modules.library.inspector.copy"), Symbol.Copy, () => TransferAsync(true));
        AddMenuItem(menu, Loc.T("modules.library.inspector.openExplorer"), Symbol.OpenFile, () =>
            _files.SelectedItem is LibraryEntry entry ? OpenExplorerAsync(entry.Path, entry.IsFolder) : Task.CompletedTask);
        more.Flyout = menu; details.Children.Add(more);
        _selectedDetails.Children.Add(new ScrollViewer { Content = details, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        if (Mode != LibraryMode.Save) { Grid.SetRow(_action, 1); _inspector.Children.Add(_action); _action.HorizontalAlignment = HorizontalAlignment.Stretch; }
        AutomationProperties.SetName(_preview, Loc.T("modules.library.inspector.previewAccessibility")); AutomationProperties.SetName(_suggestion, Loc.T("modules.library.inspector.suggestionAccessibility"));
    }

    private TouchIconButton ManagementButton(string label, string glyph, Func<Task> action)
    {
        var button = new TouchIconButton { Label = label, LabelFontSize = 12, Glyph = glyph, IconSize = 18, MinWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch, Height = 68, Padding = new Thickness(4), CornerRadius = new CornerRadius(8) };
        AutomationProperties.SetName(button, label); ToolTipService.SetToolTip(button, label);
        button.Click += async (_, _) => await RunAsync(action);
        return button;
    }
    private void UpdateSelection()
    {
        var entry = _files.SelectedItem as LibraryEntry;
        bool document = entry is { IsFolder: false };
        _selectedDetails.Visibility = document ? Visibility.Visible : Visibility.Collapsed;
        _noSelection.Visibility = document ? Visibility.Collapsed : Visibility.Visible;
        _previewTitle.Text = document ? entry.Name : "";
        _previewDetails.Text = document ? entry.Details : "";
        _previewSection.Visibility = entry?.FileType?.CanPreview == true ? Visibility.Visible : Visibility.Collapsed;
        if (Mode != LibraryMode.Save) _action.Visibility = document ? Visibility.Visible : Visibility.Collapsed;
        _action.IsEnabled = _compactAction.IsEnabled = _ready && !_committing && (Mode == LibraryMode.Save || document);
        bool compact = _root.ActualWidth < 880;
        _compactAction.Visibility = compact && document && Mode != LibraryMode.Save ? Visibility.Visible : Visibility.Collapsed;
        _detailsButton.Visibility = compact && document ? Visibility.Visible : Visibility.Collapsed;
        _describe.Visibility = entry?.FileType == BoardFileType.Native ? Visibility.Visible : Visibility.Collapsed;
        _describe.IsEnabled = _describe.Visibility == Visibility.Visible && !_analyzing && _host.DocumentAi?.SupportsSuggestions == true;
        ToolTipService.SetToolTip(_describe, _host.DocumentAi?.SupportsSuggestions == true ? Loc.T("modules.library.inspector.describeReady") : Loc.T("modules.library.inspector.describeUnavailable"));
        _favorite.IsSelected = document && entry.Favorite;
        _favorite.Label = document && entry.Favorite ? Loc.T("modules.library.inspector.favorited") : Loc.T("modules.library.inspector.favorite");
        ToolTipService.SetToolTip(_favorite, document && entry.Favorite ? Loc.T("modules.library.inspector.removeFavorite") : Loc.T("modules.library.inspector.addFavorite"));
        UpdatePageButtons();
    }
    private void UpdatePageButtons()
    {
        _previousPage.IsEnabled = _pageLoad is null && _page > 0;
        _nextPage.IsEnabled = _pageLoad is null && _pageCount > _page + 1;
        if (_pageCount == 0) _pageText.Text = Loc.T("modules.library.inspector.readingPages");
    }
    private async void OnCardFavoriteClick(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: LibraryEntry entry }) await RunAsync(() => ToggleFavoriteAsync(entry));
    }
    private void OnThumbnailSizeChanged(object sender, SizeChangedEventArgs args) => SizeThumbnail((Border)sender);
    private static void SizeThumbnail(Border card)
    {
        double height = card.ActualWidth * 9 / 16;
        if (height > 0 && (double.IsNaN(card.Height) || Math.Abs(card.Height - height) > .5)) card.Height = height;
    }
    private async Task ToggleFavoriteAsync(LibraryEntry entry)
    {
        if (entry is null || entry.IsFolder) return;
        int removed = _store.State.Favorites.RemoveAll(path => path.Equals(entry.Path, StringComparison.OrdinalIgnoreCase));
        if (removed == 0) _store.State.Favorites.Add(entry.Path);
        entry.Favorite = removed == 0;
        UpdateSelection(); await _store.SaveAsync();
        _status.Text = entry.Favorite ? Loc.T("modules.library.inspector.favoriteAdded") : Loc.T("modules.library.inspector.favoriteRemoved");
        if (_category == CategoryFavorites) await RefreshAsync();
    }
    private LibraryEntry EntryFrom(DependencyObject source)
    {
        LibraryEntry candidate = null;
        for (var current = source; current is not null && current != _files; current = VisualTreeHelper.GetParent(current))
        {
            if (current is ButtonBase) return null;
            if (current is FrameworkElement { DataContext: LibraryEntry entry }) candidate = entry;
        }
        return candidate;
    }
    private void OnEntryContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not SelectorItem { Content: LibraryEntry entry } container) return;
        _files.SelectedItem = entry;
        var menu = new MenuFlyout();
        if (entry.IsFolder) AddMenuItem(menu, Loc.T("modules.library.inspector.openFolder"), Symbol.Folder, () => NavigateAsync(entry.Path));
        else
        {
            if (Mode != LibraryMode.Save) AddMenuItem(menu, Loc.T("modules.library.window.openAction"), Symbol.OpenFile, CommitAsync);
            if (_store.CanClassify(entry))
                AddMenuItem(menu, Loc.T("modules.library.inspector.classify"), Symbol.Edit, () => ClassifyAsync(entry));
            if (_category == CategoryFavorites || _category == CategoryRecent)
                AddMenuItem(menu, Loc.T("modules.library.inspector.openFileLocation"), Symbol.Folder, () => OpenContainingFolderAsync(entry));
            AddMenuItem(menu, entry.Favorite ? Loc.T("modules.library.inspector.removeFavorite") : Loc.T("modules.library.inspector.addFavorite"), Symbol.Favorite, () => ToggleFavoriteAsync(entry));
            AddMenuItem(menu, Loc.T("modules.library.inspector.moveTo"), Symbol.MoveToFolder, () => TransferAsync(false));
            AddMenuItem(menu, Loc.T("modules.library.inspector.copy"), Symbol.Copy, () => TransferAsync(true));
        }
        AddMenuItem(menu, Loc.T("modules.library.inspector.openExplorer"), Symbol.Folder, () => OpenExplorerAsync(entry.Path, entry.IsFolder));
        AddMenuItem(menu, Loc.T("modules.library.inspector.renameMenu"), Symbol.Rename, RenameAsync);
        menu.ShowAt(container); args.Handled = true;
    }

    private void OnLocationContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not SelectorItem { Content: LibraryLocation location } container) return;
        var menu = new MenuFlyout();
        if (location.Path is { } path)
        {
            AddMenuItem(menu, Loc.T("modules.library.inspector.openFolder"), Symbol.Folder, () => NavigateAsync(path));
            AddMenuItem(menu, Loc.T("modules.library.inspector.openExplorer"), Symbol.Folder, () => OpenExplorerAsync(path, isFolder: true));
            if (!string.Equals(path, _host.DefaultDirectory, StringComparison.OrdinalIgnoreCase))
                AddMenuItem(menu, Loc.T("modules.library.inspector.removeFromSidebar"), Symbol.Remove, async () =>
                {
                    _store.State.Locations.RemoveAll(item => string.Equals(item, path, StringComparison.OrdinalIgnoreCase));
                    UpdateLocations();
                    await _store.SaveAsync();
                });
        }
        else
            AddMenuItem(menu, Loc.T("modules.library.window.open", location.Title), Symbol.Folder, () => NavigateAsync(null, location.Title));
        AddMenuItem(menu, Loc.T("modules.library.window.refresh"), Symbol.Refresh, () => NavigateAsync(location.Path, location.Title));
        menu.ShowAt(container);
        args.Handled = true;
    }

    private async Task OpenContainingFolderAsync(LibraryEntry entry)
    {
        string folder = Path.GetDirectoryName(entry.Path);
        if (folder is null || !Directory.Exists(folder)) throw new DirectoryNotFoundException(Loc.T("modules.library.window.folderMissing"));
        await NavigateAsync(folder);
        if (_closed || _category != CategoryFolder || !string.Equals(_folder, folder, StringComparison.OrdinalIgnoreCase)) return;
        if (_entries.FirstOrDefault(item => string.Equals(item.Path, entry.Path, StringComparison.OrdinalIgnoreCase)) is { } selected)
        {
            _files.SelectedItem = selected;
            _files.ScrollIntoView(selected);
        }
    }

    private static Task OpenExplorerAsync(string path, bool isFolder)
    {
        if (isFolder ? !Directory.Exists(path) : !File.Exists(path))
            throw new IOException(Loc.T("modules.library.window.fileMissing"));
        var start = isFolder
            ? new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }
            : new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = true, ArgumentList = { "/select,", path } };
        using var process = System.Diagnostics.Process.Start(start);
        return Task.CompletedTask;
    }
    private void AddMenuItem(MenuFlyout menu, string label, Symbol icon, Func<Task> action)
    {
        var item = new MenuFlyoutItem { Text = label, Icon = new SymbolIcon(icon) };
        item.Click += async (_, _) => await RunAsync(action); menu.Items.Add(item);
    }

    private async Task DescribeAsync()
    {
        if (_analyzing || _host.DocumentAi?.SupportsSuggestions != true || _files.SelectedItem is not LibraryEntry { IsFolder: false } entry) return;
        if (entry.FileType != BoardFileType.Native) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _aiLoad = request; _analyzing = true; UpdateSelection();
        _status.Text = Loc.T("modules.library.inspector.generating");
        try
        {
            var file = new FileInfo(entry.Path); long length = file.Length; DateTime written = file.LastWriteTimeUtc;
            var metadata = await BoardService.ReadArchiveMetadataAsync(entry.Path, request.Token);
            _suggestionLevel = AcademicSubjects.Levels.Contains(metadata?.EducationLevel) ? metadata.EducationLevel : _store.State.EducationLevel;
            var result = await _host.DocumentAi.DescribeAsync(new(entry.Path) { PreviewOnly = true, EducationLevel = _suggestionLevel }, request.Token);
            if (request.IsCancellationRequested || _closed || !ReferenceEquals(_files.SelectedItem, entry)) return;
            _aiSuggestion = result; _suggestionPath = entry.Path; _suggestionLength = length; _suggestionWritten = written;
            _suggestedTitle.Text = result.Title; _suggestedDescription.Text = result.Description;
            string[] subjectValues = new[] { CategoryUncategorized }.Concat(AcademicSubjects.For(_suggestionLevel)).ToArray();
            _suggestedSubjectValues = subjectValues;
            _suggestedSubject.ItemsSource = subjectValues.Select(value => value == CategoryUncategorized ? value : AcademicSubjects.SubjectLabel(value)).ToArray();
            int subjectIndex = 0;
            if (AcademicSubjects.IsValid(_suggestionLevel, result.Subject)) subjectIndex = Array.IndexOf(subjectValues, result.Subject);
            else if (AcademicSubjects.IsValid(_suggestionLevel, metadata?.Subject)) subjectIndex = Array.IndexOf(subjectValues, metadata.Subject);
            _suggestedSubject.SelectedIndex = subjectIndex >= 0 ? subjectIndex : 0;
            _suggestion.Visibility = Visibility.Visible; _status.Text = Loc.T("modules.library.inspector.suggestionReady");
        }
        finally { if (ReferenceEquals(_aiLoad, request)) _aiLoad = null; _analyzing = false; if (!_closed) UpdateSelection(); }
    }
    private async Task ApplySuggestionAsync()
    {
        if (_applyingSuggestion || _aiSuggestion is null || _files.SelectedItem is not LibraryEntry entry
            || !entry.Path.Equals(_suggestionPath, StringComparison.OrdinalIgnoreCase)) return;
        string title = _suggestedTitle.Text.Trim();
        LibraryStore.NamedPath(System.IO.Path.GetDirectoryName(entry.Path), title, BoardFileType.Native.Extension);
        _applyingSuggestion = true; _applySuggestion.IsEnabled = false;
        try
        {
            int subjectIndex = _suggestedSubject.SelectedIndex;
            string subject = subjectIndex > 0 && subjectIndex < _suggestedSubjectValues.Length
                ? _suggestedSubjectValues[subjectIndex] : CategoryUncategorized;
            string path = await BoardService.UpdateArchiveDetailsAsync(entry.Path, title, _suggestedDescription.Text.Trim(),
                _suggestionLength, _suggestionWritten, _suggestionLevel, subject == CategoryUncategorized ? "" : subject, true, _lifetime.Token);
            RelocatePaths(entry.Path, path); await _store.SaveAsync();
            _host.DocumentAi?.Completed(_aiSuggestion with { OriginalPath = entry.Path, Path = path, Title = title,
                Description = _suggestedDescription.Text.Trim(), CompletedAtUtc = DateTimeOffset.UtcNow });
            _aiSuggestion = null; _suggestion.Visibility = Visibility.Collapsed;
            await RefreshAsync();
            _files.SelectedItem = _entries.FirstOrDefault(item => item.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
            _status.Text = Loc.T("modules.library.inspector.suggestionApplied");
        }
        finally { _applyingSuggestion = false; if (!_closed) _applySuggestion.IsEnabled = true; }
    }

    private async Task ClassifyAsync(LibraryEntry entry)
    {
        if (!_store.CanClassify(entry)) return;
        var stamp = new FileInfo(entry.Path);
        long length = stamp.Length;
        DateTime written = stamp.LastWriteTimeUtc;
        var metadata = await _store.ReadMetadataAsync(entry.Path, _lifetime.Token);
        if (_closed) return;
        var levels = new ComboBox { Header = Loc.T("modules.library.inspector.level"),
            ItemsSource = AcademicSubjects.Levels.Select(AcademicSubjects.LevelLabel).ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch };
        var subjects = new ComboBox { Header = Loc.T("modules.library.inspector.subject"), HorizontalAlignment = HorizontalAlignment.Stretch };
        levels.SelectionChanged += (_, _) =>
        {
            subjects.ItemsSource = SubjectValues(LevelAt(levels.SelectedIndex)).Select(SubjectDisplay).ToArray();
            subjects.SelectedIndex = 0;
        };
        int initialLevel = 0;
        for (int index = 0; index < AcademicSubjects.Levels.Count; index++)
        {
            if (AcademicSubjects.Levels[index] == (AcademicSubjects.Levels.Contains(metadata?.EducationLevel) ? metadata.EducationLevel : _store.State.EducationLevel))
            {
                initialLevel = index;
                break;
            }
        }
        levels.SelectedIndex = initialLevel;
        string initialLevelValue = LevelAt(initialLevel);
        if (AcademicSubjects.IsValid(initialLevelValue, metadata?.Subject))
        {
            int subjectIndex = Array.IndexOf(SubjectValues(initialLevelValue), metadata.Subject);
            if (subjectIndex >= 0) subjects.SelectedIndex = subjectIndex;
        }
        var dialog = new ContentDialog { Title = Loc.T("modules.library.inspector.classification"), Content = new StackPanel { Spacing = 12, Children = { levels, subjects } },
            PrimaryButtonText = Loc.T("modules.library.inspector.save"), CloseButtonText = Loc.T("modules.library.window.cancel"), XamlRoot = _root.XamlRoot };
        LocalizedTypography.Apply(dialog);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || _closed) return;
        string level = LevelAt(levels.SelectedIndex);
        string[] subjectValues = SubjectValues(level);
        int selectedSubject = subjects.SelectedIndex;
        string subject = selectedSubject > 0 && selectedSubject < subjectValues.Length ? subjectValues[selectedSubject] : CategoryUncategorized;
        await _store.WriteClassificationAsync(entry, level, subject == CategoryUncategorized ? "" : subject,
            length, written, _lifetime.Token);
        await RefreshAsync();

        string[] SubjectValues(string value) => new[] { CategoryUncategorized }.Concat(AcademicSubjects.For(value)).ToArray();
        string SubjectDisplay(string value) => value == CategoryUncategorized ? value : AcademicSubjects.SubjectLabel(value);
        string LevelAt(int index) => index >= 0 && index < AcademicSubjects.Levels.Count ? AcademicSubjects.Levels[index] : AcademicSubjects.DefaultLevel;
    }
}

