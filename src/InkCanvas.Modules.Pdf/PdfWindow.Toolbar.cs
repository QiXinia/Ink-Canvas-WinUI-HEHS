using InkCanvas.Controls.Controls;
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
        AutomationProperties.SetName(_commandHost, "PDF 阅读工具栏");

        _sidebarToggle = Command("显示或隐藏 PDF 侧栏", Symbol.List, () => SetSidebarOpen(!_split.IsPaneOpen));
        _organizerToggle = Command("页面视图", Symbol.ViewAll, () => SetOrganizerOpen(!_organizerOpen));
        ToolTipService.SetToolTip(_organizerToggle, "页面视图 · 管理 PDF 页面");
        _openButton = Command("打开", Symbol.OpenFile, async () => await open());
        ToolTipService.SetToolTip(_openButton, "打开 PDF (Ctrl+O)");
        var saveMenu = new MenuFlyout();
        saveMenu.Items.Add(MenuCommand("保存 (Ctrl+S)", Symbol.Save, async () => await SaveAsync()));
        saveMenu.Items.Add(MenuCommand("另存为… (Ctrl+Shift+S)", Symbol.SaveLocal, async () => await SaveAsync(true)));
        _saveButton = new SplitButton
        {
            Content = NativeIcon(Symbol.Save), Flyout = saveMenu, MinHeight = 40, Padding = new Thickness(8, 4, 8, 4),
            IsEnabled = !_file.ReadOnly, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
        };
        AutomationProperties.SetName(_saveButton, "保存 PDF");
        ToolTipService.SetToolTip(_saveButton, _file.ReadOnly ? "此 PDF 只允许查看" : "保存 PDF (Ctrl+S)，展开可另存为");
        _saveButton.Click += async (_, _) => await SaveAsync();
        _fileCommands.Children.Add(_sidebarToggle); _fileCommands.Children.Add(_organizerToggle);
        _fileCommands.Children.Add(_openButton); _fileCommands.Children.Add(_saveButton);

        _previousPage = Command("上一页", Symbol.Back, () => NavigatePage(-1));
        _nextPage = Command("下一页", Symbol.Forward, () => NavigatePage(1));
        _zoomOut = Command("缩小", Symbol.ZoomOut, () => ZoomBy(.8f));
        _zoomIn = Command("放大", Symbol.ZoomIn, () => ZoomBy(1.25f));
        _fitToggle = Command("切换整页或页宽", "\uE9A6", () => Fit(_fitMode == FitMode.Width ? FitMode.Page : FitMode.Width));
        ToolTipService.SetToolTip(_zoomOut, "缩小 (Ctrl+-)");
        ToolTipService.SetToolTip(_zoomIn, "放大 (Ctrl++)");
        ToolTipService.SetToolTip(_zoom, "缩放比例 · Ctrl + 滚轮缩放 · 拖动浏览页面");
        AutomationProperties.SetName(_zoom, "PDF 缩放比例");
        var zoomMenu = new MenuFlyout();
        AddZoomCommands(zoomMenu.Items);
        _zoom.Flyout = zoomMenu;
        var layout = Command("页面布局与旋转", "\uE8A9", () => { });
        var layoutMenu = new MenuFlyout();
        (_singleLayout, _doubleLayout, _coverLayout) = AddLayoutCommands(layoutMenu.Items);
        layout.Flyout = layoutMenu;
        foreach (var control in new UIElement[] { _previousPage, _pageNumber, _pageCount, _nextPage, _zoomOut, _zoom, _zoomIn, _fitToggle })
            _readingCommands.Children.Add(control);
        _readingCommands.Children.Add(layout);

        _searchButton = Command("搜索", Symbol.Find, OpenSearch);
        ToolTipService.SetToolTip(_searchButton, "查找文档内容 (Ctrl+F)");
        _readButton = Command("阅读模式", "\uE736", ToggleReadMode);
        ToolTipService.SetToolTip(_readButton, "阅读模式 · 单指拖动浏览，关闭后使用主工具栏批注");
        _spacingButton = Command("页面空白与分栏", "\uE8A9", () => { });
        _spacingButton.IsEnabled = CanEdit;
        _spacingButton.Visibility = CanEdit ? Visibility.Visible : Visibility.Collapsed;
        var spacingMenu = new MenuFlyout();
        (_insertSpacingItem, _guideItem) = AddSpacingCommands(spacingMenu.Items);
        _spacingButton.Flyout = spacingMenu;
        var importContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        importContent.Children.Add(NativeIcon(Symbol.Import));
        importContent.Children.Add(new TextBlock { Text = "导入画板", FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        var importMenu = new MenuFlyout();
        importMenu.Items.Add(MenuCommand("按页导入白板", Symbol.Page, async () => await import()));
        importMenu.Items.Add(MenuCommand(RegionImportLabel, Symbol.Crop, BeginRegionSelection));
        var importButton = new SplitButton
        {
            Content = importContent, Flyout = importMenu, MinHeight = 40, Padding = new Thickness(8, 4, 8, 4), CornerRadius = new CornerRadius(8),
        };
        AutomationProperties.SetName(importButton, "导入画板");
        ToolTipService.SetToolTip(importButton, "导入 PDF 页面与批注，展开可框选导入");
        importButton.Click += async (_, _) => await import();
        _moreButton = Command("更多 PDF 操作", Symbol.More, () => { });
        foreach (var control in new UIElement[] { _searchButton, _readButton, _spacingButton, importButton, _moreButton })
            _documentCommands.Children.Add(control);
        ConfigureOverflow(layout, importButton, open, import);
        DeferredLayout.Observe(_commandHost, UpdateToolbarLayout);
    }

    private void AddZoomCommands(IList<MenuFlyoutItemBase> items)
    {
        items.Add(MenuCommand("适合页宽", Symbol.FullScreen, () => Fit(FitMode.Width)));
        items.Add(MenuCommand("适合整页 (Ctrl+0)", Symbol.FullScreen, () => Fit(FitMode.Page)));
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
        var insert = new ToggleMenuFlyoutItem { Text = "插入纵向空白" };
        var guide = new ToggleMenuFlyoutItem { Text = "绘制分栏辅助线" };
        insert.Click += (_, _) => SetSpacingTool(_spacingTool == SpacingTool.Insert ? SpacingTool.None : SpacingTool.Insert);
        guide.Click += (_, _) => SetSpacingTool(_spacingTool == SpacingTool.Guide ? SpacingTool.None : SpacingTool.Guide);
        items.Add(insert);
        items.Add(guide);
        items.Add(MenuCommand("退出页面空白工具 (Esc)", Symbol.Cancel, () => SetSpacingTool(SpacingTool.None)));
        return (insert, guide);
    }

    private void ConfigureOverflow(TouchIconButton layout, SplitButton importButton, Func<Task> open, Func<Task> import)
    {
        var menu = new MenuFlyout();
        var previous = MenuCommand("上一页", Symbol.Back, () => NavigatePage(-1));
        var next = MenuCommand("下一页", Symbol.Forward, () => NavigatePage(1));
        var save = MenuCommand("保存 (Ctrl+S)", Symbol.Save, async () => await SaveAsync());
        var saveAs = MenuCommand("另存为… (Ctrl+Shift+S)", Symbol.SaveLocal, async () => await SaveAsync(true));
        var zoom = new MenuFlyoutSubItem { Text = "缩放比例" };
        AddZoomCommands(zoom.Items);
        var layouts = new MenuFlyoutSubItem { Text = "页面布局与旋转" };
        var (single, spread, cover) = AddLayoutCommands(layouts.Items);
        var organizer = MenuCommand("页面管理", Symbol.ViewAll, () => SetOrganizerOpen(!_organizerOpen));
        _readMenuItem = new ToggleMenuFlyoutItem { Text = "阅读模式" };
        _readMenuItem.Click += (_, _) => ToggleReadMode();

        // Reserve room for page navigation and frequent reader commands before secondary tools.
        Add(_readingCommands, [_previousPage, _nextPage], [previous, next]);
        Add(_fileCommands, [_sidebarToggle], [MenuCommand("显示或隐藏 PDF 侧栏", Symbol.List, () => SetSidebarOpen(!_split.IsPaneOpen))], readerOnly: true);
        Add(_fileCommands, [_saveButton], [save, saveAs], readerOnly: false);
        Add(_readingCommands, [_zoom], [zoom]);
        Add(_fileCommands, [_organizerToggle], [organizer], readerOnly: false);
        Add(_readingCommands, [layout], [layouts]);
        Add(_fileCommands, [_openButton], [MenuCommand("打开 PDF (Ctrl+O)", Symbol.OpenFile, async () => await open())], readerOnly: false);
        Add(_documentCommands, [_searchButton], [MenuCommand("搜索文档 (Ctrl+F)", Symbol.Find, OpenSearch)]);
        Add(_documentCommands, [_readButton], [_readMenuItem]);
        Add(_readingCommands, [_zoomOut, _zoomIn], [MenuCommand("缩小", Symbol.ZoomOut, () => ZoomBy(.8f)),
            MenuCommand("放大", Symbol.ZoomIn, () => ZoomBy(1.25f))]);
        Add(_readingCommands, [_fitToggle], [MenuCommand("适合页宽", Symbol.FullScreen, () => Fit(FitMode.Width)),
            MenuCommand("适合整页", Symbol.FullScreen, () => Fit(FitMode.Page))]);
        var spacing = new MenuFlyoutSubItem { Text = "页面空白与分栏" };
        var (insert, guide) = AddSpacingCommands(spacing.Items);
        if (CanEdit) Add(_documentCommands, [_spacingButton], [spacing]);
        Add(_documentCommands, [importButton], [MenuCommand("按页导入白板", Symbol.Page, async () => await import())]);

        var crop = MenuCommand(RegionImportLabel, Symbol.Crop, BeginRegionSelection);
        var backToReader = MenuCommand("返回阅读", Symbol.Back, () => SetOrganizerOpen(false));
        menu.Items.Add(crop);
        menu.Items.Add(backToReader);
        var clear = MenuCommand("清屏", Symbol.Delete, () => ClearCanvas(inkOnly: false));
        var clearInk = MenuCommand("仅清除手写墨迹", Symbol.Remove, () => ClearCanvas(inkOnly: true));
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
            organizer.Text = _organizerOpen ? "返回阅读" : "页面管理";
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
        if (control.Visibility == Visibility.Visible)
        {
            control.Measure(new Windows.Foundation.Size(double.PositiveInfinity, _commandHost.Height));
            _commandWidths[control] = Math.Max(control.DesiredSize.Width, control.MinWidth);
        }
        return _commandWidths.GetValueOrDefault(control) + group.Spacing;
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
        Controller.Tool = Controller.Tool == InkTool.Pan && !_file.ReadOnly ? _writingTool : InkTool.Pan;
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
        ToolTipService.SetToolTip(_fitToggle, _fitMode == FitMode.Width ? "切换为适合整页" : "切换为适合页宽");
    }
}
