using System.Numerics;
using InkCanvas.Core.Localization;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;
using Windows.Devices.Enumeration;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.Media.Devices;
using Windows.Media.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.Visualizer;

internal sealed partial class VisualizerWindow
{
    private IReadOnlyList<DeviceInformation> _devices = [];
    private DeviceInformation PreferredCamera => _devices.FirstOrDefault(device => device.Id == _lastDeviceId)
        ?? _devices.FirstOrDefault();

    private Task StartPreferredCameraAsync()
    {
        if (PreferredCamera is { } device) return StartCameraAsync(device);
        Toast(Loc.T("modules.other.visualizer.camera.notDetected"));
        return Task.CompletedTask;
    }

    private async Task LoadCamerasAsync()
    {
        try
        {
            string preference = Path.Combine(_host.DataDirectory, "visualizer-camera.json");
            if (File.Exists(preference)) _lastDeviceId = await File.ReadAllTextAsync(preference, _lifetime.Token);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture).AsTask(_lifetime.Token);
        if (_closed) return;
        _devices = devices.ToArray();
        if (devices.Count == 0) Toast(Loc.T("modules.other.visualizer.camera.notDetected"));
    }

    private async Task StartCameraAsync(DeviceInformation device)
    {
        if (_capture is not null || _starting || _closed) return;
        _starting = true;
        Refresh();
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
            var source = candidate.FrameSources.Values
                .Where(item => item.Info.SourceKind == MediaFrameSourceKind.Color)
                .OrderBy(item => item.Info.MediaStreamType == MediaStreamType.VideoPreview ? 0 : 1)
                .FirstOrDefault() ?? throw new InvalidOperationException(Loc.T("modules.other.visualizer.camera.noColorStream"));
            _capture = candidate;
            _cameraSource = source;
            _lastDeviceId = device.Id;
            try
            {
                Directory.CreateDirectory(_host.DataDirectory);
                await File.WriteAllTextAsync(Path.Combine(_host.DataDirectory, "visualizer-camera.json"),
                    device.Id, _lifetime.Token);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            _capture.Failed += CaptureFailed;
            _media = MediaSource.CreateFromMediaFrameSource(source);
            _player = new MediaPlayer { AutoPlay = true, IsMuted = true };
            _player.MediaFailed += PreviewFailed;
            _preview.SetMediaPlayer(_player);
            var format = source.CurrentFormat?.VideoFormat;
            _live.LiveSize = new(format?.Width ?? 640, format?.Height ?? 480);
            _frozen = null;
            _player.Source = _media;
            _player.Play();
            if (!_panes.Take(_count).Any(pane => ReferenceEquals(pane.Item, _live)))
            {
                var empty = _panes.Take(_count).FirstOrDefault(pane => pane.Item is null);
                AssignItem(empty?.Index ?? _selected, _live);
            }
            foreach (var pane in _panes) pane.Present();
            Toast(device.Name);
        }
        catch
        {
            if (ReferenceEquals(candidate, _capture)) StopCamera();
            else candidate.Dispose();
            throw;
        }
        finally
        {
            _starting = false;
            Refresh();
        }
    }

    private void StopCamera()
    {
        if (_capture is null) return;
        _capture.Failed -= CaptureFailed;
        _preview.SetMediaPlayer(null);
        if (_player is not null) _player.MediaFailed -= PreviewFailed;
        _player?.Dispose();
        _media?.Dispose();
        _capture.Dispose();
        _player = null;
        _media = null;
        _capture = null;
        _cameraSource = null;
        _frozen = null;
        _live.LiveSize = Vector2.Zero;
        _live.Bitmap = null;
        _live.Rendered = null;
        foreach (var pane in _panes) pane.Present();
    }

