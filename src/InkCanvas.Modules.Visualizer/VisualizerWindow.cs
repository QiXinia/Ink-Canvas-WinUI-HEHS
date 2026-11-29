using System.Numerics;
using System.Text.Json;
using InkCanvas.Controls.Controls;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using WinRT.Interop;

namespace InkCanvas.Modules.Visualizer;

internal sealed class VisualizerWindow : Window
{
    private readonly IDocumentWorkspaceHost _host;
    private readonly MediaPlayerElement _preview = new() { Stretch = Stretch.Uniform };
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly Canvas _cornerLayer = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly ComboBox _cameras = new() { PlaceholderText = "选择摄像头", MinWidth = 145 };
    private readonly ComboBox _look = new() { ItemsSource = new[] { "原色", "彩色扫描", "黑白扫描" }, SelectedIndex = 1 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Text = "可拍摄讲义或打开一张照片。" };
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Button _take, _start, _detect, _apply, _edit, _save, _insert;
    private MediaCapture _capture;
    private MediaPlayer _player;
    private MediaSource _media;
    private ScanImage _source, _result;
    private Guid _scanId;
    private Vector2[] _corners;
    private bool _busy, _closed;
    internal Task Initialization { get; }
    private int _activeCorner = -1;
    private uint _pointerId;

