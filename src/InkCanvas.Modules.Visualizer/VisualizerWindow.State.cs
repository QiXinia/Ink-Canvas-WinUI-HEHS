using InkCanvas.Controls.Controls;
using InkCanvas.Core.Input;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Settings;
using InkCanvas.Ink;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace InkCanvas.Modules.Visualizer;

internal sealed partial class VisualizerWindow
{
    private static readonly SolidColorBrush PanelBrush = Brush(29, 31, 36, 224);
    private static readonly SolidColorBrush BorderBrush = Brush(255, 255, 255, 30);
    private static readonly SolidColorBrush TextBrush = Brush(243, 245, 248);
    private static readonly SolidColorBrush DimBrush = Brush(180, 189, 201);

    private Border _toast, _freezeIndicator;
    private Border _topBar;
    private Grid _galleryGrid, _cornerLayer;
    private StackPanel _photoList, _bottomTools, _bottomBar, _cameraArea;
    private ScrollViewer _galleryScroll;
    private TextBlock _toastText, _galleryCount, _zoomText, _freezeBadge;
    private Button _galleryButton, _galleryHideButton, _captureButton, _rotateButton;
    private Button _compareButton, _zoomOutButton, _zoomInButton, _resetZoomButton, _mirrorButton;
    private Button _modeButton, _correctionButton, _insertButton;
    private Button _clearGalleryButton, _fullscreenButton, _miniButton, _moreButton, _cameraButton;
    private TouchIconButton _freezeButton;
    private ComboBox _cameras;
    private MediaPlayerElement _preview;
    private FrameworkElement _floating;
    private FrameworkElement _emptyState;
    private FrameworkElement _correctionBar;
    private Polygon _cornerOutline;
    private readonly Border[] _cornerMarkers = new Border[4];
    private readonly List<Button> _overflowItems = new();
    private readonly List<ThumbView> _thumbs = new();
    private MenuFlyout _moreMenu, _lookMenu;
    private Flyout _cameraSettings;
    private readonly RectangleGeometry _stageClip = new();
    private DispatcherQueueTimer _fullscreenTimer;
    private InkCanvas.Controls.Controls.WindowFrame _chromeFrame;
    private bool _galleryOpen, _fullscreen, _mini, _toolbarDragging, _starting, _correctionApplying;
    private int _toolbarPressY, _toolbarStartY, _cornerIndex = -1;
    private double _toolbarOffset;
    private uint _cornerPointer;
    private string _lastDeviceId;
    private CorrectionSession _correction;
    private InkController _reportedController;

    public Window Window => this;
    public InkController Controller => Active?.Ink ?? _live.Ink;
    public GestureSettings Gestures { get; } = new() { IsEnableMultiTouchMode = false };
    public bool SupportsViewRotation => false;
    public bool CanEdit => true;
    internal bool IsWorkspaceAttached => _attached;
    public event Action ControllerChanged;
    public event Action InputBegan;

    public void ApplySettings()
    {
        _host.ConfigureController(_live.Ink);
        foreach (var item in _gallery) _host.ConfigureController(item.Ink);
    }

    public Task<bool> SaveAsync(bool saveAs = false) => Task.FromResult(true);

    public Task<bool> CloseAsync()
    {
        Close();
        return Task.FromResult(true);
    }

    private void NotifyControllerChanged()
    {
        var controller = Controller;
        if (ReferenceEquals(controller, _reportedController)) return;
        _reportedController = controller;
        ControllerChanged?.Invoke();
    }
    private ScanImage _frozen;
    private Windows.Media.Capture.MediaCapture _capture;
    private Windows.Media.Playback.MediaPlayer _player;
    private Windows.Media.Core.MediaSource _media;
    private Windows.Media.Capture.Frames.MediaFrameSource _cameraSource;
    private Pane ActivePane => _panes.FirstOrDefault(pane => pane.Index == _selected);

    private readonly record struct ThumbView(Button Button, FrameItem Item);
    private sealed record CorrectionSession(FrameItem Item, bool Temporary);

    private void SetGallery(bool open)
    {
        _galleryOpen = open;
        _galleryGrid.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        _galleryButton.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        RefreshThumbnails();
    }

    private void AppendThumbnail(FrameItem item)
    {
        var image = new Image { Source = item.Thumbnail, Stretch = Stretch.UniformToFill, Width = 84, Height = 58 };
        var label = new TextBlock { Text = item.Name, Foreground = TextBrush, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };
        var button = new Button
        {
            Content = new StackPanel { Spacing = 3, Children = { image, label } },
            MinHeight = 82, MinWidth = 94, Padding = new Thickness(4),
            Background = Brush(255, 255, 255, 13), BorderBrush = BorderBrush, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9)
        };
        AutomationProperties.SetName(button, item.Name);
        button.Click += (_, _) => Change(() => ChooseItem(item));
        _photoList.Children.Add(button);
        _thumbs.Add(new(button, item));
        RefreshThumbnails();
        SetGallery(_galleryOpen);
    }

    private void RefreshThumbnails()
    {
        if (_galleryButton is null) return;
        _galleryCount.Text = _gallery.Count.ToString();
        _galleryButton.Content = $"图库 ({_gallery.Count})";
        foreach (var thumbnail in _thumbs)
        {
            bool selected = _panes.Take(_count).Any(pane => ReferenceEquals(pane.Item, thumbnail.Item));
            thumbnail.Button.BorderBrush = selected ? Brush(89, 174, 255) : BorderBrush;
        }
    }

    private void AppendThumbnailRefresh(FrameItem item)
    {
        var thumbnail = _thumbs.FirstOrDefault(entry => ReferenceEquals(entry.Item, item));
        if (thumbnail.Button is null)
        {
            AppendThumbnail(item);
            return;
        }
        if (thumbnail.Button.Content is StackPanel panel)
        {
            var image = panel.Children.OfType<Image>().FirstOrDefault();
            if (image is not null) image.Source = item.Thumbnail;
        }
    }
}

