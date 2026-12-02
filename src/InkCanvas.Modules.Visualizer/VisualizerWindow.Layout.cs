using InkCanvas.Controls.Controls;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Devices.Enumeration;
using Windows.Media.Capture;

namespace InkCanvas.Modules.Visualizer;

internal sealed partial class VisualizerWindow
{
    private void BuildLayout()
    {
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        brand.Children.Add(new FontIcon { Glyph = Glyphs.Camera, FontFamily = IconFontStyle.Font, Foreground = TextBrush, FontSize = 18 });
        brand.Children.Add(new TextBlock { Text = "视频展台", Foreground = TextBrush, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var back = MakeTextButton("返回白板", ReturnToBoard);
        brand.Children.Add(back);
        Grid.SetColumn(brand, 0);
        headerGrid.Children.Add(brand);

        _cameraArea = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(15, 0, 0, 0) };
        _cameras = new ComboBox { MinWidth = 140, MaxWidth = 245, MinHeight = 42, PlaceholderText = "选择摄像头", DisplayMemberPath = nameof(DeviceInformation.Name) };
        AutomationProperties.SetName(_cameras, "摄像头");
        _cameras.SelectionChanged += (_, _) =>
        {
            if (!_busy && _cameras.SelectedItem is DeviceInformation selected && _capture is null)
                _ = RunAsync(() => StartCameraAsync(selected));
        };
        _cameraButton = MakeTextButton(Glyphs.Settings, "设备与画质", () =>
        {
            if (_capture is not null) _ = OpenCameraSettingsAsync();
            else if (_cameras.SelectedItem is DeviceInformation selected) _ = RunAsync(() => StartCameraAsync(selected));
            else Toast("未检测到可用摄像头");
            return Task.CompletedTask;
        });
        _cameraArea.Children.Add(_cameras);
        _cameraArea.Children.Add(_cameraButton);
        Grid.SetColumn(_cameraArea, 1);
        headerGrid.Children.Add(_cameraArea);
        var spacer = new Grid();
        Grid.SetColumn(spacer, 2);
        headerGrid.Children.Add(spacer);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        _fullscreenButton = MakeTextButton("全屏", ToggleFullscreen);
        actions.Children.Add(_fullscreenButton);
        Grid.SetColumn(actions, 3);
        headerGrid.Children.Add(actions);
        var header = Capsule(headerGrid, new Thickness(10, 3, 10, 3), 13);
        header.Margin = new Thickness(12, 5, 12, 5);
        _topBar = header;
        Grid.SetRow(header, 0);
        _root.Children.Add(header);

        var surface = new Grid { Background = Brush(18, 18, 18) };
        Grid.SetRow(surface, 1);
        _root.Children.Add(surface);
        _stage.Clip = _stageClip;
        surface.Children.Add(_stage);
        _stage.SizeChanged += (_, args) =>
        {
            _stageClip.Rect = new(0, 0, args.NewSize.Width, args.NewSize.Height);
            RefreshPanes();
            RefreshCorrectionCorners();
        };

        var empty = new StackPanel { Spacing = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        empty.Children.Add(new FontIcon { Glyph = Glyphs.Camera, FontFamily = IconFontStyle.Font, FontSize = 42, Foreground = DimBrush, HorizontalAlignment = HorizontalAlignment.Center });
        empty.Children.Add(new TextBlock { Text = "把实物或作业放到镜头下", FontSize = 19, Foreground = TextBrush, HorizontalAlignment = HorizontalAlignment.Center });
        empty.Children.Add(MakeTextButton("开启摄像头预览", () =>
        {
            if (_cameras.SelectedItem is DeviceInformation selected) _ = RunAsync(() => StartCameraAsync(selected));
            else Toast("未检测到摄像头，可从图库导入图片");
        }));
        empty.Children.Add(MakeTextButton("打开本地图片", () => _ = RunAsync(OpenImagesAsync)));
        var emptyCard = Capsule(empty, new Thickness(25), 18);
        emptyCard.HorizontalAlignment = HorizontalAlignment.Center;
        emptyCard.VerticalAlignment = VerticalAlignment.Center;
        _emptyState = emptyCard;
        surface.Children.Add(emptyCard);
        _stage.SizeChanged += (_, _) => emptyCard.Visibility = Active?.Size.X > 0 ? Visibility.Collapsed : Visibility.Visible;

        _galleryGrid = new Grid { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Stretch, Width = 112, Margin = new Thickness(0, 12, 12, 86), Visibility = Visibility.Collapsed };
        _galleryGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _galleryGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _galleryGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var galleryTitle = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        galleryTitle.Children.Add(new TextBlock { Text = "图库", Foreground = TextBrush, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        _galleryCount = new TextBlock { Foreground = DimBrush, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        galleryTitle.Children.Add(_galleryCount);
        _galleryHideButton = MakeIconButton(Glyphs.ChevronRight, "收起图库", () => SetGallery(false));
        galleryTitle.Children.Add(_galleryHideButton);
        var galleryHeader = Capsule(galleryTitle, new Thickness(5), 10);
        Grid.SetRow(galleryHeader, 0);
        _galleryGrid.Children.Add(galleryHeader);
        _galleryScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _photoList = new StackPanel { Spacing = 8, Padding = new Thickness(6) };
        _galleryScroll.Content = _photoList;
        var galleryBody = Capsule(_galleryScroll, new Thickness(2), 12);
        galleryBody.Margin = new Thickness(0, 6, 0, 6);
        Grid.SetRow(galleryBody, 1);
        _galleryGrid.Children.Add(galleryBody);
        var galleryActions = new StackPanel { Spacing = 6 };
        galleryActions.Children.Add(MakeTextButton("+ 导入图片", () => _ = RunAsync(OpenImagesAsync)));
        _clearGalleryButton = MakeTextButton("清空本节图库", () => Change(ClearGallery));
        galleryActions.Children.Add(_clearGalleryButton);
        Grid.SetRow(galleryActions, 2);
        _galleryGrid.Children.Add(galleryActions);
        surface.Children.Add(_galleryGrid);

        _galleryButton = MakeTextButton("图库 (0)", () => SetGallery(!_galleryOpen));
        _galleryButton.HorizontalAlignment = HorizontalAlignment.Right;
        _galleryButton.VerticalAlignment = VerticalAlignment.Top;
        _galleryButton.Margin = new Thickness(0, 14, 12, 0);
        surface.Children.Add(_galleryButton);

        _bottomBar = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Spacing = 4, Margin = new Thickness(12) };
        _bottomTools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
        var toolbar = Capsule(_bottomTools, new Thickness(2, 0, 2, 0), 13);
        toolbar.PointerPressed += ToolbarPressed;
        toolbar.PointerMoved += ToolbarMoved;
        toolbar.PointerReleased += ToolbarReleased;
        _floating = toolbar;
        _bottomBar.Children.Add(toolbar);
        surface.Children.Add(_bottomBar);
        _miniButton = MakeTextButton("展开工具栏", ToggleMini);
        _miniButton.HorizontalAlignment = HorizontalAlignment.Center;
        _miniButton.VerticalAlignment = VerticalAlignment.Bottom;
        _miniButton.Margin = new Thickness(12);
        _miniButton.Visibility = Visibility.Collapsed;
        surface.Children.Add(_miniButton);
        var correctionActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children =
        {
            MakeTextButton("取消矫正", CancelCorrection),
            MakeTextButton((UIElement)null, "确认矫正", ApplyCorrectionAsync)
        } };
        _correctionBar = Capsule(correctionActions, new Thickness(8), 14);
        _correctionBar.HorizontalAlignment = HorizontalAlignment.Center;
        _correctionBar.VerticalAlignment = VerticalAlignment.Bottom;
        _correctionBar.Margin = new Thickness(12);
        _correctionBar.Visibility = Visibility.Collapsed;
        surface.Children.Add(_correctionBar);

        var toastRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        toastRow.Children.Add(new FontIcon { Glyph = Glyphs.Info, FontFamily = IconFontStyle.Font, Foreground = TextBrush, FontSize = 16 });
        toastRow.Children.Add(_toastText = new TextBlock { Foreground = TextBrush, VerticalAlignment = VerticalAlignment.Center });
        _toast = Capsule(toastRow, new Thickness(14, 9, 14, 9), 11);
        _toast.HorizontalAlignment = HorizontalAlignment.Center;
        _toast.VerticalAlignment = VerticalAlignment.Top;
        _toast.Margin = new Thickness(0, 10, 0, 0);
        _toast.Visibility = Visibility.Collapsed;
        surface.Children.Add(_toast);

        _freezeBadge = new TextBlock { Text = "已定格 · 点击恢复实时", Foreground = TextBrush };
        _freezeIndicator = Capsule(_freezeBadge, new Thickness(12, 7, 12, 7), 11);
        _freezeIndicator.HorizontalAlignment = HorizontalAlignment.Center;
        _freezeIndicator.VerticalAlignment = VerticalAlignment.Top;
        _freezeIndicator.Margin = new Thickness(0, 52, 0, 0);
        _freezeIndicator.Visibility = Visibility.Collapsed;
        _freezeIndicator.Tapped += (_, _) => _ = RunAsync(ToggleFreezeAsync);
        surface.Children.Add(_freezeIndicator);

        surface.PointerMoved += (_, args) =>
        {
            if (!_fullscreen) return;
            if (args.GetCurrentPoint(surface).Position.Y < 72)
            {
                _topBar.Visibility = Visibility.Visible;
                _cameraArea.Visibility = Visibility.Visible;
                _fullscreenButton.Visibility = Visibility.Visible;
                RestartFullscreenTimer();
            }
        };
        BuildToolbar();
        _preview = new MediaPlayerElement { AreTransportControlsEnabled = false, Stretch = Stretch.Uniform };
        _moreMenu = BuildMoreMenu();
        _lookMenu = BuildLookMenu();
        BuildCorners();
        BuildCornersInStage();
        _fullscreenTimer = DispatcherQueue.CreateTimer();
        _fullscreenTimer.Interval = TimeSpan.FromSeconds(3);
        _fullscreenTimer.IsRepeating = false;
        _fullscreenTimer.Tick += (_, _) =>
        {
            if (_fullscreen)
            {
                _cameraArea.Visibility = Visibility.Collapsed;
                _fullscreenButton.Visibility = Visibility.Collapsed;
                _topBar.Visibility = Visibility.Collapsed;
            }
        };
        UpdateAdaptive();
        _root.SizeChanged += (_, _) => UpdateAdaptive();
        _root.LayoutUpdated += (_, _) => UpdateToolbarAvoidance();
        WireShortcuts();
    }

    private void BuildToolbar()
    {
        _freezeButton = ToolButton("定格", Glyphs.Pause, ToggleFreezeAsync, true);
        _captureButton = ToolButton("拍照", Glyphs.Camera, CaptureAsync, true);
        _rotateButton = ToolButton("旋转", Glyphs.GestureRotate, () => Change(() => Rotate(Active, 1)));
        _compareButton = ToolButton("对比", Glyphs.Pages, () => { Change(CycleComparison); return Task.CompletedTask; });
        _zoomOutButton = ToolButton("缩小", Glyphs.ZoomOut, () => Change(() => ActivePane?.Zoom(.8f)));
        _zoomText = new TextBlock { Text = "100%", Foreground = TextBrush, VerticalAlignment = VerticalAlignment.Center, MinWidth = 42, TextAlignment = TextAlignment.Center };
        _zoomInButton = ToolButton("放大", Glyphs.ZoomIn, () => Change(() => ActivePane?.Zoom(1.25f)));
        _resetZoomButton = ToolButton("复位", Glyphs.FitPage, () => Change(() => ActivePane?.Fit(reset: true)));
        _mirrorButton = ToolButton("镜像", Glyphs.Hand, () => Change(() => Flip(Active, false)));
        _modeButton = ToolButton("模式", Glyphs.Settings, () => _lookMenu.ShowAt(_modeButton));
        _correctionButton = ToolButton("矫正", Glyphs.FitPage, StartCorrection);
        _insertButton = ToolButton("插入白板", Glyphs.Board, InsertAsync, true);
        _moreButton = ToolButton("更多", Glyphs.Tools, ShowMore);
        foreach (var button in new UIElement[] { _freezeButton, _captureButton, _rotateButton, _compareButton,
            _zoomOutButton, _zoomText, _zoomInButton, _resetZoomButton, _mirrorButton, _modeButton,
            _correctionButton, _insertButton, _moreButton }) _bottomTools.Children.Add(button);
    }

    private TouchIconButton ToolButton(string label, string glyph, Func<Task> action, bool primary = false)
    {
        var button = MakeIconButton(glyph, label, () => _ = RunAsync(action));
        button.Tag = label;
        if (primary) button.Background = Brush(46, 103, 172, 255);
        return button;
    }

    private TouchIconButton ToolButton(string label, string glyph, Action action, bool primary = false) =>
        ToolButton(label, glyph, () => { action(); return Task.CompletedTask; }, primary);

    private TouchIconButton MakeIconButton(string glyph, string label, Action action)
    {
        var button = new TouchIconButton
        {
            Glyph = glyph, Label = label, Width = 40, Height = 40, MinWidth = 40, MinHeight = 40,
            IconSize = 18, Padding = new Thickness(6),
            ShowLabel = false, Foreground = TextBrush, ContentForeground = TextBrush,
            Background = Brush(255, 255, 255, 11), BorderBrush = BorderBrush, BorderThickness = new Thickness(1)
        };
        AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
        button.Click += (_, _) => action();
        return button;
    }

    private Button MakeTextButton(string label, Action action) => MakeTextButton((UIElement)null, label, action);
    private Button MakeTextButton(string glyph, string label, Action action) =>
        MakeTextButton(glyph, label, () => { action(); return Task.CompletedTask; });
    private Button MakeTextButton(string glyph, string label, Func<Task> action) =>
        MakeTextButton((UIElement)null, label, action, glyph);

    private Button MakeTextButton(UIElement content, string label, Action action) =>
        MakeTextButton(content, label, () => { action(); return Task.CompletedTask; });

    private Button MakeTextButton(UIElement content, string label, Func<Task> action, string glyph = null)
    {
        var button = new Button
        {
            Content = content ?? (glyph is null ? (UIElement)new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }
                : new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children =
                {
                    new FontIcon { Glyph = glyph, FontFamily = IconFontStyle.Font, FontSize = 15 },
                    new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }
                } }),
            MinHeight = 42, MinWidth = 44, Padding = new Thickness(10, 6, 10, 6),
            Foreground = TextBrush, Background = Brush(255, 255, 255, 10), BorderBrush = BorderBrush,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9)
        };
        AutomationProperties.SetName(button, label);
        button.Click += async (_, _) => await action();
        return button;
    }

    private static Border Capsule(UIElement child, Thickness padding, double radius) =>
        new() { Child = child, Padding = padding, CornerRadius = new CornerRadius(radius),
            Background = Brush(29, 31, 36, 224), BorderBrush = Brush(255, 255, 255, 30), BorderThickness = new Thickness(1) };

    private static SolidColorBrush Brush(byte red, byte green, byte blue, byte alpha = 255) =>
        new(Windows.UI.Color.FromArgb(alpha, red, green, blue));

    private void UpdateToolbarAvoidance()
    {
        if (_bottomBar is null || _root.ActualHeight <= 0) return;
        var toolbar = _host.ToolbarScreenBounds;
        if (toolbar.IsEmpty)
        {
            if (_bottomBar.Margin.Bottom != 12) _bottomBar.Margin = new Thickness(12, 0, 12, 12);
            return;
        }

        var position = AppWindow.Position;
        double scale = _root.XamlRoot?.RasterizationScale ?? 1;
        double contentTop = position.Y + (_chromeFrame?.Header.ActualHeight ?? 0) * scale;
        double top = (toolbar.Top - contentTop) / scale;
        double bottom = (toolbar.Bottom - contentTop) / scale;
        double left = (toolbar.Left - position.X) / scale;
        double right = (toolbar.Right - position.X) / scale;
        bool overlapsWidth = left < _root.ActualWidth && right > 0;
        bool overlapsToolbar = overlapsWidth && bottom > _root.ActualHeight - _bottomBar.ActualHeight - 24
            && top < _root.ActualHeight;
        double margin = overlapsToolbar ? Math.Max(12, _root.ActualHeight - top + 12) : 12;
        if (Math.Abs(_bottomBar.Margin.Bottom - margin) > 1)
            _bottomBar.Margin = new Thickness(12, 0, 12, margin);
    }
}

