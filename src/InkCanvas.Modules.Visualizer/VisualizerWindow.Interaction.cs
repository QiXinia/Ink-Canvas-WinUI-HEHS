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
            if (AppWindow.Presenter is OverlappedPresenter restored)
            {
                restored.SetBorderAndTitleBar(true, true);
                restored.Restore();
            }
            _chromeFrame?.ShowTitleBar(true);
            _fullscreen = false;
            return;
        }

        _chromeFrame?.ShowTitleBar(false);
        AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
        var window = (OverlappedPresenter)AppWindow.Presenter;
        window.SetBorderAndTitleBar(false, false);
        window.Maximize();
        _fullscreen = true;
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

    private void Refresh()
    {
        if (_closed) return;
        _emptyState.Visibility = Active?.Size.X > 0 ? Visibility.Collapsed : Visibility.Visible;
        _freezeIndicator.Visibility = _frozen is null ? Visibility.Collapsed : Visibility.Visible;
        RefreshPanes();
        RefreshThumbnails();
    }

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

