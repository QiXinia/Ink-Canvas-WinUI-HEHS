using System.Numerics;
using InkCanvas.Core.Localization;
using InkCanvas.Features.Board;
using InkCanvas.Pdf;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Rect = InkCanvas.Core.Ink.Rect;

namespace InkCanvas.Modules.Pdf;

public sealed partial class PdfWindow
{
    private static string RegionImportLabel => Loc.T("modules.pdf.regionImport.title");
    private readonly Grid _regionInput = new()
    {
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Visibility = Visibility.Collapsed,
        ManipulationMode = ManipulationModes.None,
    };
    private readonly Border _regionOutline = new()
    {
        Background = new SolidColorBrush(Windows.UI.Color.FromArgb(45, 56, 119, 230)),
        BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.RoyalBlue), BorderThickness = new Thickness(2),
        IsHitTestVisible = false, Visibility = Visibility.Collapsed,
    };
    private readonly Button _confirmRegion = new() { Content = Loc.T("modules.pdf.regionImport.insertToBoard"), MinHeight = 40, IsEnabled = false };
    private readonly Border _regionActions = new()
    {
        Padding = new Thickness(8), Margin = new Thickness(12), CornerRadius = new CornerRadius(8),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
    };
    private sealed record RegionDrag(uint PointerId, int Page, Vector2 Start);
    private RegionDrag _regionDrag;
    private (int Page, Rect Bounds)? _regionSelection;
    private Task _regionImportTask;
    private CancellationTokenSource _regionImportCancellation;
    private bool IsRegionSelecting => _regionInput.Visibility == Visibility.Visible;

    private void ConfigureRegionImport()
    {
        var outline = new Canvas { IsHitTestVisible = false };
        outline.Children.Add(_regionOutline);
        _regionInput.Children.Add(outline);
        var cancel = new Button { Content = Loc.T("modules.pdf.regionImport.cancelSelection"), MinHeight = 40 };
        AutomationProperties.SetName(cancel, Loc.T("modules.pdf.regionImport.cancelSelection"));
        AutomationProperties.SetName(_confirmRegion, Loc.T("modules.pdf.regionImport.insertToBoard"));
        cancel.Click += (_, _) => CancelRegionSelection();
        _confirmRegion.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        _confirmRegion.Click += async (_, _) => await ConfirmRegionAsync();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(cancel);
        actions.Children.Add(_confirmRegion);
        _regionActions.Child = actions;
        _regionInput.Children.Add(_regionActions);
        AutomationProperties.SetName(_regionInput, Loc.T("modules.pdf.regionImport.regionName"));
        _viewport.Children.Add(_regionInput);
        _regionInput.PointerPressed += RegionPressed;
        _regionInput.PointerMoved += RegionMoved;
        _regionInput.PointerReleased += RegionReleased;
        _regionInput.PointerCanceled += RegionPointerLost;
        _regionInput.PointerCaptureLost += RegionPointerLost;
        _regionInput.PointerWheelChanged += Wheel;
    }

    private void BeginRegionSelection()
    {
        if (!_file.PermitsCopy) return;
        if (_closed || _closing || _organizerOpen || !_viewHasLayout || IsRegionSelecting || _regionImportTask is not null || Controller.HasActiveInteraction) return;
        StopScrollMotion();
        if (_spacingTool != SpacingTool.None) SetSpacingTool(SpacingTool.None);
        ClearSpacingSelection();
        Controller.ClearSelection();
        Controller.EndPlayback();
        _selection.ClosePanels();
        if (_floatingSearch.Visibility == Visibility.Visible) CloseSearch();
        _regionInput.Visibility = Visibility.Visible;
        _ink.Focus(FocusState.Programmatic);
        SetStatus(Loc.T("modules.pdf.regionImport.instructions"), inputHint: true);
    }

    private void RegionPressed(object sender, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(_regionInput);
        if (point.PointerDeviceType == PointerDeviceType.Mouse
            ? point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed : !point.IsInContact) return;
        if (BeginRegionDrag(point.PointerId, point.Position, point.PointerDeviceType == PointerDeviceType.Touch,
            () => _regionInput.CapturePointer(args.Pointer))) args.Handled = true;
    }

    internal bool BeginRegionDrag(uint pointer, Windows.Foundation.Point position, bool touch, Func<bool> capture)
    {
        if (!IsRegionSelecting || _regionDrag is not null || _regionImportTask is not null || Controller.HasActiveInteraction) return false;
        StopScrollMotion();
        if (!Matrix3x2.Invert(DocumentView, out var inverse)) return false;
        var start = Vector2.Transform(new((float)position.X, (float)position.Y), inverse);
        int page = _layout.HitTest(start);
        if (page < 0 || !capture()) return false;
        var pageBounds = _layout[page];
        _regionDrag = new(pointer, page, start - new Vector2(pageBounds.Left, pageBounds.Top));
        _dragScroll = new(DragScrollTool.RegionImport, pointer, page, position, touch);
        _regionSelection = null;
        UpdateRegionOutline();
        _ink.Focus(FocusState.Programmatic);
        return true;
    }

    private void RegionMoved(object sender, PointerRoutedEventArgs args)
    {
        if (MoveRegionDrag(args.Pointer.PointerId, args.GetCurrentPoint(_regionInput).Position)) args.Handled = true;
    }

    internal bool MoveRegionDrag(uint pointer, Windows.Foundation.Point position)
    {
        if (_regionDrag is not { } drag || drag.PointerId != pointer) return false;
        UpdateRegionSelection(drag, position);
        TrackDragScroll(drag.PointerId, position);
        return true;
    }

    private void RegionReleased(object sender, PointerRoutedEventArgs args)
    {
        if (!FinishRegionDrag(args.Pointer.PointerId, args.GetCurrentPoint(_regionInput).Position)) return;
        _regionInput.ReleasePointerCapture(args.Pointer);
        args.Handled = true;
    }

    internal bool FinishRegionDrag(uint pointer, Windows.Foundation.Point position)
    {
        if (_regionDrag is not { } drag || drag.PointerId != pointer) return false;
        EndDragScroll(pointer, applyWheel: true);
        UpdateRegionSelection(drag, position);
        _regionDrag = null;
        UpdateRegionOutline();
        return true;
    }

    private void RegionPointerLost(object sender, PointerRoutedEventArgs args)
    {
        if (_regionDrag?.PointerId != args.Pointer.PointerId) return;
        EndDragScroll(args.Pointer.PointerId);
        _regionDrag = null;
        _regionSelection = null;
        UpdateRegionOutline();
    }

    private void UpdateRegionSelection(RegionDrag drag, Windows.Foundation.Point point)
    {
        if (!Matrix3x2.Invert(DocumentView, out var inverse)) return;
        var page = _layout[drag.Page];
        var end = Vector2.Transform(new((float)point.X, (float)point.Y), inverse) - new Vector2(page.Left, page.Top);
        end = Vector2.Clamp(end, Vector2.Zero, new(page.Width, page.Height));
        var bounds = new Rect(Math.Min(drag.Start.X, end.X), Math.Min(drag.Start.Y, end.Y),
            Math.Max(drag.Start.X, end.X), Math.Max(drag.Start.Y, end.Y));
        float zoom = DocumentView.M11;
        (int Page, Rect Bounds)? selection = bounds.Width * zoom >= 6 && bounds.Height * zoom >= 6 ? (drag.Page, bounds) : null;
        if (_regionSelection == selection && !_applyingDragScroll) return;
        _regionSelection = selection;
        UpdateRegionOutline();
    }

    private void UpdateRegionOutline()
    {
        _confirmRegion.IsEnabled = _regionSelection is not null && _regionDrag is null && _regionImportTask is null;
        if (_regionSelection is not { } selection)
        {
            _regionOutline.Visibility = Visibility.Collapsed;
            return;
        }
        var bounds = selection.Bounds;
        var page = _layout[selection.Page];
        var view = DocumentView;
        var a = Vector2.Max(Vector2.Zero, Vector2.Transform(new(bounds.Left + page.Left, bounds.Top + page.Top), view));
        var b = Vector2.Min(ViewportSize, Vector2.Transform(new(bounds.Right + page.Left, bounds.Bottom + page.Top), view));
        if (a.X >= b.X || a.Y >= b.Y)
        {
            _regionOutline.Visibility = Visibility.Collapsed;
            return;
        }
        Canvas.SetLeft(_regionOutline, a.X);
        Canvas.SetTop(_regionOutline, a.Y);
        _regionOutline.Width = b.X - a.X;
        _regionOutline.Height = b.Y - a.Y;
        _regionOutline.Visibility = Visibility.Visible;
    }

    private void CancelRegionSelection(bool cancelImport = true)
    {
        if (!IsRegionSelecting) return;
        if (cancelImport) _regionImportCancellation?.Cancel();
        if (_regionDrag is { } drag) EndDragScroll(drag.PointerId);
        _regionInput.Visibility = Visibility.Collapsed;
        _regionDrag = null;
        _regionSelection = null;
        _regionInput.ReleasePointerCaptures();
        UpdateRegionOutline();
        SetStatus(null);
        QueueViewportUpdate();
    }

    private async Task ConfirmRegionAsync()
    {
        if (_closed || _closing || _regionImportTask is not null || _regionDrag is not null || _regionSelection is not { } selection) return;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _regionImportCancellation = cancellation;
        var task = _regionImportTask = ImportRegionAsync(selection.Page, selection.Bounds, cancellation.Token);
        UpdateRegionOutline();
        try { await task; }
        catch (OperationCanceledException) { }
        catch (Exception ex) { SetStatus(Loc.T("modules.pdf.regionImport.failed") + ex.GetBaseException().Message); }
        finally
        {
            _regionImportTask = null;
            _regionImportCancellation = null;
            if (!_closed) UpdateRegionOutline();
        }
    }

    private async Task ImportRegionAsync(int page, Rect crop, CancellationToken token)
    {
        int position = _layout.PositionOf(page);
        var source = _file.Pages[page];
        var spacing = PageSpacing(page);
        var expanded = spacing.Expand(source);
        var display = expanded with { Rotation = expanded.Rotation + _pageRotations[page] };
        crop = new(Math.Max(0, crop.Left), Math.Max(0, crop.Top), Math.Min(crop.Right, display.DipWidth), Math.Min(crop.Bottom, display.DipHeight));
        if (crop.Width <= 0 || crop.Height <= 0) return;
        // Snapshot live annotations before the asynchronous render. The open PDF does not need to be saved.
        var ink = PdfInkSplitter.CropForImport(PageInk(page), expanded.TransformTo(display), crop);
        string name = Path.GetFileNameWithoutExtension(FilePath) + Loc.T("modules.pdf.regionImport.pageSuffix", position + 1);
        double scale = PdfWorkspaceService.ImportScale(crop.Width, crop.Height, 2);
        SetStatus(Loc.T("modules.pdf.regionImport.preparing"));
        byte[] png = await PdfWorkspaceService.RenderImportPageAsync(_rasterizer, page, source, expanded, display, spacing, scale, token, crop);
        token.ThrowIfCancellationRequested();
        PdfWorkspaceService.InsertBoardPages(_host, this,
            new[] { (new BoardImageAsset { Name = name, Data = png, Width = crop.Width, Height = crop.Height }, ink) });
        CancelRegionSelection(cancelImport: false);
        _host.ShowBoard();
    }
}