    private void CaptureFailed(MediaCapture sender, MediaCaptureFailedEventArgs args) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!ReferenceEquals(sender, _capture) || _closed) return;
            StopCamera();
            Toast(Loc.T("modules.other.visualizer.camera.disconnected", args.Message));
            Refresh();
        });

    private void PreviewFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!ReferenceEquals(sender, _player) || _closed) return;
            StopCamera();
            Toast(Loc.T("modules.other.visualizer.camera.previewFailed", args.ErrorMessage));
            Refresh();
        });

    private async Task CaptureAsync()
    {
        if (_capture is null) return;
        var frame = await CapturePreviewFrameAsync(_lifetime.Token);
        var photo = await AddPhotoAsync(frame, null, _lifetime.Token, _live.Ink.Document.Strokes.ToArray());
        ChooseItem(photo);
        if (_count > 1)
        {
            var empty = _panes.Take(_count).FirstOrDefault(pane => pane.Item is null);
            if (empty is not null && empty.Index != _selected) AssignItem(empty.Index, _live);
        }
        _frozen = null;
        foreach (var pane in _panes) pane.Present();
        SetGallery(true);
        Toast(Loc.T("modules.other.visualizer.camera.captured", photo.Name));
    }

    private Task ToggleFreezeAsync()
    {
        if (_capture is null) return Task.CompletedTask;
        if (_frozen is null) return FreezeAsync();
        _frozen = null;
        _live.Bitmap = null;
        _live.Rendered = null;
        _live.LiveSize = _cameraSource?.CurrentFormat is { } format
            ? new(format.VideoFormat.Width, format.VideoFormat.Height) : new(640, 480);
        foreach (var pane in _panes) pane.Present();
        Toast(Loc.T("modules.other.visualizer.camera.liveRestored"));
        Refresh();
        return Task.CompletedTask;
    }

    private async Task FreezeAsync()
    {
        _frozen = await CapturePreviewFrameAsync(_lifetime.Token);
        _live.Bitmap = await ToBitmapSourceAsync(_frozen, _lifetime.Token);
        _live.Rendered = _frozen;
        _live.LiveSize = new(_frozen.Width, _frozen.Height);
        foreach (var pane in _panes) pane.Present();
        Toast(Loc.T("modules.other.visualizer.camera.frozen"));
    }

    private async Task<ScanImage> CapturePreviewFrameAsync(CancellationToken token)
    {
        using var reader = await _capture.CreateFrameReaderAsync(_cameraSource, MediaEncodingSubtypes.Bgra8).AsTask(token);
        var ready = new TaskCompletionSource<ScanImage>(TaskCreationOptions.RunContinuationsAsynchronously);
        int reading = 0;
        reader.FrameArrived += Arrived;
        bool started = false;
        try
        {
            started = await reader.StartAsync().AsTask(token) == MediaFrameReaderStartStatus.Success;
            if (!started) throw new InvalidOperationException(Loc.T("modules.other.visualizer.camera.captureFailed"));
            try { return await ready.Task.WaitAsync(TimeSpan.FromSeconds(4), token); }
            catch (TimeoutException) { throw new InvalidOperationException(Loc.T("modules.other.visualizer.camera.noFrame")); }
        }
        finally
        {
            reader.FrameArrived -= Arrived;
            if (started) await reader.StopAsync();
        }

        async void Arrived(MediaFrameReader source, MediaFrameArrivedEventArgs args)
        {
            if (ready.Task.IsCompleted || Interlocked.Exchange(ref reading, 1) != 0) return;
            try
            {
                using var frame = source.TryAcquireLatestFrame();
                var video = frame?.VideoMediaFrame;
                if (video is null) return;
                using var bitmap = video.SoftwareBitmap ?? (video.Direct3DSurface is { } surface
                    ? await SoftwareBitmap.CreateCopyFromSurfaceAsync(surface).AsTask(token).ConfigureAwait(false) : null);
                if (bitmap is null) return;
                using var converted = bitmap.BitmapPixelFormat == BitmapPixelFormat.Bgra8 ? null
                    : SoftwareBitmap.Convert(bitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
                ready.TrySetResult(ReadBitmap(converted ?? bitmap));
            }
            catch (Exception error) { ready.TrySetException(error); }
            finally { Volatile.Write(ref reading, 0); }
        }
    }

    private void OpenCameraSettings(FrameworkElement anchor)
    {
        var controller = _capture?.VideoDeviceController;
        if (_closed || _busy || controller is null || !anchor.IsLoaded) return;
        var body = new StackPanel { Spacing = 8, MinWidth = 280, Padding = new Thickness(12) };
        body.Children.Add(new TextBlock { Text = Loc.T("modules.other.visualizer.camera.resolution") });
        var source = _cameraSource;
        var formats = source.SupportedFormats.Where(format => format.VideoFormat.Width >= 320).ToArray();
        var size = new ComboBox
        {
            ItemsSource = formats.Select(format => $"{format.VideoFormat.Width} × {format.VideoFormat.Height}").ToArray(),
            MinHeight = 44
        };
        size.SelectedIndex = Array.FindIndex(formats, format => format.VideoFormat.Width == source.CurrentFormat?.VideoFormat.Width
            && format.VideoFormat.Height == source.CurrentFormat?.VideoFormat.Height);
        size.SelectionChanged += async (_, _) =>
        {
            if (_busy || size.SelectedIndex < 0 || size.SelectedIndex >= formats.Length) return;
            try
            {
                await source.SetFormatAsync(formats[size.SelectedIndex]).AsTask(_lifetime.Token);
                _live.LiveSize = new(source.CurrentFormat.VideoFormat.Width, source.CurrentFormat.VideoFormat.Height);
                foreach (var pane in _panes) pane.Fit(reset: true);
            }
            catch (Exception error) { Toast(error.GetBaseException().Message); }
        };
        body.Children.Add(size);

        var focus = MakeTextButton((UIElement)null, Loc.T("modules.other.visualizer.camera.autofocus"), async () =>
        {
            var focusControl = controller.FocusControl;
            if (focusControl is null || !focusControl.Supported) { Toast(Loc.T("modules.other.visualizer.camera.autofocusUnsupported")); return; }
            await focusControl.FocusAsync().AsTask(_lifetime.Token);
            Toast(Loc.T("modules.other.visualizer.camera.autofocusDone"));
        });
        focus.IsEnabled = controller.FocusControl?.Supported == true;
        body.Children.Add(focus);

        var frequency = new ComboBox { ItemsSource = new[] { Loc.T("modules.other.visualizer.camera.antiFlicker"), "50 Hz", "60 Hz" }, MinHeight = 44 };
        controller.TryGetPowerlineFrequency(out var currentFrequency);
        frequency.SelectedIndex = currentFrequency switch
        {
            PowerlineFrequency.FiftyHertz => 1, PowerlineFrequency.SixtyHertz => 2, _ => 0
        };
        frequency.SelectionChanged += (_, _) => controller.TrySetPowerlineFrequency(frequency.SelectedIndex switch
        {
            1 => PowerlineFrequency.FiftyHertz, 2 => PowerlineFrequency.SixtyHertz, _ => PowerlineFrequency.Auto
        });
        body.Children.Add(frequency);

        foreach (var (label, property) in new[]
        {
            (Loc.T("modules.other.visualizer.camera.brightness"), controller.Brightness), (Loc.T("modules.other.visualizer.camera.contrast"), controller.Contrast), (Loc.T("modules.other.visualizer.camera.exposure"), controller.Exposure)
        })
        {
            if (property is null || !property.Capabilities.Supported) continue;
            body.Children.Add(new TextBlock { Text = label });
            var slider = new Slider { Minimum = property.Capabilities.Min, Maximum = property.Capabilities.Max,
                Value = property.TryGetValue(out var current) ? current : 0 };
            slider.ValueChanged += (_, args) => property.TrySetValue((int)args.NewValue);
            body.Children.Add(slider);
        }
        body.Children.Add(MakeTextButton((UIElement)null, Loc.T("modules.other.visualizer.camera.stopPreview"), () =>
        {
            _cameraSettings.Hide();
            Change(() => { StopCamera(); Toast(Loc.T("modules.other.visualizer.camera.previewStopped")); });
            return Task.CompletedTask;
        }));
        _cameraSettings?.Hide();
        _cameraSettings = new Flyout { Content = body, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Top };
        _cameraSettings.ShowAt(anchor);
    }

    private static ScanImage ReadBitmap(SoftwareBitmap bitmap)
    {
        var pixels = new byte[checked(bitmap.PixelWidth * bitmap.PixelHeight * 4)];
        var buffer = new Windows.Storage.Streams.Buffer((uint)pixels.Length);
        bitmap.CopyToBuffer(buffer);
        using var reader = DataReader.FromBuffer(buffer);
        reader.ReadBytes(pixels);
        return new(bitmap.PixelWidth, bitmap.PixelHeight, pixels);
    }
}

