using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.Modules.Visualizer;

internal sealed partial class VisualizerWindow
{
    private void BuildLayout()
    {
        var surface = new Grid { Background = Brush(18, 18, 18) };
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
        empty.Children.Add(new TextBlock { Text = Loc.T("modules.other.visualizer.layout.placeObject"), FontSize = 19, Foreground = TextBrush, HorizontalAlignment = HorizontalAlignment.Center });
        empty.Children.Add(MakeTextButton(Loc.T("modules.other.visualizer.layout.startPreview"), () => _ = RunAsync(StartPreferredCameraAsync)));
        empty.Children.Add(MakeTextButton(Loc.T("modules.other.visualizer.layout.openLocalImage"), () => _ = RunAsync(OpenImagesAsync)));
        var emptyCard = Capsule(empty, new Thickness(25), 18);
        emptyCard.HorizontalAlignment = HorizontalAlignment.Center;
        emptyCard.VerticalAlignment = VerticalAlignment.Center;
        _emptyState = emptyCard;
        surface.Children.Add(emptyCard);
        _stage.SizeChanged += (_, _) => emptyCard.Visibility = Active?.Size.X > 0 ? Visibility.Collapsed : Visibility.Visible;

        _galleryGrid = new Grid { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Stretch, Width = 112, Margin = new Thickness(0, 12, 12, 86), Visibility = Visibility.Collapsed };
        _galleryGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _galleryGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var galleryTitle = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        galleryTitle.Children.Add(new TextBlock { Text = Loc.T("modules.other.visualizer.layout.gallery"), Foreground = TextBrush, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        _galleryCount = new TextBlock { Foreground = DimBrush, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        galleryTitle.Children.Add(_galleryCount);
        galleryTitle.Children.Add(MakeIconButton(Glyphs.ChevronRight, Loc.T("modules.other.visualizer.layout.collapseGallery"), () => SetGallery(false)));
        var galleryHeader = Capsule(galleryTitle, new Thickness(5), 10);
        Grid.SetRow(galleryHeader, 0);
        _galleryGrid.Children.Add(galleryHeader);
        var galleryScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _photoList = new StackPanel { Spacing = 8, Padding = new Thickness(6) };
        galleryScroll.Content = _photoList;
        var galleryBody = Capsule(galleryScroll, new Thickness(2), 12);
        galleryBody.Margin = new Thickness(0, 6, 0, 6);
        Grid.SetRow(galleryBody, 1);
        _galleryGrid.Children.Add(galleryBody);
        surface.Children.Add(_galleryGrid);

        var toastRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        toastRow.Children.Add(new FontIcon { Glyph = Glyphs.Info, FontFamily = IconFontStyle.Font, Foreground = TextBrush, FontSize = 16 });
        toastRow.Children.Add(_toastText = new TextBlock { Foreground = TextBrush, VerticalAlignment = VerticalAlignment.Center });
        _toast = Capsule(toastRow, new Thickness(14, 9, 14, 9), 11);
        _toast.HorizontalAlignment = HorizontalAlignment.Center;
        _toast.VerticalAlignment = VerticalAlignment.Top;
        _toast.Margin = new Thickness(0, 10, 0, 0);
        _toast.Visibility = Visibility.Collapsed;
        surface.Children.Add(_toast);

        var freezeBadge = new TextBlock { Text = Loc.T("modules.other.visualizer.layout.frozenHint"), Foreground = TextBrush };
        _freezeIndicator = Capsule(freezeBadge, new Thickness(12, 7, 12, 7), 11);
        _freezeIndicator.HorizontalAlignment = HorizontalAlignment.Center;
        _freezeIndicator.VerticalAlignment = VerticalAlignment.Top;
        _freezeIndicator.Margin = new Thickness(0, 52, 0, 0);
        _freezeIndicator.Visibility = Visibility.Collapsed;
        _freezeIndicator.Tapped += (_, _) => _ = RunAsync(ToggleFreezeAsync);
        surface.Children.Add(_freezeIndicator);

        _preview = new MediaPlayerElement { AreTransportControlsEnabled = false, Stretch = Stretch.Uniform };
        BuildCorners();
        BuildCornersInStage();
        WireShortcuts();
    }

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
    private Button MakeTextButton(UIElement content, string label, Action action) =>
        MakeTextButton(content, label, () => { action(); return Task.CompletedTask; });

    private Button MakeTextButton(UIElement content, string label, Func<Task> action)
    {
        var button = new Button
        {
            Content = content ?? new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center },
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

}

