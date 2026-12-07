using System.Numerics;
using InkCanvas.Core.Localization;
using InkCanvas.Host.Contracts;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage;
using Microsoft.UI.Dispatching;

namespace InkCanvas.Modules.Visualizer;

internal sealed partial class VisualizerWindow : Window, IDocumentWorkspace, IDocumentToolbar
{
    private readonly IDocumentWorkspaceHost _host;
    private readonly bool _openedFromBoard;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Grid _root = new() { RequestedTheme = ElementTheme.Dark, Background = Brush(0, 0, 0, 0) };
    private readonly Grid _stage = new();
    private readonly List<FrameItem> _gallery = new();
    private readonly Pane[] _panes = new Pane[4];
    private readonly FrameItem _live;
    private readonly DispatcherQueueTimer _toastTimer;
    private int _count = 1, _selected, _nextPhoto;
    private bool _closed, _busy, _attached;
    private FrameItem Active => _panes[_selected].Item;
    private bool Interacting => _cornerIndex >= 0 || _panes.Any(pane => pane.Contact);
    internal Task Initialization { get; private set; } = Task.CompletedTask;

    public VisualizerWindow(IDocumentWorkspaceHost host)
    {
        _host = host;
        _openedFromBoard = host.IsBoardOpen;
        _live = new FrameItem(this, Loc.T("modules.other.visualizer.window.live"));
        for (int i = 0; i < _panes.Length; i++) _panes[i] = new Pane(this, i);
        Title = Loc.T("modules.other.visualizer.module.name");
        _toastTimer = DispatcherQueue.CreateTimer();
        _toastTimer.Interval = TimeSpan.FromSeconds(2);
        _toastTimer.IsRepeating = false;
        _toastTimer.Tick += (_, _) => _toast.Visibility = Visibility.Collapsed;
        BuildLayout();
        Content = _root;
        LocalizedTypography.ApplyToWindow(this);
        SetLayout(1);
        Refresh();
        Closed += (_, _) =>
        {
            if (_attached)
            {
                _host.Detach(this);
                _attached = false;
            }
            _closed = true;
            _lifetime.Cancel();
            _toastTimer.Stop();
            _cameraSettings?.Hide();
            StopCamera();
            foreach (var pane in _panes) pane.Dispose();
            _live.Dispose();
            foreach (var item in _gallery) item.Dispose();
            if (_correction?.Temporary == true) _correction.Item.Dispose();
            if (!_busy) _lifetime.Dispose();
        };
    }

    internal void Initialize(bool startPreview)
    {
        UseNativeFrame();
        Initialization = RunAsync(async () =>
        {
            if (_openedFromBoard && !await _host.CloseActiveBoardAsync())
            {
                Close();
                return;
            }
            if (!await _host.CloseActiveDocumentAsync())
            {
                Close();
                return;
            }
            if (_closed) return;
            _host.Attach(this);
            _attached = true;
            await LoadCamerasAsync();
            if (startPreview && PreferredCamera is { } device) await StartCameraAsync(device);
        });
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (_closed || _busy || Interacting) return;
        _busy = true;
        Refresh();
        try { await action(); }
        catch (OperationCanceledException) when (_closed) { }
        catch (Exception error) { if (!_closed) Toast(error.GetBaseException().Message); }
        finally { CompleteOperation(); }
    }

    private void CompleteOperation()
    {
        _busy = false;
        if (_closed) _lifetime.Dispose();
        else Refresh();
    }

    private void Toast(string message)
    {
        if (_closed) return;
        _toastText.Text = message;
        _toast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void Change(Action action)
    {
        if (_closed || _busy || Interacting || _correction is not null) return;
        action();
        Refresh();
    }

    private void SelectPane(int index)
    {
        if (_selected == index || _busy || _correction is not null || Interacting) return;
        _selected = index;
        NotifyControllerChanged();
        Refresh();
    }

    private void SetLayout(int count)
    {
        if (count == 1 && _selected != 0)
        {
            (_panes[0].Item, _panes[_selected].Item) = (_panes[_selected].Item, _panes[0].Item);
            _selected = 0;
        }
        if (_selected >= count) _selected = 0;
        _count = count;
        if (_count > 1)
        {
            foreach (var item in Enumerable.Repeat(_live, _capture is null ? 0 : 1).Concat(_gallery))
            {
                if (_panes.Take(_count).Any(pane => ReferenceEquals(pane.Item, item))) continue;
                var empty = _panes.Take(_count).FirstOrDefault(pane => pane.Item is null);
                if (empty is null) break;
                AssignItem(empty.Index, item);
            }
            _galleryOpen = true;
        }
        _stage.Children.Clear();
        _stage.RowDefinitions.Clear();
        _stage.ColumnDefinitions.Clear();
        int columns = count == 1 ? 1 : 2;
        for (int i = 0; i < columns; i++) _stage.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < count / columns; i++) _stage.RowDefinitions.Add(new RowDefinition());
        for (int i = 0; i < count; i++)
        {
            var pane = _panes[i];
            Grid.SetColumn(pane.Root, i % columns);
            Grid.SetRow(pane.Root, i / columns);
            _stage.Children.Add(pane.Root);
        }
        if (_cornerLayer is not null && !_stage.Children.Contains(_cornerLayer)) _stage.Children.Add(_cornerLayer);
        RefreshPanes();
        SetGallery(_galleryOpen);
        NotifyControllerChanged();
    }

