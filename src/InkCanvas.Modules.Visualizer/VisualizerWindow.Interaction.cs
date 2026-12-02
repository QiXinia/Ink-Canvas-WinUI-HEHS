using InkCanvas.Controls.Controls;
using InkCanvas.Core.Ink;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Devices.Enumeration;
using WinRT.Interop;
using System.Numerics;

namespace InkCanvas.Modules.Visualizer;

internal sealed partial class VisualizerWindow
{
    private void BuildCorners()
    {
        var handles = new Grid { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        _cornerOutline = new Polygon { Stroke = Brush(75, 179, 255), StrokeThickness = 3 };
        for (int index = 0; index < 4; index++)
        {
            _cornerOutline.Points.Add(default);
            var marker = new Border
            {
                Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = Brush(81, 183, 255),
                Child = new TextBlock { Text = (index + 1).ToString(), HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, Foreground = Brush(15, 20, 28) }
            };
            _cornerMarkers[index] = marker;
            handles.Children.Add(marker);
        }
        handles.Children.Insert(0, _cornerOutline);
        _cornerLayer = handles;
    }

    private void BuildCornersInStage()
    {
        _cornerLayer.IsHitTestVisible = true;
        _stage.Children.Add(_cornerLayer);
        _cornerLayer.PointerPressed += CornerPressed;
        _cornerLayer.PointerMoved += CornerMoved;
        _cornerLayer.PointerReleased += CornerReleased;
        _cornerLayer.PointerCanceled += CornerReleased;
        _cornerLayer.PointerCaptureLost += (_, _) => _cornerIndex = -1;
    }

    private void ToggleFullscreen()
    {
        if (_fullscreen)
        {
            if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.Restore();
            _fullscreen = false;
            _topBar.Visibility = Visibility.Visible;
            if (AppWindow.Presenter is OverlappedPresenter restored) restored.SetBorderAndTitleBar(true, true);
            _chromeFrame?.ShowTitleBar(true);
            _fullscreenButton.Content = "全屏";
            _cameraArea.Visibility = Visibility.Visible;
            _fullscreenButton.Visibility = Visibility.Visible;
            return;
        }
        _chromeFrame?.ShowTitleBar(false);
        AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
        var window = (OverlappedPresenter)AppWindow.Presenter;
        window.SetBorderAndTitleBar(false, false);
        window.Maximize();
        _fullscreen = true;
        _topBar.Visibility = Visibility.Visible;
        _fullscreenButton.Content = "退出全屏";
        RestartFullscreenTimer();
    }

    private void RestartFullscreenTimer()
    {
        _fullscreenTimer.Stop();
        if (_fullscreen) _fullscreenTimer.Start();
    }

    private void StopChromeTimers() => _fullscreenTimer?.Stop();

    private void ToggleMini()
    {
        _mini = !_mini;
        _floating.Visibility = _mini ? Visibility.Collapsed : Visibility.Visible;
        _bottomBar.Visibility = _mini || _correction is not null ? Visibility.Collapsed : Visibility.Visible;
        _miniButton.Visibility = _mini ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ToolbarPressed(object sender, PointerRoutedEventArgs args)
    {
        var point = (FrameworkElement)_bottomBar;
        _toolbarPressY = (int)args.GetCurrentPoint(point).Position.Y;
        _toolbarStartY = (int)_toolbarOffset;
        _toolbarDragging = false;
    }

    private void ToolbarMoved(object sender, PointerRoutedEventArgs args)
    {
        if (!args.Pointer.IsInContact) return;
        int current = (int)args.GetCurrentPoint(_bottomBar).Position.Y;
        if (!_toolbarDragging && Math.Abs(current - _toolbarPressY) > 14)
        {
            _toolbarDragging = true;
            ((UIElement)sender).CapturePointer(args.Pointer);
        }
        if (!_toolbarDragging) return;
        _toolbarOffset = Math.Clamp(_toolbarStartY + current - _toolbarPressY, -_root.ActualHeight / 2, _root.ActualHeight / 2);
        if (_floating is FrameworkElement element) element.Translation = new(0, (float)_toolbarOffset, 0);
    }

    private void ToolbarReleased(object sender, PointerRoutedEventArgs args)
    {
        bool dragged = _toolbarDragging;
        _toolbarDragging = false;
        if (dragged)
        {
            ((UIElement)sender).ReleasePointerCapture(args.Pointer);
            args.Handled = true;
        }
    }

    private void UpdateAdaptive()
    {
        if (_bottomTools is null) return;
        bool compact = _root.ActualWidth < 760;
        if (compact)
        {
            foreach (var label in new[] { "缩小", "放大", "复位", "镜像", "模式", "矫正" })
            {
                var item = _bottomTools.Children.OfType<Button>().FirstOrDefault(button => Equals(button.Tag, label));
                if (item is null) continue;
                _bottomTools.Children.Remove(item);
                _overflowItems.Add(item);
            }
        }
        else
        {
            var positions = new Dictionary<string, int>
            {
                ["缩小"] = 4, ["放大"] = 6, ["复位"] = 7, ["镜像"] = 8,
                ["模式"] = 9, ["矫正"] = 10
            };
            foreach (var item in _overflowItems.ToArray())
            {
                _bottomTools.Children.Insert(Math.Min(positions[(string)item.Tag], _bottomTools.Children.Count), item);
                _overflowItems.Remove(item);
            }
        }
        if (_fullscreen && !_galleryOpen && _gallery.Count > 0) SetGallery(true);
    }

    private void WireShortcuts()
    {
        _root.KeyDown += (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.F11) { ToggleFullscreen(); args.Handled = true; }
            else if (args.Key == Windows.System.VirtualKey.Escape && _fullscreen) { ToggleFullscreen(); args.Handled = true; }
            else if (args.Key == Windows.System.VirtualKey.Escape && _galleryOpen) { SetGallery(false); args.Handled = true; }
            else if (args.Key == Windows.System.VirtualKey.Space && _capture is not null) { _ = RunAsync(ToggleFreezeAsync); args.Handled = true; }
            else if (args.Key == Windows.System.VirtualKey.R) { Change(() => Rotate(Active, 1)); args.Handled = true; }
            else if (args.Key == Windows.System.VirtualKey.Enter && _capture is not null) { _ = RunAsync(CaptureAsync); args.Handled = true; }
        };
        _root.DoubleTapped += (_, _) => ToggleFullscreen();
    }

    private void ShowMore() => _moreMenu.ShowAt(_moreButton);

    private MenuFlyout BuildMoreMenu()
    {
        var menu = new MenuFlyout();
        menu.Items.Add(MenuItem("保存 PNG / PDF", SaveAsync));
        menu.Items.Add(MenuItem("保存对比画面", SaveComparisonAsync));
        menu.Items.Add(MenuItem("导出图库 PDF", ExportGalleryPdfAsync));
        menu.Items.Add(MenuItem("收起工具栏", () => { ToggleMini(); return Task.CompletedTask; }));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MenuItem("缩小", () => { Change(() => ActivePane?.Zoom(.8f)); return Task.CompletedTask; }));
        menu.Items.Add(MenuItem("放大", () => { Change(() => ActivePane?.Zoom(1.25f)); return Task.CompletedTask; }));
        menu.Items.Add(MenuItem("复位缩放", () => { Change(() => ActivePane?.Fit(reset: true)); return Task.CompletedTask; }));
        menu.Items.Add(MenuItem("水平镜像", () => { Change(() => Flip(Active, false)); return Task.CompletedTask; }));
        menu.Items.Add(MenuItem("画面模式", () => { _lookMenu.ShowAt(_moreButton); return Task.CompletedTask; }));
        menu.Items.Add(MenuItem("智能矫正", StartCorrection));
        menu.Items.Add(MenuItem("图库", () => { SetGallery(!_galleryOpen); return Task.CompletedTask; }));
        menu.Items.Add(MenuItem("打开本地图片", OpenImagesAsync));
        menu.Items.Add(MenuItem("插入白板", InsertAsync));
        menu.Items.Add(MenuItem("清空本节图库", () => { Change(ClearGallery); return Task.CompletedTask; }));
        menu.Items.Add(MenuItem("全屏 / 窗口", () => { ToggleFullscreen(); return Task.CompletedTask; }));
        return menu;
    }

