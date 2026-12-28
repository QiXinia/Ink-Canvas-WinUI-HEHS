using System.Numerics;
using InkCanvas.Core.Localization;
using InkCanvas.Ink;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.Modules.Pdf;

public sealed partial class PdfWindow
{
    private void ViewerContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (_organizerOpen || _closed || _closing || _saving || _spacingDrag is not null || IsRegionSelecting
            || Controller is not { HasActiveInteraction: false }) return;
        StopScrollMotion();
        bool positioned = args.TryGetPosition(_viewport, out var position);
        int page = _pageIndex;
        if (positioned && Matrix3x2.Invert(DocumentView, out var inverse))
        {
            var point = Vector2.Transform(new((float)position.X, (float)position.Y), inverse);
            int nearby = _layout.NearestPage(point);
            if (_layout[nearby].Contains(point)) page = nearby;
        }

        var menu = new MenuFlyout();
        if (CanEdit && (_layoutSelection is not null || Controller.Tool == InkTool.Select && Controller.HasSelection))
        {
            menu.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.deleteSelection"), Symbol.Delete, () =>
            {
                if (!TryDeleteLayoutSelection()) Controller.DeleteSelection();
            }));
            menu.Items.Add(new MenuFlyoutSeparator());
        }
        var navigation = new MenuFlyoutSubItem { Text = Loc.T("modules.pdf.contextMenu.goToPage"), Icon = new SymbolIcon(Symbol.Page) };
        navigation.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.firstPage"), Symbol.Page, () => GoToPage(0), PageIndex > 0));
        navigation.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.previousPage"), Symbol.Back, () => NavigatePage(-1), _previousPage.IsEnabled));
        navigation.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.nextPage"), Symbol.Forward, () => NavigatePage(1), _nextPage.IsEnabled));
        navigation.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.lastPage"), Symbol.Page, () => GoToPage(_layout.Count - 1), PageIndex < _layout.Count - 1));
        menu.Items.Add(navigation);

        var zoom = new MenuFlyoutSubItem { Text = Loc.T("modules.pdf.contextMenu.zoom"), Icon = new SymbolIcon(Symbol.Zoom) };
        var anchor = positioned ? new Vector2((float)position.X, (float)position.Y) : (Vector2?)null;
        zoom.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.zoomIn"), Symbol.ZoomIn, () => ZoomBy(1.25f, anchor)));
        zoom.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.zoomOut"), Symbol.ZoomOut, () => ZoomBy(.8f, anchor)));
        zoom.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.actualSize"), Symbol.Zoom, () =>
            ZoomBy(1 / MathF.Sqrt(MathF.Abs(Controller.ViewTransform.GetDeterminant())), anchor)));
        zoom.Items.Add(new MenuFlyoutSeparator());
        zoom.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.fitPage"), Symbol.FullScreen, () => Fit(FitMode.Page)));
        zoom.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.fitWidth"), Symbol.FullScreen, () => Fit(FitMode.Width)));
        menu.Items.Add(zoom);

        var pageActions = new MenuFlyoutSubItem { Text = Loc.T("modules.pdf.contextMenu.rotatePage", _layout.PositionOf(page) + 1), Icon = new SymbolIcon(Symbol.Rotate) };
        pageActions.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.rotateClockwise"), Symbol.Rotate, () => RotatePages([page], 90)));
        pageActions.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.rotateCounterclockwise"), Symbol.Rotate, () => RotatePages([page], -90)));
        if (CanEditPdfPages) menu.Items.Add(pageActions);
        var layout = new MenuFlyoutSubItem { Text = Loc.T("modules.pdf.contextMenu.pageLayout"), Icon = new SymbolIcon(Symbol.View) };
        AddPageLayoutOptions(layout.Items);
        menu.Items.Add(layout);
        menu.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.pageManager"), Symbol.ViewAll, () => SetOrganizerOpen(true)));
        menu.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.searchDocument"), Symbol.Find, OpenSearch));
        if (_file.PermitsCopy) menu.Items.Add(MenuCommand(RegionImportLabel, Symbol.Crop, BeginRegionSelection));
        if (CanEdit)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            var reading = new ToggleMenuFlyoutItem { Text = Loc.T("modules.pdf.contextMenu.readingMode"), IsChecked = Controller.Tool == InkTool.Pan && _spacingTool == SpacingTool.None };
            reading.Click += (_, _) => ToggleReadMode();
            menu.Items.Add(reading);
            menu.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.save"), Symbol.Save, async () => await SaveAsync()));
            menu.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.saveAs"), Symbol.SaveLocal, async () => await SaveAsync(true)));
        }
        args.Handled = true;
        if (positioned) menu.ShowAt(_viewport, new FlyoutShowOptions { Position = position });
        else menu.ShowAt(_viewport);
    }

    private void OrganizerContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (!_organizerOpen || _closed || _closing || _saving) return;
        bool positioned = args.TryGetPosition(_pageGrid, out var position);
        var container = positioned
            ? VisualTreeHelper.FindElementsInHostCoordinates(_pageGrid.TransformToVisual(null).TransformPoint(position), _pageGrid)
                .OfType<GridViewItem>().FirstOrDefault()
            : FocusManager.GetFocusedElement(_pageGrid.XamlRoot) as GridViewItem;
        if (container is not null && _pageGrid.ItemFromContainer(container) is OrganizerThumbnailItem item
            && !_pageGrid.SelectedItems.Contains(item))
            _pageGrid.SelectedItem = item;

        var menu = new MenuFlyout();
        if (container is not null)
        {
            menu.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.openSelectedPage"), Symbol.OpenFile, OpenOrganizerSelection, _organizerOpenPage.IsEnabled));
            menu.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.rotateSelectedClockwise"), Symbol.Rotate, () => RotateOrganizerSelection(90), _organizerRotateRight.IsEnabled));
            menu.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.rotateSelectedCounterclockwise"), Symbol.Rotate, () => RotateOrganizerSelection(-90), _organizerRotateLeft.IsEnabled));
            if (CanEditPdfPages)
            {
                menu.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.moveSelectedForward"), Symbol.Back, () => MoveOrganizerSelection(-1), _organizerPrevious.IsEnabled));
                menu.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.moveSelectedBackward"), Symbol.Forward, () => MoveOrganizerSelection(1), _organizerNext.IsEnabled));
                menu.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.deleteSelectedPage"), Symbol.Delete, DeleteOrganizerSelection, _organizerDelete.IsEnabled));
            }
            menu.Items.Add(new MenuFlyoutSeparator());
        }
        menu.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.selectAllPages"), Symbol.SelectAll, _pageGrid.SelectAll, _pageGrid.SelectedItems.Count < _gridItems.Count));
        menu.Items.Add(MenuCommand(Loc.T("modules.pdf.contextMenu.clearSelection"), Symbol.ClearSelection, _pageGrid.SelectedItems.Clear, _pageGrid.SelectedItems.Count > 0));
        args.Handled = true;
        if (positioned) menu.ShowAt(_pageGrid, new FlyoutShowOptions { Position = position });
        else menu.ShowAt(container ?? (FrameworkElement)_pageGrid);
    }
}
