using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Ink;
using InkCanvas.Controls.Lifecycle;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.Modules.Pdf;

public sealed partial class PdfWindow
{
    private readonly StackPanel _fileCommands = CommandGroup(), _readingCommands = CommandGroup(), _documentCommands = CommandGroup();
    private readonly List<ToolbarOverflow> _overflowCommands = new();
    private readonly Dictionary<FrameworkElement, double> _commandWidths = new();
    private TouchIconButton _openButton, _previousPage, _nextPage, _zoomOut, _zoomIn, _fitToggle, _searchButton, _readButton;
    private SplitButton _saveButton;
    private TouchIconButton _moreButton;
    private ToggleMenuFlyoutItem _readMenuItem;
    private Func<Task> _openDocument;
    private InkTool _writingTool = InkTool.Pen;

    private sealed record ToolbarOverflow(StackPanel Group, FrameworkElement[] Controls, MenuFlyoutItemBase[] MenuItems,
        bool ReaderOnly);

    private static StackPanel CommandGroup() => new()
    {
        Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center,
    };

    private TouchIconButton Command(string label, string glyph, Action action)
    {
        var button = new TouchIconButton
        {
            Label = label, ShowLabel = false, Glyph = glyph, IconFont = "Segoe Fluent Icons",
            Width = 40, Height = 40, MinWidth = 40, MinHeight = 40, IconSize = 18, Padding = new Thickness(6),
        };
        AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
        button.Click += (_, _) => action();
        _commandButtons.Add(button);
        return button;
    }

    private TouchIconButton Command(string label, Symbol symbol, Action action) => Command(label, ((char)symbol).ToString(), action);

    private static IconElement NativeIcon(Symbol symbol) => new SymbolIcon(symbol) { RenderTransform = new ScaleTransform { ScaleX = .8, ScaleY = .8 }, RenderTransformOrigin = new(.5, .5) };

    private static MenuFlyoutItem MenuCommand(string title, Symbol symbol, Action action, bool enabled = true)
    {
        var item = new MenuFlyoutItem { Text = title, Icon = new SymbolIcon(symbol), IsEnabled = enabled };
        item.Click += (_, _) => action();
        return item;
    }

