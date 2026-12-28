using System.Numerics;
using InkCanvas.Core.History;
using InkCanvas.Core.Localization;
using InkCanvas.Pdf;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.Pdf;

public sealed partial class PdfWindow
{
    private int[] _pageRotations;
    private bool _doublePages, _separateCover;
    private ToggleMenuFlyoutItem _singleLayout, _doubleLayout, _coverLayout;
    internal bool DoublePages => _doublePages;
    internal bool SeparateCover => _separateCover;
    internal PdfContinuousLayout PageLayout => _layout;

    private void NavigatePage(int direction) => OpenSourcePage(_layout.AdjacentPage(_pageIndex, direction));

    private void PositionPage(Matrix3x2 document)
    {
        var bounds = _layout.SpreadBounds(_pageIndex);
        float scale = MathF.Sqrt(MathF.Abs(document.GetDeterminant()));
        if (bounds.Width * scale <= _viewport.ActualWidth)
            document.M31 = ((float)_viewport.ActualWidth - bounds.Width * scale) / 2 - bounds.Left * scale;
        document.M32 = 16 - bounds.Top * scale;
        Controller.ViewTransform = _layout.PageView(_pageIndex, document);
        ClampDocumentView();
        Controller.NotifyElementsChanged();
    }

    internal void SetPageLayout(bool doublePages, bool separateCover)
    {
        if (Controller.HasActiveInteraction || _spacingDrag is not null)
        {
            UpdateLayoutMenu();
            return;
        }
        if (_doublePages == doublePages && _separateCover == separateCover)
        {
            UpdateLayoutMenu();
            return;
        }
        NormalizeCrossPageInk();
        var document = DocumentView;
        _doublePages = doublePages;
        _separateCover = separateCover;
        RebuildLayout(document);
        UpdateLayoutMenu();
    }

    private void UpdateLayoutMenu()
    {
        _singleLayout.IsChecked = !_doublePages;
        _doubleLayout.IsChecked = _doublePages;
        _coverLayout.IsChecked = _separateCover;
        _coverLayout.IsEnabled = _doublePages;
    }

    internal void RotatePage(int degrees) => RotatePages([_pageIndex], degrees);

    private void RotatePages(int[] pages, int degrees)
    {
        if (!CanEditPdfPages || _saving || Controller.HasActiveInteraction || _spacingDrag is not null || degrees % 90 != 0
            || degrees % 360 == 0 || pages.Length == 0) return;
        NormalizeCrossPageInk();
        var before = pages.Select(page => _pageRotations[page]).ToArray();
        var after = before.Select(turn => (turn + degrees % 360 + 360) % 360).ToArray();
        Apply(after);
        if (CanEdit) _inkHistory.Push(new DelegateAction(Loc.T("modules.pdf.layout.rotatePageTitle"), () => Apply(after), () => Apply(before)));

        void Apply(int[] rotations)
        {
            var document = DocumentView;
            for (int i = 0; i < pages.Length; i++)
            {
                _pageRotations[pages[i]] = rotations[i];
                UpdateThumbnailGeometry(pages[i]);
            }
            RebuildLayout(document);
            if (CanEdit) { _version++; UpdateDocumentStatus(); }
        }
    }

    private void RebuildLayout(Matrix3x2 document, int? activePage = null)
    {
        CancelRegionSelection();
        StopScrollMotion();
        ReleaseNavigationPicture();
        Controller.ClearSelection();
        ClearSpacingSelection();
        _layout = CreatePageLayout();
        if (activePage is { } page && page != _pageIndex) ActivatePage(page, preserveView: true, document);
        _generation++;
        _detailCancellation?.Cancel();
        _detail?.Dispose(); _detail = null;
        _pageChanging = true;
        try
        {
            if (_organizerOpen)
            {
                Controller.ViewTransform = _layout.PageView(_pageIndex, document);
                _organizerNeedsPosition = true;
            }
            else PositionPage(document);
        }
        finally { _pageChanging = false; }
        _lastView = Controller.ViewTransform;
        _navigationPictureDirty = true;
        _paper.Invalidate();
        UpdateScrollbar();
        QueuePageRendering();
    }

    private (ToggleMenuFlyoutItem Single, ToggleMenuFlyoutItem Double, ToggleMenuFlyoutItem Cover)
        AddLayoutCommands(IList<MenuFlyoutItemBase> items)
    {
        var layout = AddPageLayoutOptions(items);
        items.Add(MenuCommand(Loc.T("modules.pdf.layout.pageManager"), Symbol.ViewAll, () => SetOrganizerOpen(true)));
        items.Add(new MenuFlyoutSeparator());
        items.Add(MenuCommand(Loc.T("modules.pdf.layout.rotateCurrentClockwise"), Symbol.Rotate, () => RotatePage(90)));
        items.Add(MenuCommand(Loc.T("modules.pdf.layout.rotateCurrentCounterclockwise"), Symbol.Rotate, () => RotatePage(-90)));
        return layout;
    }

    private (ToggleMenuFlyoutItem Single, ToggleMenuFlyoutItem Double, ToggleMenuFlyoutItem Cover)
        AddPageLayoutOptions(IList<MenuFlyoutItemBase> items)
    {
        var single = new ToggleMenuFlyoutItem { Text = Loc.T("modules.pdf.layout.singleContinuous"), IsChecked = !_doublePages };
        var spread = new ToggleMenuFlyoutItem { Text = Loc.T("modules.pdf.layout.doubleContinuous"), IsChecked = _doublePages };
        var cover = new ToggleMenuFlyoutItem { Text = Loc.T("modules.pdf.layout.coverOnly"), IsChecked = _separateCover, IsEnabled = _doublePages };
        single.Click += (_, _) => SetPageLayout(false, _separateCover);
        spread.Click += (_, _) => SetPageLayout(true, _separateCover);
        cover.Click += (_, _) => SetPageLayout(_doublePages, cover.IsChecked);
        items.Add(single);
        items.Add(spread);
        items.Add(cover);
        return (single, spread, cover);
    }
}
