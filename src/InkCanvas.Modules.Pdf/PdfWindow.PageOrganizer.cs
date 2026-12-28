using System.Collections.ObjectModel;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.History;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace InkCanvas.Modules.Pdf;

public sealed partial class PdfWindow
{
    private readonly Grid _organizer = new() { Visibility = Visibility.Collapsed };
    private const double OrganizerItemWidth = 172, OrganizerItemHeight = 214;
    private readonly GridView _pageGrid = new()
    {
        SelectionMode = ListViewSelectionMode.Extended, IsMultiSelectCheckBoxEnabled = false, IsSwipeEnabled = true,
    };
    private readonly PointerSlider _organizerZoom = new() { Minimum = 60, Maximum = 180, Value = 100, StepFrequency = 10 };
    private ObservableCollection<ThumbnailItem> _gridItems = new();
    private readonly TextBlock _organizerCount = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 13,
        TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _organizerZoomLabel = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 40, Text = "100%" };
    private OrganizerThumbnailItem[] _organizerItems;
    private OrganizerThumbnailItem _organizerCurrent;
    private ThumbnailItem _organizerZoomAnchor;
    private bool _organizerZoomPending;
    private int[] _pageOrder;
    private bool _organizerOpen, _syncingPageGrid, _organizerNeedsPosition;
    private TouchIconButton _organizerToggle, _organizerOpenPage, _organizerPrevious, _organizerNext,
        _organizerRotateLeft, _organizerRotateRight, _organizerDelete, _organizerUndo, _organizerRedo;
    internal bool OrganizerOpen => _organizerOpen;
    internal IReadOnlyList<int> PageOrder => _pageOrder;

    private void ConfigurePageOrganizer()
    {
        _organizer.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _organizer.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _organizer.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        var controls = new Grid { Margin = new Thickness(16, 8, 16, 0), ColumnSpacing = 8 };
        controls.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        controls.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var title = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(new TextBlock { Text = Loc.T("modules.pdf.organizer.title"), FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        title.Children.Add(_organizerCount);
        controls.Children.Add(title);
        var zoom = new Grid { ColumnSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
        foreach (double width in new[] { 40, 96, 40, 40 })
            zoom.ColumnDefinitions.Add(new() { Width = new GridLength(width) });
        var smaller = Command(Loc.T("modules.pdf.organizer.zoomOutThumbnails"), Symbol.ZoomOut, () => _organizerZoom.Value -= 10);
        var larger = Command(Loc.T("modules.pdf.organizer.zoomInThumbnails"), Symbol.ZoomIn, () => _organizerZoom.Value += 10);
        AutomationProperties.SetName(_organizerZoom, Loc.T("modules.pdf.organizer.thumbnailSize"));
        ToolTipService.SetToolTip(_organizerZoom, Loc.T("modules.pdf.organizer.adjustThumbnailSize"));
        zoom.Children.Add(smaller);
        Grid.SetColumn(_organizerZoom, 1); zoom.Children.Add(_organizerZoom);
        Grid.SetColumn(larger, 2); zoom.Children.Add(larger);
        Grid.SetColumn(_organizerZoomLabel, 3); zoom.Children.Add(_organizerZoomLabel);
        Grid.SetColumn(zoom, 1); controls.Children.Add(zoom);
        _organizerZoom.ValueChanged += (_, _) =>
        {
            smaller.IsEnabled = _organizerZoom.Value > _organizerZoom.Minimum;
            larger.IsEnabled = _organizerZoom.Value < _organizerZoom.Maximum;
            _organizerZoomLabel.Text = $"{_organizerZoom.Value:0}%";
            ResizeOrganizerItems();
        };
        var actions = CommandGroup();
        _organizerOpenPage = OrganizerCommand(Loc.T("modules.pdf.organizer.openSelected"), Loc.T("modules.pdf.organizer.open"), Symbol.OpenFile, OpenOrganizerSelection);
        _organizerPrevious = OrganizerCommand(Loc.T("modules.pdf.organizer.moveSelectedForward"), Loc.T("modules.pdf.organizer.forward"), Symbol.Back, () => MoveOrganizerSelection(-1));
        _organizerNext = OrganizerCommand(Loc.T("modules.pdf.organizer.moveSelectedBackward"), Loc.T("modules.pdf.organizer.backward"), Symbol.Forward, () => MoveOrganizerSelection(1));
        _organizerRotateLeft = OrganizerCommand(Loc.T("modules.pdf.organizer.rotateSelectedCounterclockwise"), Loc.T("modules.pdf.organizer.rotateLeft"), Symbol.Rotate, () => RotateOrganizerSelection(-90));
        _organizerRotateLeft.SetContent(new SymbolIcon(Symbol.Rotate) { RenderTransformOrigin = new(.5, .5), RenderTransform = new ScaleTransform { ScaleX = -1 } });
        _organizerRotateRight = OrganizerCommand(Loc.T("modules.pdf.organizer.rotateSelectedClockwise"), Loc.T("modules.pdf.organizer.rotateRight"), Symbol.Rotate, () => RotateOrganizerSelection(90));
        _organizerDelete = OrganizerCommand(Loc.T("modules.pdf.organizer.deleteSelected"), Loc.T("modules.pdf.organizer.delete"), Symbol.Delete, DeleteOrganizerSelection);
        _organizerUndo = OrganizerCommand(Loc.T("modules.pdf.organizer.undo"), Loc.T("modules.pdf.organizer.undoLabel"), Symbol.Undo, () => Controller.Undo());
        _organizerRedo = OrganizerCommand(Loc.T("modules.pdf.organizer.redo"), Loc.T("modules.pdf.organizer.redoLabel"), Symbol.Redo, () => Controller.Redo());
        foreach (var button in new[] { _organizerOpenPage, _organizerPrevious, _organizerNext, _organizerRotateLeft,
            _organizerRotateRight, _organizerDelete, _organizerUndo, _organizerRedo })
            actions.Children.Add(button);
        _organizer.Children.Add(controls);
        var actionScroller = new ScrollViewer
        {
            Content = actions, Margin = new Thickness(16, 4, 16, 2),
            HorizontalScrollMode = ScrollMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        Grid.SetRow(actionScroller, 1); _organizer.Children.Add(actionScroller);
        Grid.SetRow(_pageGrid, 2); _organizer.Children.Add(_pageGrid);
        Grid.SetRow(_organizer, 1); _root.Children.Add(_organizer);

        AutomationProperties.SetName(_pageGrid, Loc.T("modules.pdf.organizer.gridName"));
        AutomationProperties.SetName(_organizerCount, Loc.T("modules.pdf.organizer.selectionCount"));
        _pageGrid.Margin = new Thickness(12, 0, 12, 8);
        ScrollViewer.SetHorizontalScrollMode(_pageGrid, ScrollMode.Disabled);
        ScrollViewer.SetHorizontalScrollBarVisibility(_pageGrid, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(_pageGrid, ScrollBarVisibility.Auto);
        _pageGrid.ItemsPanel = (ItemsPanelTemplate)XamlReader.Load("""
            <ItemsPanelTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ItemsWrapGrid Orientation="Horizontal" ItemWidth="172" ItemHeight="214" CacheLength="0.35" />
            </ItemsPanelTemplate>
            """);
        _pageGrid.ItemTemplate = (DataTemplate)XamlReader.Load("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid Background="Transparent" RowSpacing="3" Margin="4,4,4,3">
                    <Grid.RowDefinitions>
                        <RowDefinition Height="*" />
                        <RowDefinition Height="Auto" />
                    </Grid.RowDefinitions>
                    <Viewbox Margin="4,7,4,0" Stretch="Uniform">
                        <Border Width="{Binding Width}" Height="{Binding Height}" Background="White"
                                BorderBrush="{Binding FrameBrush}" BorderThickness="1" CornerRadius="2">
                            <Image Source="{Binding Preview}" Stretch="Uniform" />
                        </Border>
                    </Viewbox>
                    <Border Width="34" Height="34" HorizontalAlignment="Left" VerticalAlignment="Top"
                            Background="{ThemeResource SolidBackgroundFillColorBaseBrush}" CornerRadius="5">
                        <CheckBox IsChecked="{Binding IsChecked, Mode=TwoWay}" IsTabStop="False"
                                  AutomationProperties.Name="{Binding SelectionLabel}"
                                  Width="34" MinWidth="0" Height="34" MinHeight="0" Padding="7,0,0,0" />
                    </Border>
                    <TextBlock Grid.Row="1" Text="{Binding Caption}" HorizontalAlignment="Center" FontSize="13" />
                    <Border Grid.RowSpan="2" Margin="-2" BorderThickness="2" CornerRadius="6" IsHitTestVisible="False"
                            BorderBrush="{ThemeResource AccentFillColorDefaultBrush}" Visibility="{Binding SelectionOutline}" />
                </Grid>
            </DataTemplate>
            """);
        _pageGrid.ItemContainerStyle = new Style(typeof(GridViewItem));
        _pageGrid.ItemContainerStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        _pageGrid.ItemContainerStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Stretch));
        _pageGrid.ItemContainerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(4)));
        _pageGrid.ItemsSource = _gridItems;
        _pageGrid.CanDragItems = _pageGrid.CanReorderItems = _pageGrid.AllowDrop = CanEditPdfPages;
        _pageGrid.ContainerContentChanging += OrganizerContainerChanged;
        _pageGrid.SelectionChanged += (_, args) =>
        {
            foreach (var item in args.RemovedItems.OfType<OrganizerThumbnailItem>()) item.UpdateChecked(false);
            foreach (var item in args.AddedItems.OfType<OrganizerThumbnailItem>()) item.UpdateChecked(true);
            if (!_syncingPageGrid) UpdateOrganizerCommands();
        };
        _pageGrid.ContextRequested += OrganizerContextRequested;
        _pageGrid.DoubleTapped += (_, args) =>
        {
            for (var element = args.OriginalSource as DependencyObject; element is not null; element = VisualTreeHelper.GetParent(element))
            {
                if (element is CheckBox) break;
                if (element is not GridViewItem container) continue;
                if (_pageGrid.ItemFromContainer(container) is ThumbnailItem item) OpenSourcePage(item.Index);
                break;
            }
        };
        _pageGrid.DragItemsStarting += (_, args) =>
        {
            if (!CanOrganizePages || args.Items.Count != 1) { args.Cancel = true; return; }
            args.Data.RequestedOperation = DataPackageOperation.Move;
        };
        _pageGrid.DragItemsCompleted += (_, args) =>
        {
            if (!_organizerOpen || !CanOrganizePages || args.DropResult != DataPackageOperation.Move)
            {
                if (_organizerOpen) SyncOrganizerItems(SelectedSourcePages(), scroll: false);
                return;
            }
            var next = _gridItems.Select(item => item.Index).ToArray();
            if (next.Length == _pageOrder.Length && next.Distinct().Count() == next.Length)
                ChangePageOrder(next, Loc.T("modules.pdf.organizer.movePageTitle"));
        };
        ConfigureOrganizerThumbnails();
        _inkHistory.Changed += UpdateOrganizerCommands;
    }

    private void ResizeOrganizerItems()
    {
        if (_pageGrid.ItemsPanelRoot is not ItemsWrapGrid panel) return;
        if (_organizerZoomAnchor is null && panel.FirstVisibleIndex >= 0 && panel.FirstVisibleIndex < _gridItems.Count)
            _organizerZoomAnchor = _gridItems[panel.FirstVisibleIndex];
        if (_organizerZoomPending) return;
        _organizerZoomPending = DispatcherQueue.TryEnqueue(() =>
        {
            _organizerZoomPending = false;
            var anchor = _organizerZoomAnchor;
            _organizerZoomAnchor = null;
            if (!_organizerOpen || _closed) return;
            panel.ItemWidth = OrganizerItemWidth * _organizerZoom.Value / 100;
            panel.ItemHeight = OrganizerItemHeight * _organizerZoom.Value / 100;
            if (anchor is not null && _layout.PositionOf(anchor.Index) > 0)
            {
                _pageGrid.UpdateLayout();
                _pageGrid.ScrollIntoView(anchor, ScrollIntoViewAlignment.Leading);
            }
            QueueOrganizerThumbnails();
        });
    }

    private void SetOrganizerItemSelected(OrganizerThumbnailItem item, bool selected)
    {
        if (_syncingPageGrid || !_organizerOpen || _layout.PositionOf(item.Index) < 0) return;
        if (selected && !_pageGrid.SelectedItems.Contains(item)) _pageGrid.SelectedItems.Add(item);
        else if (!selected) _pageGrid.SelectedItems.Remove(item);
    }

    private TouchIconButton OrganizerCommand(string automationName, string label, Symbol symbol, Action action)
    {
        var button = Command(automationName, symbol, action);
        button.Label = label;
        button.ShowLabel = true;
        button.Width = button.MinWidth = 42;
        button.Height = 44;
        button.Padding = new Thickness(2);
        button.IconAreaHeight = 22;
        button.LabelFontSize = 11;
        return button;
    }

    private bool CanOrganizePages => !_closed && !_saving && !_closing && CanEditPdfPages
        && _spacingDrag is null && Controller is { HasActiveInteraction: false };

    internal void SetOrganizerOpen(bool open)
    {
        if (_closed || _organizerOpen == open || Controller is null || Controller.HasActiveInteraction || _spacingDrag is not null) return;
        CancelRegionSelection();
        CancelScrollbars();
        StopScrollMotion();
        _organizerOpen = open;
        _organizerToggle.IsSelected = open;
        _readingCommands.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        _split.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        _organizer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        UpdateToolbarLayout();
        if (open)
        {
            NormalizeCrossPageInk();
            if (_floatingSearch.Visibility == Visibility.Visible) CloseSearch();
            SetSpacingTool(SpacingTool.None);
            Controller.ClearSelection();
            Controller.EndPlayback();
            _renderCancellation?.Cancel();
            _detailCancellation?.Cancel();
            _detailTimer.Stop();
            SuspendThumbnails();
            RefreshOrganizerItems([_pageIndex]);
            _pageGrid.Focus(FocusState.Programmatic);
        }
        else
        {
            SuspendOrganizerThumbnails(clearCache: false);
            if (_organizerNeedsPosition)
            {
                _organizerNeedsPosition = false;
                _split.UpdateLayout();
                PositionPage(DocumentView);
                UpdateScrollbar();
            }
            RefreshThumbnails();
            QueuePageRendering();
            QueueViewportUpdate();
            _detailTimer.Start();
            _ink.Focus(FocusState.Programmatic);
        }
        UpdateOrganizerCommands();
    }

    private int[] SelectedSourcePages() => _pageGrid.SelectedItems.OfType<ThumbnailItem>().Select(item => item.Index)
        .Where(page => _layout.PositionOf(page) >= 0).OrderBy(_layout.PositionOf).ToArray();

    private void OpenOrganizerSelection()
    {
        if (_pageGrid.SelectedItems.Count == 1 && _pageGrid.SelectedItems[0] is ThumbnailItem item) OpenSourcePage(item.Index);
    }

    private void UpdateOrganizerCommands()
    {
        if (!_organizerOpen || _syncingPageGrid) return;
        int count = _pageGrid.SelectedItems.Count;
        _organizerCount.Text = count == 0 ? Loc.T("modules.pdf.organizer.count", _layout.Count) : Loc.T("modules.pdf.organizer.selectedCount", count, _layout.Count);
        _organizerOpenPage.IsEnabled = count == 1;
        bool editable = count > 0 && CanOrganizePages;
        _organizerRotateLeft.IsEnabled = _organizerRotateRight.IsEnabled = editable;
        _organizerDelete.IsEnabled = editable && count < _layout.Count;
        _organizerPrevious.IsEnabled = editable && !_pageGrid.SelectedItems.Contains(_organizerItems[_pageOrder[0]]);
        _organizerNext.IsEnabled = editable && !_pageGrid.SelectedItems.Contains(_organizerItems[_pageOrder[^1]]);
        _organizerUndo.IsEnabled = CanEdit && !_saving && _inkHistory.UndoCount > 0;
        _organizerRedo.IsEnabled = CanEdit && !_saving && _inkHistory.RedoCount > 0;
    }

    private void RefreshOrganizerItems(int[] selection)
    {
        _organizerItems ??= Enumerable.Range(0, _file.Pages.Count).Select(page =>
            new OrganizerThumbnailItem(page, ThumbnailGeometry(page), _thumbnailBorder, SetOrganizerItemSelected)).ToArray();
        if (!ReferenceEquals(_organizerCurrent, _organizerItems[_pageIndex]))
        {
            _organizerCurrent?.SetCurrent(false);
            _organizerCurrent = _organizerItems[_pageIndex];
            _organizerCurrent.SetCurrent(true);
        }
        SyncOrganizerItems(selection, scroll: true);
    }

    private void SyncOrganizerItems(int[] selection, bool scroll)
    {
        _syncingPageGrid = true;
        try
        {
            for (int i = 0; i < _pageOrder.Length; i++) _organizerItems[_pageOrder[i]].SetPosition(i);
            if (!_gridItems.Select(item => item.Index).SequenceEqual(_pageOrder))
            {
                SuspendOrganizerThumbnails(clearCache: false);
                _pageGrid.SelectedItems.Clear();
                _gridItems = new ObservableCollection<ThumbnailItem>(_pageOrder.Select(page => _organizerItems[page]));
                _pageGrid.ItemsSource = _gridItems;
            }
            var selected = selection.ToHashSet();
            foreach (var item in _pageGrid.SelectedItems.OfType<ThumbnailItem>().ToArray())
                if (!selected.Contains(item.Index)) _pageGrid.SelectedItems.Remove(item);
            foreach (int page in selection)
            {
                if (_layout.PositionOf(page) < 0) continue;
                var item = _organizerItems[page];
                if (!_pageGrid.SelectedItems.Contains(item)) _pageGrid.SelectedItems.Add(item);
            }
            if (scroll)
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (_organizerOpen && _layout.PositionOf(_pageIndex) >= 0)
                        _pageGrid.ScrollIntoView(_pageGrid.SelectedItems.OfType<ThumbnailItem>().FirstOrDefault() ?? _organizerItems[_pageIndex]);
                });
        }
        finally { _syncingPageGrid = false; }
        QueueOrganizerThumbnails();
        UpdateOrganizerCommands();
    }

    private void MoveOrganizerSelection(int direction)
    {
        if (!CanOrganizePages) return;
        var selected = SelectedSourcePages().ToHashSet();
        if (selected.Count == 0 || selected.Contains(direction < 0 ? _pageOrder[0] : _pageOrder[^1])) return;
        var next = _pageOrder.ToArray();
        for (int i = direction < 0 ? 1 : next.Length - 2; i >= 0 && i < next.Length; i -= direction)
            if (selected.Contains(next[i])) (next[i], next[i + direction]) = (next[i + direction], next[i]);
        ChangePageOrder(next, Loc.T("modules.pdf.organizer.movePageTitle"));
    }

    private void RotateOrganizerSelection(int degrees) => RotatePages(SelectedSourcePages(), degrees);

    internal void DeleteOrganizerSelection()
    {
        if (!CanOrganizePages) return;
        var selected = SelectedSourcePages().ToHashSet();
        if (selected.Count == 0 || selected.Count >= _pageOrder.Length) return;
        ChangePageOrder(_pageOrder.Where(page => !selected.Contains(page)).ToArray(), Loc.T("modules.pdf.organizer.deletePageTitle"));
    }

    internal bool ChangePageOrder(int[] order, string operation)
    {
        if (!CanOrganizePages || order.Length == 0 || order.Distinct().Count() != order.Length
            || order.Any(page => _layout.PositionOf(page) < 0) || _pageOrder.SequenceEqual(order)) return false;
        NormalizeCrossPageInk();
        var before = _pageOrder;
        var selection = SelectedSourcePages();
        int beforePage = _pageIndex;
        var after = order.ToArray();
        int afterPage = after.Contains(beforePage) ? beforePage : after[Math.Min(PageIndex, after.Length - 1)];
        ApplyPageOrder(after, afterPage, selection);
        _inkHistory.Push(new DelegateAction(operation, () => ApplyPageOrder(after, afterPage, selection),
            () => ApplyPageOrder(before, beforePage, selection)));
        return true;
    }

    private void ApplyPageOrder(int[] order, int page, int[] selection)
    {
        var document = DocumentView;
        _pageOrder = order;
        RebuildLayout(document, page);
        _pageChanging = true;
        try
        {
            for (int i = 0; i < order.Length; i++) _sidebarItems[order[i]].SetPosition(i);
            _pages.ItemsSource = order.Select(index => _sidebarItems[index]).ToArray();
            _pages.SelectedIndex = PageIndex;
            RefreshBookmarks();
            if (_hits.Count > 0 || _searching) ClearSearch();
        }
        finally { _pageChanging = false; }
        _pageCount.Text = "/ " + order.Length;
        _pageNumber.Text = (PageIndex + 1).ToString();
        if (_organizerOpen) RefreshOrganizerItems(selection.Where(page => _layout.PositionOf(page) >= 0).DefaultIfEmpty(_pageIndex).ToArray());
        _version++;
        UpdateDocumentStatus();
        ReadingProgressChanged?.Invoke();
    }

    private sealed class OrganizerThumbnailItem(int index, InkCanvas.Pdf.PdfPageGeometry geometry, Brush frameBrush,
        Action<OrganizerThumbnailItem, bool> selectionRequested)
        : ThumbnailItem(index, geometry, 1, frameBrush, maxWidth: 142, maxHeight: 170)
    {
        private bool _isChecked, _current;
        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (value != _isChecked) selectionRequested(this, value);
            }
        }
        public string SelectionLabel => Loc.T("modules.pdf.organizer.selectPage", PageNumber);
        public string Caption => _current ? Loc.T("modules.pdf.organizer.currentPage", PageNumber) : PageNumber;
        public Visibility SelectionOutline => _isChecked ? Visibility.Visible : Visibility.Collapsed;

        public override void SetPosition(int position)
        {
            string before = PageNumber;
            base.SetPosition(position);
            if (before == PageNumber) return;
            NotifyPropertyChanged(nameof(Caption));
            NotifyPropertyChanged(nameof(SelectionLabel));
        }

        public void UpdateChecked(bool selected)
        {
            if (_isChecked == selected) return;
            _isChecked = selected;
            NotifyPropertyChanged(nameof(IsChecked));
            NotifyPropertyChanged(nameof(SelectionOutline));
        }

        public void SetCurrent(bool current)
        {
            _current = current;
            NotifyPropertyChanged(nameof(Caption));
        }
    }
}