    private void ConfigureToolbar(Func<Task> open, Func<Task> import)
    {
        _openDocument = open;
        _commandHost.Height = 44;
        _commandHost.Padding = new Thickness(8, 0, 8, 0);
        _commandHost.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        _commandHost.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _commandHost.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        _fileCommands.HorizontalAlignment = HorizontalAlignment.Left;
        _readingCommands.HorizontalAlignment = HorizontalAlignment.Center;
        _documentCommands.HorizontalAlignment = HorizontalAlignment.Right;
        _commandHost.Children.Add(_fileCommands);
        Grid.SetColumn(_readingCommands, 1); _commandHost.Children.Add(_readingCommands);
        Grid.SetColumn(_documentCommands, 2); _commandHost.Children.Add(_documentCommands);
        _root.Children.Add(_commandHost);
        AutomationProperties.SetName(_commandHost, Loc.T("modules.pdf.toolbar.name"));

        _sidebarToggle = Command(Loc.T("modules.pdf.toolbar.toggleSidebar"), Symbol.List, () => SetSidebarOpen(!_split.IsPaneOpen));
        _organizerToggle = Command(Loc.T("modules.pdf.toolbar.pageView"), Symbol.ViewAll, () => SetOrganizerOpen(!_organizerOpen));
        ToolTipService.SetToolTip(_organizerToggle, Loc.T("modules.pdf.toolbar.pageViewTooltip"));
        _openButton = Command(Loc.T("modules.pdf.toolbar.open"), Symbol.OpenFile, async () => await open());
        ToolTipService.SetToolTip(_openButton, Loc.T("modules.pdf.toolbar.openTooltip"));
        var saveMenu = new MenuFlyout();
        saveMenu.Items.Add(MenuCommand(Loc.T("modules.pdf.toolbar.saveShortcut"), Symbol.Save, async () => await SaveAsync()));
        saveMenu.Items.Add(MenuCommand(Loc.T("modules.pdf.toolbar.saveAsShortcut"), Symbol.SaveLocal, async () => await SaveAsync(true)));
        _saveButton = new SplitButton
        {
            Content = NativeIcon(Symbol.Save), Flyout = saveMenu, MinWidth = 72, MinHeight = 40, Padding = new Thickness(8, 4, 8, 4),
            IsEnabled = true, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
        };
        AutomationProperties.SetName(_saveButton, Loc.T("modules.pdf.toolbar.save"));
        ToolTipService.SetToolTip(_saveButton, _file.ReadOnly || _file.IsProtected ? Loc.T("modules.pdf.toolbar.saveAsShortcut") : Loc.T("modules.pdf.toolbar.saveTooltip"));
        _saveButton.Click += async (_, _) => await SaveAsync();
        _fileCommands.Children.Add(_sidebarToggle); _fileCommands.Children.Add(_organizerToggle);
        _fileCommands.Children.Add(_openButton); _fileCommands.Children.Add(_saveButton);

        _previousPage = Command(Loc.T("modules.pdf.toolbar.previousPage"), Symbol.Back, () => NavigatePage(-1));
        _nextPage = Command(Loc.T("modules.pdf.toolbar.nextPage"), Symbol.Forward, () => NavigatePage(1));
        _zoomOut = Command(Loc.T("modules.pdf.toolbar.zoomOut"), Symbol.ZoomOut, () => ZoomBy(.8f));
        _zoomIn = Command(Loc.T("modules.pdf.toolbar.zoomIn"), Symbol.ZoomIn, () => ZoomBy(1.25f));
        _fitToggle = Command(Loc.T("modules.pdf.toolbar.fitToggle"), "\uE9A6", () => Fit(_fitMode == FitMode.Width ? FitMode.Page : FitMode.Width));
        ToolTipService.SetToolTip(_zoomOut, Loc.T("modules.pdf.toolbar.zoomOutShortcut"));
        ToolTipService.SetToolTip(_zoomIn, Loc.T("modules.pdf.toolbar.zoomInShortcut"));
        ToolTipService.SetToolTip(_zoom, Loc.T("modules.pdf.toolbar.zoomTooltip"));
        AutomationProperties.SetName(_zoom, Loc.T("modules.pdf.toolbar.zoomName"));
        var zoomMenu = new MenuFlyout();
        AddZoomCommands(zoomMenu.Items);
        _zoom.Flyout = zoomMenu;
        var layout = Command(Loc.T("modules.pdf.toolbar.pageLayout"), "\uE8A9", () => { });
        var layoutMenu = new MenuFlyout();
        (_singleLayout, _doubleLayout, _coverLayout) = AddLayoutCommands(layoutMenu.Items);
        layout.Flyout = layoutMenu;
        foreach (var control in new UIElement[] { _previousPage, _pageNumber, _pageCount, _nextPage, _zoomOut, _zoom, _zoomIn, _fitToggle })
            _readingCommands.Children.Add(control);
        _readingCommands.Children.Add(layout);

        _searchButton = Command(Loc.T("modules.pdf.toolbar.search"), Symbol.Find, OpenSearch);
        ToolTipService.SetToolTip(_searchButton, Loc.T("modules.pdf.toolbar.searchTooltip"));
        _readButton = Command(Loc.T("modules.pdf.toolbar.readingMode"), "\uE736", ToggleReadMode);
        ToolTipService.SetToolTip(_readButton, Loc.T("modules.pdf.toolbar.readingModeTooltip"));
        _spacingButton = Command(Loc.T("modules.pdf.toolbar.spacing"), "\uE8A9", () => { });
        _spacingButton.IsEnabled = CanEditPdfPages;
        _spacingButton.Visibility = CanEditPdfPages ? Visibility.Visible : Visibility.Collapsed;
        var spacingMenu = new MenuFlyout();
        (_insertSpacingItem, _guideItem) = AddSpacingCommands(spacingMenu.Items);
        _spacingButton.Flyout = spacingMenu;
        var importContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        importContent.Children.Add(NativeIcon(Symbol.Import));
        importContent.Children.Add(new TextBlock { Text = Loc.T("modules.pdf.toolbar.importToBoard"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        var importMenu = new MenuFlyout();
        importMenu.Items.Add(MenuCommand(Loc.T("modules.pdf.toolbar.importByPage"), Symbol.Page, async () => await import()));
        importMenu.Items.Add(MenuCommand(RegionImportLabel, Symbol.Crop, BeginRegionSelection));
        var importButton = new SplitButton
        {
            Content = importContent, Flyout = importMenu, MinHeight = 40, Padding = new Thickness(8, 4, 8, 4), CornerRadius = new CornerRadius(8),
            Visibility = _file.PermitsCopy ? Visibility.Visible : Visibility.Collapsed,
        };
        AutomationProperties.SetName(importButton, Loc.T("modules.pdf.toolbar.importToBoard"));
        ToolTipService.SetToolTip(importButton, Loc.T("modules.pdf.toolbar.importTooltip"));
        importButton.Click += async (_, _) => await import();
        _moreButton = Command(Loc.T("modules.pdf.toolbar.more"), Symbol.More, () => { });
        foreach (var control in new UIElement[] { _searchButton, _readButton, _spacingButton, importButton, _moreButton })
            _documentCommands.Children.Add(control);
        ConfigureOverflow(layout, importButton, open, import);
        DeferredLayout.Observe(_commandHost, UpdateToolbarLayout);
        // Templates and the zoom label can finish measuring after the host
        // resize. Refit when a group's actual width changes as well.
        foreach (var group in new[] { _fileCommands, _readingCommands, _documentCommands })
            DeferredLayout.Observe(group, UpdateToolbarLayout);
    }

    private void AddZoomCommands(IList<MenuFlyoutItemBase> items)
    {
        items.Add(MenuCommand(Loc.T("modules.pdf.toolbar.fitWidth"), Symbol.FullScreen, () => Fit(FitMode.Width)));
        items.Add(MenuCommand(Loc.T("modules.pdf.toolbar.fitPageShortcut"), Symbol.FullScreen, () => Fit(FitMode.Page)));
        items.Add(new MenuFlyoutSeparator());
        foreach (int percentage in new[] { 50, 75, 100, 125, 150, 200, 400 })
        {
            var preset = new MenuFlyoutItem { Text = percentage + "%" };
            preset.Click += (_, _) =>
            {
                float current = MathF.Sqrt(MathF.Abs(Controller.ViewTransform.GetDeterminant()));
                ZoomBy(percentage / 100f / current);
            };
            items.Add(preset);
        }
    }

    private (ToggleMenuFlyoutItem Insert, ToggleMenuFlyoutItem Guide) AddSpacingCommands(IList<MenuFlyoutItemBase> items)
    {
        var insert = new ToggleMenuFlyoutItem { Text = Loc.T("modules.pdf.spacing.insertVerticalSpace") };
        var guide = new ToggleMenuFlyoutItem { Text = Loc.T("modules.pdf.spacing.drawGuide") };
        insert.Click += (_, _) => SetSpacingTool(_spacingTool == SpacingTool.Insert ? SpacingTool.None : SpacingTool.Insert);
        guide.Click += (_, _) => SetSpacingTool(_spacingTool == SpacingTool.Guide ? SpacingTool.None : SpacingTool.Guide);
        items.Add(insert);
        items.Add(guide);
        items.Add(MenuCommand(Loc.T("modules.pdf.toolbar.exitSpacingTool"), Symbol.Cancel, () => SetSpacingTool(SpacingTool.None)));
        return (insert, guide);
    }

    private void ConfigureOverflow(TouchIconButton layout, SplitButton importButton, Func<Task> open, Func<Task> import)
    {
        var menu = new MenuFlyout();
        var previous = MenuCommand(Loc.T("modules.pdf.toolbar.previousPage"), Symbol.Back, () => NavigatePage(-1));
        var next = MenuCommand(Loc.T("modules.pdf.toolbar.nextPage"), Symbol.Forward, () => NavigatePage(1));
        var save = MenuCommand(Loc.T("modules.pdf.toolbar.saveShortcut"), Symbol.Save, async () => await SaveAsync());
        var saveAs = MenuCommand(Loc.T("modules.pdf.toolbar.saveAsShortcut"), Symbol.SaveLocal, async () => await SaveAsync(true));
        var zoom = new MenuFlyoutSubItem { Text = Loc.T("modules.pdf.toolbar.zoom") };
        AddZoomCommands(zoom.Items);
        var layouts = new MenuFlyoutSubItem { Text = Loc.T("modules.pdf.toolbar.pageLayout") };
        var (single, spread, cover) = AddLayoutCommands(layouts.Items);
        var organizer = MenuCommand(Loc.T("modules.pdf.organizer.title"), Symbol.ViewAll, () => SetOrganizerOpen(!_organizerOpen));
        _readMenuItem = new ToggleMenuFlyoutItem { Text = Loc.T("modules.pdf.toolbar.readingMode") };
        _readMenuItem.Click += (_, _) => ToggleReadMode();

        // Reserve room for page navigation and frequent reader commands before secondary tools.
        Add(_readingCommands, [_previousPage, _nextPage], [previous, next]);
        Add(_fileCommands, [_sidebarToggle], [MenuCommand(Loc.T("modules.pdf.toolbar.toggleSidebar"), Symbol.List, () => SetSidebarOpen(!_split.IsPaneOpen))], readerOnly: true);
        Add(_fileCommands, [_saveButton], [save, saveAs], readerOnly: false);
        Add(_readingCommands, [_zoom], [zoom]);
        Add(_fileCommands, [_organizerToggle], [organizer], readerOnly: false);
        Add(_readingCommands, [layout], [layouts]);
        Add(_fileCommands, [_openButton], [MenuCommand(Loc.T("modules.pdf.toolbar.openTooltip"), Symbol.OpenFile, async () => await open())], readerOnly: false);
        Add(_documentCommands, [_searchButton], [MenuCommand(Loc.T("modules.pdf.contextMenu.searchDocumentShortcut"), Symbol.Find, OpenSearch)]);
        Add(_documentCommands, [_readButton], [_readMenuItem]);
        Add(_readingCommands, [_zoomOut, _zoomIn], [MenuCommand(Loc.T("modules.pdf.toolbar.zoomOut"), Symbol.ZoomOut, () => ZoomBy(.8f)),
            MenuCommand(Loc.T("modules.pdf.toolbar.zoomIn"), Symbol.ZoomIn, () => ZoomBy(1.25f))]);
        Add(_readingCommands, [_fitToggle], [MenuCommand(Loc.T("modules.pdf.toolbar.fitWidth"), Symbol.FullScreen, () => Fit(FitMode.Width)),
            MenuCommand(Loc.T("modules.pdf.toolbar.fitPage"), Symbol.FullScreen, () => Fit(FitMode.Page))]);
        var spacing = new MenuFlyoutSubItem { Text = Loc.T("modules.pdf.toolbar.spacing") };
        var (insert, guide) = AddSpacingCommands(spacing.Items);
        if (CanEditPdfPages) Add(_documentCommands, [_spacingButton], [spacing]);
        if (_file.PermitsCopy) Add(_documentCommands, [importButton], [MenuCommand(Loc.T("modules.pdf.toolbar.importByPage"), Symbol.Page, async () => await import())]);

        var crop = MenuCommand(RegionImportLabel, Symbol.Crop, BeginRegionSelection);
        var backToReader = MenuCommand(Loc.T("modules.pdf.toolbar.backToReading"), Symbol.Back, () => SetOrganizerOpen(false));
        if (_file.PermitsCopy) menu.Items.Add(crop);
        menu.Items.Add(backToReader);
        var clear = MenuCommand(Loc.T("modules.pdf.toolbar.clearScreen"), Symbol.Delete, () => ClearCanvas(inkOnly: false));
        var clearInk = MenuCommand(Loc.T("modules.pdf.toolbar.clearInkOnly"), Symbol.Remove, () => ClearCanvas(inkOnly: true));
        if (CanEdit)
        {
            menu.Items.Add(clear);
            menu.Items.Add(clearInk);
        }
        menu.Opening += (_, _) =>
        {
            previous.IsEnabled = _previousPage.IsEnabled;
            next.IsEnabled = _nextPage.IsEnabled;
            save.IsEnabled = saveAs.IsEnabled = _saveButton.IsEnabled;
            organizer.Text = _organizerOpen ? Loc.T("modules.pdf.toolbar.backToReading") : Loc.T("modules.pdf.organizer.title");
            crop.Visibility = _organizerOpen ? Visibility.Collapsed : Visibility.Visible;
            backToReader.Visibility = _organizerOpen && _organizerToggle.Visibility == Visibility.Visible
                ? Visibility.Visible : Visibility.Collapsed;
            clear.Visibility = clearInk.Visibility = crop.Visibility;
            single.IsChecked = _singleLayout.IsChecked;
            spread.IsChecked = _doubleLayout.IsChecked;
            cover.IsChecked = _coverLayout.IsChecked;
            cover.IsEnabled = _coverLayout.IsEnabled;
            insert.IsChecked = _insertSpacingItem.IsChecked;
            guide.IsChecked = _guideItem.IsChecked;
        };
        _moreButton.Flyout = menu;

        void Add(StackPanel group, FrameworkElement[] controls, MenuFlyoutItemBase[] items, bool readerOnly = true)
        {
            foreach (var item in items) menu.Items.Add(item);
            _overflowCommands.Add(new(group, controls, items, readerOnly));
        }
    }

    private void UpdateToolbarLayout()
    {
        if (_closed || !_commandHost.IsLoaded) return;
        double available = _commandHost.ActualWidth - _commandHost.Padding.Left - _commandHost.Padding.Right;
        if (available <= 0) return;

        double file = 0;
        double reading = _organizerOpen ? 0 : WidthOf(_pageNumber, _readingCommands) + WidthOf(_pageCount, _readingCommands);
        double document = WidthOf(_moreButton, _documentCommands);
        foreach (var command in _overflowCommands)
        {
            bool eligible = !command.ReaderOnly || !_organizerOpen;
            double width = 0;
            foreach (var control in command.Controls) width += WidthOf(control, command.Group);
            bool fits = eligible && file + reading + document + width <= available;
            var inline = fits ? Visibility.Visible : Visibility.Collapsed;
            var inMenu = eligible && !fits ? Visibility.Visible : Visibility.Collapsed;
            foreach (var control in command.Controls)
                if (control.Visibility != inline) control.Visibility = inline;
            foreach (var item in command.MenuItems)
                if (item.Visibility != inMenu) item.Visibility = inMenu;
            if (!fits) continue;
            if (command.Group == _fileCommands) file += width;
            else if (command.Group == _readingCommands) reading += width;
            else document += width;
        }
        bool centerReading = reading + 2 * Math.Max(file, document) <= available;
        if (_commandHost.ColumnDefinitions[0].Width.IsStar == centerReading) return;
        var star = new GridLength(1, GridUnitType.Star);
        _commandHost.ColumnDefinitions[0].Width = _commandHost.ColumnDefinitions[2].Width = centerReading ? star : GridLength.Auto;
        _commandHost.ColumnDefinitions[1].Width = centerReading ? GridLength.Auto : star;
    }

    private double WidthOf(FrameworkElement control, StackPanel group)
    {
        double margin = control.Margin.Left + control.Margin.Right;
        double minimum = (double.IsNaN(control.Width) ? control.MinWidth : Math.Max(control.Width, control.MinWidth)) + margin;
        if (control.Visibility != Visibility.Visible)
            return Math.Max(_commandWidths.GetValueOrDefault(control), minimum) + group.Spacing;

        control.Measure(new Windows.Foundation.Size(double.PositiveInfinity, _commandHost.Height));
        // A constrained measure can understate the width of an applied
        // template. Keep room for the width actually arranged by WinUI.
        double width = Math.Max(minimum, Math.Max(control.DesiredSize.Width, control.ActualWidth + margin));
        _commandWidths[control] = width;
        return width + group.Spacing;
    }

    private void CommitPageNumber()
    {
        if (_closed || _pageChanging || Controller is null) return;
        if (!_organizerOpen && int.TryParse(_pageNumber.Text, out int page))
        {
            int target = Math.Clamp(page, 1, _layout.Count) - 1;
            if (target != PageIndex) GoToPage(target);
        }
        string current = (PageIndex + 1).ToString();
        if (_pageNumber.Text != current) _pageNumber.Text = current;
    }

    private void ToggleReadMode()
    {
        if (Controller is null) return;
        if (IsRegionSelecting) { CancelRegionSelection(); return; }
        if (_spacingTool != SpacingTool.None) { SetSpacingTool(SpacingTool.None); return; }
        Controller.Tool = Controller.Tool == InkTool.Pan ? _writingTool : InkTool.Pan;
        UpdateReadingControls();
    }

    private void UpdateReadingControls()
    {
        if (_closed || Controller is null) return;
        UpdateThumbnailSelection();
        _previousPage.IsEnabled = _layout.AdjacentPage(_pageIndex, -1) != _pageIndex && _layout.SpreadBounds(_pageIndex).Top > 0;
        _nextPage.IsEnabled = _layout.SpreadBounds(_pageIndex).Bottom < _layout.Height;
        bool reading = Controller.Tool == InkTool.Pan;
        if (!reading) _writingTool = Controller.Tool;
        _readButton.IsSelected = _readMenuItem.IsChecked = reading;
        ToolTipService.SetToolTip(_fitToggle, _fitMode == FitMode.Width ? Loc.T("modules.pdf.toolbar.toggleFitPage") : Loc.T("modules.pdf.toolbar.toggleFitWidth"));
    }
}
