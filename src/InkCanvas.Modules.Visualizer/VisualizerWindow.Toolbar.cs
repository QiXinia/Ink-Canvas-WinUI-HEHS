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
            menu.Items.Add(Command("确认矫正", () => _ = RunAsync(ApplyCorrectionAsync), ready && !_correctionApplying));
            menu.Items.Add(Command("取消矫正", () => { if (!_busy && !Interacting) CancelCorrection(); }, ready && !_correctionApplying));
            return menu;
        }

        bool hasImage = Active?.Size.X > 0;
        bool live = _capture is not null;
        var camera = Group(menu, "摄像头", ready);
        camera.Items.Add(Command(_frozen is null ? "定格" : "恢复实时", () => _ = RunAsync(ToggleFreezeAsync), live));
        foreach (var device in _devices)
            camera.Items.Add(Command(device.Name, () => _ = RunAsync(() => StartCameraAsync(device)), !live));
        camera.Items.Add(Command("设备与画质", () => OpenCameraSettings(anchor), live));
        menu.Items.Add(Command("拍照", () => _ = RunAsync(CaptureAsync), ready && live));

        var view = Group(menu, "画面", ready);
        view.Items.Add(Command(_fullscreen ? "退出全屏" : "全屏", ToggleFullscreen));
        view.Items.Add(Command("切换分屏", () => Change(CycleComparison)));
        view.Items.Add(Command("旋转", () => Change(() => Rotate(Active, 1)), hasImage));
        view.Items.Add(Command("水平镜像", () => Change(() => Flip(Active, false)), hasImage));
        var zoom = new MenuFlyoutSubItem { Text = $"缩放 · {MathF.Round((Active?.Zoom ?? 1) * 100)}%", IsEnabled = hasImage };
        zoom.Items.Add(Command("放大", () => Change(() => ActivePane?.Zoom(1.25f))));
        zoom.Items.Add(Command("缩小", () => Change(() => ActivePane?.Zoom(.8f))));
        zoom.Items.Add(Command("复位缩放", () => Change(() => ActivePane?.Fit(reset: true))));
        view.Items.Add(zoom);
        var look = new MenuFlyoutSubItem { Text = "画面模式", IsEnabled = Active?.Rendered is not null };
        foreach (var (title, mode) in new[]
        {
            ("原图", ScanLook.Original), ("文档提亮", ScanLook.Color),
            ("黑白高对比", ScanLook.Monochrome), ("反色护眼", ScanLook.Inverted)
        })
            look.Items.Add(Command(title, () => _ = RunAsync(() => ApplyLookAsync(mode))));
        view.Items.Add(look);
        view.Items.Add(Command("智能矫正", () => _ = RunAsync(StartCorrection), hasImage));

        var gallery = Group(menu, $"图库 ({_gallery.Count})", ready);
        gallery.Items.Add(Command(_galleryOpen ? "收起图库" : "展开图库", () => SetGallery(!_galleryOpen)));
        gallery.Items.Add(Command("打开本地图片", () => _ = RunAsync(OpenImagesAsync)));
        gallery.Items.Add(Command("清空本节图库", () => Change(ClearGallery), _gallery.Count > 0));
        var output = Group(menu, "插入与导出", ready);
        output.Items.Add(Command("插入白板", () => _ = RunAsync(InsertAsync), hasImage));
        output.Items.Add(Command("保存 PNG / PDF", () => _ = RunAsync(SaveAsync), hasImage));
        output.Items.Add(Command("保存对比画面", () => _ = RunAsync(SaveComparisonAsync), _count > 1));
        output.Items.Add(Command("导出图库 PDF", () => _ = RunAsync(ExportGalleryPdfAsync), _gallery.Count > 0));
        if (_openedFromBoard) menu.Items.Add(Command("返回白板", ReturnToBoard, ready));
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
        Toast(_count == 1 ? "单画面" : $"{_count} 分屏");
    }

    private static MenuFlyoutItem Command(string title, Action action, bool enabled = true)
    {
        var item = new MenuFlyoutItem { Text = title, IsEnabled = enabled };
        item.Click += (_, _) => action();
        return item;
    }
}