    private void AssignItem(int index, FrameItem item)
    {
        var other = _panes.FirstOrDefault(pane => pane.Index != index && ReferenceEquals(pane.Item, item));
        if (other is not null) other.Item = _panes[index].Item;
        _panes[index].Item = item;
        NotifyControllerChanged();
    }

    private void ChooseItem(FrameItem item)
    {
        if (ReferenceEquals(item, _live) && _capture is null) return;
        AssignItem(_selected, item);
        RefreshPanes();
    }

    private void RefreshPanes()
    {
        var visible = _panes.Take(_count).ToArray();
        foreach (var pane in _panes)
        {
            if (!visible.Contains(pane) || !ReferenceEquals(pane.Attached, pane.Item)) pane.Detach();
        }
        foreach (var pane in visible) pane.Present();
    }

    private async Task<FrameItem> AddPhotoAsync(ScanImage image, StorageFile original, CancellationToken token,
        IReadOnlyList<InkCanvas.Core.Ink.InkStroke> strokes = null, ScanLook look = ScanLook.Original)
    {
        var rendered = await RenderLookAsync(image, look, token);
        var bitmap = await ToBitmapSourceAsync(rendered, token);
        var thumbnail = await ToBitmapSourceAsync(Resize(rendered, 180), token);
        token.ThrowIfCancellationRequested();
        var item = new FrameItem(this, Loc.T("modules.other.visualizer.window.photoName", ++_nextPhoto))
        {
            Original = image, OriginalFile = original, Rendered = rendered, Bitmap = bitmap, Thumbnail = thumbnail, Look = look
        };
        ReplaceInk(item.Ink, strokes);
        _gallery.Add(item);
        AppendThumbnail(item);
        return item;
    }

    private async Task OpenImagesAsync()
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        foreach (string suffix in new[] { ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".tif", ".tiff" }) picker.FileTypeFilter.Add(suffix);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        var files = await picker.PickMultipleFilesAsync();
        if (_closed || files.Count == 0) return;

        var imported = new List<FrameItem>();
        foreach (var file in files)
        {
            try { imported.Add(await ImportAsync(file, _lifetime.Token)); }
            catch (Exception error) when (error is not OperationCanceledException && !_closed)
            {
                Toast($"{file.Name}: {error.GetBaseException().Message}");
            }
        }
        if (imported.Count == 0) return;
        ChooseItem(imported[0]);
        int next = 1;
        foreach (var pane in _panes.Take(_count).Where(pane => pane.Item is null))
        {
            if (next == imported.Count) break;
            AssignItem(pane.Index, imported[next++]);
        }
        _galleryOpen = true;
        RefreshPanes();
        SetGallery(true);
        if (imported.Count == files.Count) Toast(Loc.T("modules.other.visualizer.window.imported", imported.Count));
    }

    private async Task<FrameItem> ImportAsync(StorageFile file, CancellationToken token)
    {
        using var stream = await file.OpenReadAsync().AsTask(token);
        if (stream.Size > 80 * 1024 * 1024) throw new InvalidDataException(Loc.T("modules.other.visualizer.window.imageTooLarge"));
        var image = await DecodeAsync(stream, token);
        return await AddPhotoAsync(image, file, token);
    }

    private void ClearGallery()
    {
        foreach (var pane in _panes)
            if (pane.Item is not null && !ReferenceEquals(pane.Item, _live)) pane.Item = null;
        if (_capture is not null && !_panes.Take(_count).Any(pane => ReferenceEquals(pane.Item, _live)))
            AssignItem(_selected, _live);
        RefreshPanes();
        foreach (var item in _gallery) item.Dispose();
        _gallery.Clear();
        _photoList.Children.Clear();
        _thumbs.Clear();
        _nextPhoto = 0;
        Toast(Loc.T("modules.other.visualizer.window.galleryCleared"));
        NotifyControllerChanged();
    }
}