    public VisualizerWindow(IDocumentWorkspaceHost host)
    {
        _host = host;
        Title = "视频展台";
        var bar = new WrapPanel();
        var operations = new WrapPanel();
        AutomationProperties.SetName(_cameras, "摄像头");
        AutomationProperties.SetName(_look, "扫描样式");
        bar.Children.Add(_cameras);
        _start = Button(bar, "开启预览", ToggleCameraAsync);
        _take = Button(bar, "拍摄", CaptureAsync);
        Button(bar, "打开图片", OpenImageAsync);
        _detect = Button(operations, "检测纸张", DetectAsync);
        operations.Children.Add(_look);
        _apply = Button(operations, "应用矫正", CorrectAsync);
        _edit = Button(operations, "调整边框", EditAsync);
        _save = Button(operations, "保存 PNG", SaveAsync);
        _insert = Button(operations, "插入白板", InsertAsync);
        var stage = new Grid { MinHeight = 120, Background = new SolidColorBrush(Microsoft.UI.Colors.Black) };
        stage.Children.Add(_preview);
        stage.Children.Add(_image);
        stage.Children.Add(_cornerLayer);
        _cornerLayer.SizeChanged += (_, _) => DrawCorners();
        _cornerLayer.PointerPressed += CornerPressed;
        _cornerLayer.PointerMoved += CornerMoved;
        _cornerLayer.PointerReleased += CornerReleased;
        _cornerLayer.PointerCaptureLost += (_, _) => _activeCorner = -1;
        var root = new Grid { RowSpacing = 12, Padding = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        AddRow(bar, 0); AddRow(stage, 1); AddRow(operations, 2); AddRow(_status, 3);
        Content = root;
        _look.SelectionChanged += (_, _) =>
        {
            if (_result is not null && !_busy) _ = RunAsync(CorrectAsync);
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _lifetime.Cancel();
            StopCamera();
            if (!_busy) _lifetime.Dispose();
        };
        Refresh();
        Initialization = RunAsync(LoadCamerasAsync);

        void AddRow(FrameworkElement element, int row)
        {
            Grid.SetRow(element, row);
            root.Children.Add(element);
        }
    }

    internal void UseNativeFrame() => WindowFrame.Attach(this, (FrameworkElement)Content).UseMica();

    private Button Button(Microsoft.UI.Xaml.Controls.Panel parent, string title, Func<Task> action)
    {
        var button = new Button { Content = title, MinHeight = 40 };
        button.Click += (_, _) => _ = RunAsync(action);
        parent.Children.Add(button);
        return button;
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (_busy || _closed) return;
        _busy = true;
        Refresh();
        try { await action(); }
        catch (OperationCanceledException) when (_closed) { }
        catch (Exception ex)
        {
            if (!_closed) _status.Text = ex.GetBaseException().Message;
        }
        finally
        {
            _busy = false;
            if (_closed) _lifetime.Dispose();
            else Refresh();
        }
    }

    private void Refresh()
    {
        _cameras.IsEnabled = !_busy && _capture is null;
        _start.IsEnabled = !_busy && _cameras.SelectedItem is DeviceInformation;
        _start.Content = _capture is null ? "开启预览" : "停止预览";
        _take.IsEnabled = !_busy && _capture is not null;
        _detect.IsEnabled = _apply.IsEnabled = !_busy && _source is not null && _capture is null;
        _edit.IsEnabled = !_busy && _result is not null && _capture is null;
        _look.IsEnabled = !_busy && _source is not null && _capture is null;
        _save.IsEnabled = _insert.IsEnabled = !_busy && _source is not null && _capture is null;
        _preview.Visibility = _capture is null ? Visibility.Collapsed : Visibility.Visible;
        _image.Visibility = _capture is null ? Visibility.Visible : Visibility.Collapsed;
        _cornerLayer.Visibility = _capture is null && _source is not null && _result is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task LoadCamerasAsync()
    {
        var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture).AsTask(_lifetime.Token);
        if (_closed) return;
        _cameras.DisplayMemberPath = nameof(DeviceInformation.Name);
        _cameras.ItemsSource = devices;
        _cameras.SelectedIndex = devices.Count == 0 ? -1 : 0;
        _cameras.SelectionChanged += (_, _) => Refresh();
        if (devices.Count == 0) _status.Text = "未检测到可用摄像头。仍可打开图片进行扫描。";
    }

    private async Task ToggleCameraAsync()
    {
        if (_capture is not null) { StopCamera(); _status.Text = "已停止预览"; return; }
        if (_cameras.SelectedItem is not DeviceInformation device) return;
        _status.Text = "正在打开摄像头…";
        var candidate = new MediaCapture();
        try
        {
            await candidate.InitializeAsync(new MediaCaptureInitializationSettings
            {
                VideoDeviceId = device.Id,
                StreamingCaptureMode = StreamingCaptureMode.Video,
                MemoryPreference = MediaCaptureMemoryPreference.Auto,
                SharingMode = MediaCaptureSharingMode.ExclusiveControl
            });
            _lifetime.Token.ThrowIfCancellationRequested();
            var source = candidate.FrameSources.Values.Where(item => item.Info.SourceKind == MediaFrameSourceKind.Color)
                .OrderBy(item => item.Info.MediaStreamType == MediaStreamType.VideoPreview ? 0 : 1).FirstOrDefault();
            if (source is null) throw new InvalidOperationException("摄像头没有可用的彩色预览流。");
            _capture = candidate;
            _capture.Failed += CaptureFailed;
            _media = MediaSource.CreateFromMediaFrameSource(source);
            _player = new MediaPlayer { Source = _media, AutoPlay = true, IsMuted = true };
            _preview.SetMediaPlayer(_player);
            _status.Text = "实时预览 · 拍摄后可拖动四角调整纸张边框";
        }
        catch
        {
            if (ReferenceEquals(_capture, candidate)) StopCamera();
            else candidate.Dispose();
            throw;
        }
    }

    private void CaptureFailed(MediaCapture sender, MediaCaptureFailedEventArgs args) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!ReferenceEquals(sender, _capture) || _closed) return;
            StopCamera();
            _status.Text = "摄像头已断开 " + args.Message;
            Refresh();
        });

    private void StopCamera()
    {
        if (_capture is null) return;
        _capture.Failed -= CaptureFailed;
        _preview.SetMediaPlayer(null);
        _player?.Dispose();
        _media?.Dispose();
        _capture.Dispose();
        _player = null; _media = null; _capture = null;
    }

    private async Task CaptureAsync()
    {
        if (_capture is null) return;
        using var stream = new InMemoryRandomAccessStream();
        await _capture.CapturePhotoToStreamAsync(ImageEncodingProperties.CreateJpeg(), stream);
        _lifetime.Token.ThrowIfCancellationRequested();
        StopCamera();
        stream.Seek(0);
        await LoadSourceAsync(stream);
    }

    private async Task OpenImageAsync()
    {
        var picker = new FileOpenPicker();
        foreach (string suffix in new[] { ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".tif", ".tiff" }) picker.FileTypeFilter.Add(suffix);
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var file = await picker.PickSingleFileAsync();
        if (file is null || _closed) return;
        await LoadImageFileAsync(file, _lifetime.Token);
    }

    private async Task LoadImageFileAsync(Windows.Storage.StorageFile file, CancellationToken token)
    {
        using var stream = await file.OpenReadAsync().AsTask(token);
        if (stream.Size > 80 * 1024 * 1024) throw new InvalidDataException("图片文件过大。");
        StopCamera();
        await LoadSourceAsync(stream, token);
    }

    private Task LoadSourceAsync(IRandomAccessStream stream) => LoadSourceAsync(stream, _lifetime.Token);

    private async Task LoadSourceAsync(IRandomAccessStream stream, CancellationToken token)
    {
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(token);
        uint max = Math.Max(decoder.PixelWidth, decoder.PixelHeight);
        if (max == 0 || max > 30000) throw new InvalidDataException("图片分辨率超出支持范围。");
        double ratio = Math.Min(1, 2800d / max);
        var transform = new BitmapTransform
        {
            ScaledWidth = Math.Max(2, (uint)(decoder.PixelWidth * ratio)),
            ScaledHeight = Math.Max(2, (uint)(decoder.PixelHeight * ratio)),
            InterpolationMode = BitmapInterpolationMode.Fant
        };
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask(token);
        var buffer = new Windows.Storage.Streams.Buffer(checked((uint)(bitmap.PixelWidth * bitmap.PixelHeight * 4)));
        bitmap.CopyToBuffer(buffer);
        using var data = DataReader.FromBuffer(buffer);
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        data.ReadBytes(pixels);
        await DetectAsync(new ScanImage(bitmap.PixelWidth, bitmap.PixelHeight, pixels), token);
    }

    private Task DetectAsync() => _source is null ? Task.CompletedTask : DetectAsync(_source, _lifetime.Token);

    private async Task DetectAsync(ScanImage source, CancellationToken token)
    {
        var corners = await Task.Run(() => PaperScan.Detect(source), token);
        await ShowAsync(source, token);
        _corners = corners;
        _source = source;
        _result = null;
        _scanId = Guid.NewGuid();
        DrawCorners();
        _status.Text = "拖动编号角点调整边框，完成后应用矫正。";
    }

    private async Task EditAsync()
    {
        _result = null;
        _scanId = Guid.NewGuid();
        await ShowAsync(_source);
        DrawCorners();
    }

    private Task CorrectAsync() => CorrectAsync((ScanLook)Math.Max(0, _look.SelectedIndex), _lifetime.Token);

    private async Task CorrectAsync(ScanLook look, CancellationToken token)
    {
        _status.Text = "正在矫正与增强…";
        var source = _source;
        var corners = (Vector2[])_corners.Clone();
        var result = await Task.Run(() => PaperScan.Render(source, corners, look, 2400, token), token);
        token.ThrowIfCancellationRequested();
        await ShowAsync(result, token);
        _result = result;
        _scanId = Guid.NewGuid();
        _status.Text = $"扫描结果 · {result.Width} × {result.Height}";
    }

    private Task ShowAsync(ScanImage image) => ShowAsync(image, _lifetime.Token);

    private async Task ShowAsync(ScanImage image, CancellationToken token)
    {
        using var stream = await EncodeAsync(image, token);
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(stream).AsTask(token);
        token.ThrowIfCancellationRequested();
        if (!_closed) _image.Source = bitmap;
    }

    private static async Task<InMemoryRandomAccessStream> EncodeAsync(ScanImage image, CancellationToken token)
    {
        var stream = new InMemoryRandomAccessStream();
        try
        {
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream).AsTask(token);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)image.Width, (uint)image.Height,
                96, 96, image.Pixels);
            await encoder.FlushAsync().AsTask(token);
            stream.Seek(0);
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    private async Task SaveAsync()
    {
        var picker = new FileSavePicker { SuggestedFileName = "课堂扫描 " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") };
        picker.FileTypeChoices.Add("PNG 图片", new List<string> { ".png" });
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var file = await picker.PickSaveFileAsync();
        if (file is null || _closed) return;
        using var encoded = await EncodeAsync(_result ?? _source, _lifetime.Token);
        using var output = await file.OpenAsync(Windows.Storage.FileAccessMode.ReadWrite);
        output.Size = 0;
        await RandomAccessStream.CopyAndCloseAsync(encoded.GetInputStreamAt(0), output.GetOutputStreamAt(0));
        if (!_closed) _status.Text = "已保存 " + file.Name;
    }

    private async Task InsertAsync()
    {
        if (!await InsertAsync(_lifetime.Token)) _status.Text = "白板页面或操作已变更，请重新插入。";
    }

    private async Task<bool> InsertAsync(CancellationToken token)
    {
        var image = _result ?? _source;
        var target = _host.Board.Current;
        byte[] bytes = await ScanBytesAsync(image, token);
        token.ThrowIfCancellationRequested();
        if (!ReferenceEquals(target, _host.Board.Current) || target.HasActiveInteraction || target.Playback is not null)
            return false;
        if (!Matrix3x2.Invert(target.ViewTransform, out var inverse)) return false;
        var center = Vector2.Transform(target.ViewCenter, inverse);
        float width = Math.Min(640, image.Width), height = width * image.Height / image.Width;
        if (height > 660) { width *= 660 / height; height = 660; }
        if (_host.Board.AddImage(new BoardImageAsset
        {
            Data = bytes, Name = "展台扫描.png", ContentType = "image/png", Width = width, Height = height,
            Left = center.X - width / 2, Top = center.Y - height / 2
        }))
        {
            _host.ShowBoard();
            _status.Text = "已插入白板，可用撤销删除。";
            return true;
        }
        return false;
    }

    private static async Task<byte[]> ScanBytesAsync(ScanImage image, CancellationToken token)
    {
        using var encoded = await EncodeAsync(image, token);
        using var reader = new DataReader(encoded.GetInputStreamAt(0));
        int length = checked((int)encoded.Size);
        await reader.LoadAsync((uint)length).AsTask(token);
        var bytes = new byte[length];
        reader.ReadBytes(bytes);
        return bytes;
    }

    internal object AssistantScanState()
    {
        var image = _result ?? _source;
        return new { open = !_closed, busy = _busy, cameraPreview = _capture is not null, corrected = _result is not null,
            scanId = image is null ? (Guid?)null : _scanId, width = image?.Width, height = image?.Height };
    }

    internal async Task<AssistantToolResult> RunAssistantScanAsync(string action, Guid? scanId, string option, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_closed || _busy || _activeCorner >= 0 || _capture is not null || _source is null && action != "open_image")
            throw new InvalidOperationException("视频展台当前没有可操作的图像，或正在调整。");
        if (scanId is { } id && _scanId != id) throw new InvalidOperationException("图像已变更，请重新读取扫描状态。");
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        _busy = true;
        Refresh();
        byte[] preview = null;
        bool inserted = false;
        try
        {
            switch (action)
            {
                case "open_image":
                    var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(option).AsTask(operation.Token);
                    await LoadImageFileAsync(file, operation.Token);
                    break;
                case "preview":
                    preview = await ScanBytesAsync(_result ?? _source, operation.Token);
                    break;
                case "correct":
                    var look = option switch
                    {
                        "original" => ScanLook.Original, "color" => ScanLook.Color, "mono" => ScanLook.Monochrome,
                        null => (ScanLook)Math.Max(0, _look.SelectedIndex), _ => throw new ArgumentException("扫描样式无效。"),
                    };
                    await CorrectAsync(look, operation.Token);
                    break;
                case "insert":
                    inserted = await InsertAsync(operation.Token);
                    if (!inserted) throw new InvalidOperationException("白板页面或操作已变更，图像未插入。");
                    break;
            }
        }
        finally
        {
            _busy = false;
            if (_closed) _lifetime.Dispose();
            else Refresh();
        }
        return new(JsonSerializer.Serialize(new { scan = AssistantScanState(), inserted }), preview);
    }

    private (Vector2 Origin, Vector2 Size) ImageRect()
    {
        var size = new Vector2((float)_cornerLayer.ActualWidth, (float)_cornerLayer.ActualHeight);
        if (_source is null) return (default, default);
        var image = new Vector2(_source.Width, _source.Height);
        image *= Math.Min(size.X / image.X, size.Y / image.Y);
        return ((size - image) / 2, image);
    }

    private void DrawCorners()
    {
        _cornerLayer.Children.Clear();
        if (_corners is null) return;
        var (origin, size) = ImageRect();
        if (size.X <= 0 || size.Y <= 0) return;
        var points = _corners.Select(p => origin + p * size).ToArray();
        var accent = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 69, 167, 252));
        var polygon = new Polygon { Stroke = accent, StrokeThickness = 2, IsHitTestVisible = false };
        for (int i = 0; i < points.Length; i++) polygon.Points.Add(new Windows.Foundation.Point(points[i].X, points[i].Y));
        _cornerLayer.Children.Add(polygon);
        for (int i = 0; i < points.Length; i++)
        {
            var marker = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = accent, IsHitTestVisible = false,
                Child = new TextBlock { Text = (i + 1).ToString(), HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Microsoft.UI.Colors.Black) }
            };
            Canvas.SetLeft(marker, points[i].X - 15); Canvas.SetTop(marker, points[i].Y - 15);
            _cornerLayer.Children.Add(marker);
        }
    }

    private void CornerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_busy || _corners is null || _activeCorner >= 0) return;
        var position = e.GetCurrentPoint(_cornerLayer).Position;
        var point = new Vector2((float)position.X, (float)position.Y);
        var (origin, size) = ImageRect();
        float nearest = 38 * 38;
        for (int i = 0; i < _corners.Length; i++)
        {
            float distance = Vector2.DistanceSquared(point, origin + _corners[i] * size);
            if (distance >= nearest) continue;
            nearest = distance;
            _activeCorner = i;
        }
        if (_activeCorner < 0) return;
        if (!_cornerLayer.CapturePointer(e.Pointer)) { _activeCorner = -1; return; }
        _pointerId = e.Pointer.PointerId;
        e.Handled = true;
    }

    private void CornerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_activeCorner < 0 || _busy || e.Pointer.PointerId != _pointerId) return;
        var position = e.GetCurrentPoint(_cornerLayer).Position;
        var (origin, size) = ImageRect();
        if (size.X <= 0 || size.Y <= 0) return;
        var previous = _corners[_activeCorner];
        _corners[_activeCorner] = Vector2.Clamp((new Vector2((float)position.X, (float)position.Y) - origin) / size, Vector2.Zero, Vector2.One);
        if (!PaperScan.IsValid(_corners)) _corners[_activeCorner] = previous;
        else
        {
            if (_corners[_activeCorner] != previous) _scanId = Guid.NewGuid();
            DrawCorners();
        }
        e.Handled = true;
    }

    private void CornerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_activeCorner < 0 || e.Pointer.PointerId != _pointerId) return;
        _activeCorner = -1;
        _cornerLayer.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }
}