    private MenuFlyout BuildLookMenu()
    {
        var menu = new MenuFlyout();
        foreach (var (title, look) in new[]
        {
            ("原图", ScanLook.Original), ("文档提亮", ScanLook.Color),
            ("黑白高对比", ScanLook.Monochrome), ("反色护眼", ScanLook.Inverted)
        })
            menu.Items.Add(MenuItem(title, () => ApplyLookAsync(look)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MenuItem("智能矫正", StartCorrection));
        return menu;
    }

    private static MenuFlyoutItem MenuItem(string title, Func<Task> action)
    {
        var item = new MenuFlyoutItem { Text = title };
        item.Click += async (_, _) => await action();
        return item;
    }

    private void Refresh()
    {
        if (_closed || _freezeButton is null) return;
        bool live = _capture is not null;
        bool hasItem = Active is not null;
        _freezeButton.IsEnabled = !_busy && live;
        _freezeButton.Label = _frozen is null ? "定格" : "恢复";
        _freezeButton.Glyph = _frozen is null ? Glyphs.Pause : Glyphs.Play;
        _captureButton.IsEnabled = !_busy && live;
        _rotateButton.IsEnabled = !_busy && hasItem;
        _compareButton.IsEnabled = !_busy;
        _zoomInButton.IsEnabled = _zoomOutButton.IsEnabled = _resetZoomButton.IsEnabled = !_busy && hasItem;
        _mirrorButton.IsEnabled = !_busy && hasItem;
        _modeButton.IsEnabled = _correctionButton.IsEnabled = !_busy && Active?.Rendered is not null;
        _insertButton.IsEnabled = !_busy && hasItem;
        _bottomBar.Visibility = !_mini && _correction is null ? Visibility.Visible : Visibility.Collapsed;
        _miniButton.Visibility = _mini ? Visibility.Visible : Visibility.Collapsed;
        _correctionBar.Visibility = _correction is null ? Visibility.Collapsed : Visibility.Visible;
        if (_emptyState is not null)
            _emptyState.Visibility = Active?.Size.X > 0 ? Visibility.Collapsed : Visibility.Visible;
        _galleryButton.Content = $"图库 ({_gallery.Count})";
        _galleryCount.Text = _gallery.Count.ToString();
        _galleryButton.IsEnabled = !_busy;
        _clearGalleryButton.IsEnabled = !_busy && _gallery.Count > 0;
        _cameras.IsEnabled = !_busy && _capture is null && !_starting;
        _cameraButton.IsEnabled = !_busy || live;
        _fullscreenButton.Content = _fullscreen ? "退出全屏" : "全屏";
        _freezeIndicator.Visibility = _frozen is null ? Visibility.Collapsed : Visibility.Visible;
        RefreshPanes();
        RefreshZoom();
        RefreshThumbnails();
    }

    private void CycleComparison()
    {
        SetLayout(_count == 1 ? 2 : _count == 2 ? 4 : 1);
        Toast(_count == 1 ? "单画面" : $"{_count} 分屏");
    }

    private void RefreshZoom() => _zoomText.Text = $"{MathF.Round((Active?.Zoom ?? 1) * 100)}%";

    private void CornerPressed(object sender, PointerRoutedEventArgs args)
    {
        if (_correction is null || _busy || Interacting) return;
        var point = args.GetCurrentPoint(_stage).Position;
        for (int index = 0; index < 4; index++)
        {
            var hit = new Windows.Foundation.Rect(Canvas.GetLeft(_cornerMarkers[index]) - 10,
                Canvas.GetTop(_cornerMarkers[index]) - 10, 52, 52);
            if (!hit.Contains(point)) continue;
            _cornerIndex = index;
            _cornerPointer = args.Pointer.PointerId;
            _cornerLayer.CapturePointer(args.Pointer);
            args.Handled = true;
            return;
        }
    }

    private void CornerMoved(object sender, PointerRoutedEventArgs args)
    {
        if (_cornerIndex < 0 || _correction is null || args.Pointer.PointerId != _cornerPointer) return;
        var item = _correction.Item;
        var point = args.GetCurrentPoint(_stage).Position;
        if (!Matrix3x2.Invert(item.Ink.ViewTransform, out var inverse)) return;
        var imagePoint = Vector2.Transform(new((float)point.X, (float)point.Y), inverse);
        var normalized = Vector2.Clamp(imagePoint / new Vector2(item.Original.Width - 1, item.Original.Height - 1),
            Vector2.Zero, Vector2.One);
        var previous = item.Corners[_cornerIndex];
        item.Corners[_cornerIndex] = normalized;
        if (!PaperScan.IsValid(item.Corners)) { item.Corners[_cornerIndex] = previous; return; }
        item.Id = Guid.NewGuid();
        RefreshCorrectionCorners();
        args.Handled = true;
    }

    private void CornerReleased(object sender, PointerRoutedEventArgs args)
    {
        if (_cornerIndex < 0 || args.Pointer.PointerId != _cornerPointer) return;
        _cornerIndex = -1;
        _cornerLayer.ReleasePointerCapture(args.Pointer);
        args.Handled = true;
    }

    private void RefreshCorrectionCorners()
    {
        if (_cornerLayer is null) return;
        _cornerLayer.Visibility = _correction is null ? Visibility.Collapsed : Visibility.Visible;
        if (_correction is null) return;
        var item = _correction.Item;
        var view = item.Ink.ViewTransform;
        for (int index = 0; index < 4; index++)
        {
            var point = Vector2.Transform(item.Corners[index] * new Vector2(item.Original.Width - 1, item.Original.Height - 1), view);
            _cornerOutline.Points[index] = new(point.X, point.Y);
            Canvas.SetLeft(_cornerMarkers[index], point.X - 16);
            Canvas.SetTop(_cornerMarkers[index], point.Y - 16);
        }
    }
}

