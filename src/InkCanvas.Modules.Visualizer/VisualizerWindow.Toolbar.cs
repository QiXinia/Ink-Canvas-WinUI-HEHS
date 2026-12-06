using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace InkCanvas.Modules.Visualizer;

internal sealed partial class VisualizerWindow
{
    public FlyoutBase CreateToolbarOptions(FrameworkElement anchor)
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.Top };
        bool ready = !_closed && !_busy && !Interacting;
        if (_correction is not null)
        {
            menu.Items.Add(Command(Loc.T("modules.other.visualizer.toolbar.applyCorrection"), () => _ = RunAsync(ApplyCorrectionAsync), ready && !_correctionApplying));
            menu.Items.Add(Command(Loc.T("modules.other.visualizer.toolbar.cancelCorrection"), () => { if (!_busy && !Interacting) CancelCorrection(); }, ready && !_correctionApplying));
            return menu;
        }

        bool hasImage = Active?.Size.X > 0;
        bool live = _capture is not null;
        var camera = Group(menu, Loc.T("modules.other.visualizer.toolbar.camera"), ready);
        camera.Items.Add(Command(_frozen is null ? Loc.T("modules.other.visualizer.toolbar.freeze") : Loc.T("modules.other.visualizer.toolbar.resumeLive"), () => _ = RunAsync(ToggleFreezeAsync), live));
        foreach (var device in _devices)
            camera.Items.Add(Command(device.Name, () => _ = RunAsync(() => StartCameraAsync(device)), !live));
        camera.Items.Add(Command(Loc.T("modules.other.visualizer.toolbar.deviceQuality"), () => OpenCameraSettings(anchor), live));
        menu.Items.Add(Command(Loc.T("modules.other.visualizer.toolbar.capture"), () => _ = RunAsync(CaptureAsync), ready && live));

        var view = Group(menu, Loc.T("modules.other.visualizer.toolbar.view"), ready);
        view.Items.Add(Command(_fullscreen ? Loc.T("modules.other.visualizer.toolbar.exitFullscreen") : Loc.T("modules.other.visualizer.toolbar.fullscreen"), ToggleFullscreen));
        view.Items.Add(Command(Loc.T("modules.other.visualizer.toolbar.switchLayout"), () => Change(CycleComparison)));
        view.Items.Add(Command(Loc.T("modules.other.visualizer.toolbar.rotate"), () => Change(() => Rotate(Active, 1)), hasImage));
        view.Items.Add(Command(Loc.T("modules.other.visualizer.toolbar.mirror"), () => Change(() => Flip(Active, false)), hasImage));
        var zoom = new MenuFlyoutSubItem { Text = Loc.T("modules.other.visualizer.toolbar.zoom", MathF.Round((Active?.Zoom ?? 1) * 100)), IsEnabled = hasImage };
        zoom.Items.Add(Command(Loc.T("modules.other.visualizer.toolbar.zoomIn"), () => Change(() => ActivePane?.Zoom(1.25f))));
        zoom.Items.Add(Command(Loc.T("modules.other.visualizer.toolbar.zoomOut"), () => Change(() => ActivePane?.Zoom(.8f))));
        zoom.Items.Add(Command(Loc.T("modules.other.visualizer.toolbar.resetZoom"), () => Change(() => ActivePane?.Fit(reset: true))));
        view.Items.Add(zoom);
        var look = new MenuFlyoutSubItem { Text = Loc.T("modules.other.visualizer.toolbar.pictureMode"), IsEnabled = Active?.Rendered is not null };
        foreach (var (title, mode) in new[]
        {
            (Loc.T("modules.other.visualizer.toolbar.original"), ScanLook.Original), (Loc.T("modules.other.visualizer.toolbar.documentBrighten"), ScanLook.Color),
            (Loc.T("modules.other.visualizer.toolbar.highContrastMono"), ScanLook.Monochrome), (Loc.T("modules.other.visualizer.toolbar.inverted"), ScanLook.Inverted)
        })
            look.Items.Add(Command(title, () => _ = RunAsync(() => ApplyLookAsync(mode))));
        view.Items.Add(look);
        view.Items.Add(Command(Loc.T("modules.other.visualizer.toolbar.smartCorrection"), () => _ = RunAsync(StartCorrection), hasImage));

        var gallery = Group(menu, Loc.T("modules.other.visualizer.toolbar.galleryCount", _gallery.Count), ready);
        gallery.Items.Add(Command(_galleryOpen ? Loc.T("modules.other.visualizer.layout.collapseGallery") : Loc.T("modules.other.visualizer.toolbar.expandGallery"), () => SetGallery(!_galleryOpen)));
        gallery.Items.Add(Command(Loc.T("modules.other.visualizer.layout.openLocalImage"), () => _ = RunAsync(OpenImagesAsync)));
        gallery.Items.Add(Command(Loc.T("modules.other.visualizer.toolbar.clearGallery"), () => Change(ClearGallery), _gallery.Count > 0));
        var output = Group(menu, Loc.T("modules.other.visualizer.toolbar.insertExport"), ready);
        output.Items.Add(Command(Loc.T("modules.other.visualizer.toolbar.insertBoard"), () => _ = RunAsync(InsertAsync), hasImage));
        output.Items.Add(Command(Loc.T("modules.other.visualizer.toolbar.savePngPdf"), () => _ = RunAsync(SaveAsync), hasImage));
        output.Items.Add(Command(Loc.T("modules.other.visualizer.toolbar.saveComparison"), () => _ = RunAsync(SaveComparisonAsync), _count > 1));
        output.Items.Add(Command(Loc.T("modules.other.visualizer.toolbar.exportGalleryPdf"), () => _ = RunAsync(ExportGalleryPdfAsync), _gallery.Count > 0));
        if (_openedFromBoard) menu.Items.Add(Command(Loc.T("modules.other.visualizer.toolbar.returnToBoard"), ReturnToBoard, ready));
        return menu;
    }

    private static MenuFlyoutSubItem Group(MenuFlyout menu, string title, bool enabled)
    {
        var item = new MenuFlyoutSubItem { Text = title, IsEnabled = enabled };
        menu.Items.Add(item);
        return item;
    }

    private void CycleComparison()
    {
        SetLayout(_count == 1 ? 2 : _count == 2 ? 4 : 1);
        Toast(_count == 1 ? Loc.T("modules.other.visualizer.toolbar.singleView") : Loc.T("modules.other.visualizer.toolbar.splitView", _count));
    }

    private static MenuFlyoutItem Command(string title, Action action, bool enabled = true)
    {
        var item = new MenuFlyoutItem { Text = title, IsEnabled = enabled };
        item.Click += (_, _) => action();
        return item;
    }
}
