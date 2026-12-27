using System.Numerics;
using InkCanvas.App.Services;
using InkCanvas.Controls.Controls;
using InkCanvas.Controls.Theming;
using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Ink;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;
using System.Runtime.InteropServices.WindowsRuntime;

namespace InkCanvas.App.Views;

public sealed partial class BoardWindow
{
    private InkTool _toolBeforeMorePan = InkTool.Pen;

    private Flyout BuildMoreFlyout()
    {
        if (_isSideBoard) return BuildSideBoardFlyout();

        var flyout = new Flyout { Placement = FlyoutPlacementMode.Top };
        var commands = _shell?.ExtensionCommands ?? Array.Empty<ExtensionCommand>();
        var dark = PopupBrushes.IsDark(_boardTheme);
        var tileBackground = new SolidColorBrush(dark ? Color.FromArgb(255, 48, 48, 48) : Color.FromArgb(255, 245, 246, 248));
        var tileBorder = PopupBrushes.ToolPanelBorder(_boardTheme);
        var activeBackground = new SolidColorBrush(dark ? Color.FromArgb(255, 29, 60, 91) : Color.FromArgb(255, 224, 240, 255));
        var activeBorder = new SolidColorBrush(dark ? Color.FromArgb(255, 123, 190, 251) : Color.FromArgb(255, 0, 102, 191));
        var headingBrush = new SolidColorBrush(dark ? Color.FromArgb(255, 187, 187, 187) : Color.FromArgb(255, 92, 97, 105));
        var dangerBackground = new SolidColorBrush(dark ? Color.FromArgb(255, 81, 39, 42) : Color.FromArgb(255, 253, 232, 232));
        var dangerForeground = new SolidColorBrush(dark ? Color.FromArgb(255, 255, 176, 178) : Color.FromArgb(255, 163, 25, 32));
        var content = new StackPanel { Spacing = 12, Padding = new Thickness(16, 6, 16, 10) };

        var tools = Section(Loc.T("board.more.quickTools"), 4);
        Add(tools, Tile(Glyphs.TimerWpf, Loc.T("board.more.timer"), () => Run(() => _shell?.OpenTimer())));
        Add(tools, Tile(Glyphs.Rand, Loc.T("board.more.lottery"), () =>
        {
            var menu = new MenuFlyout { Placement = FlyoutPlacementMode.Top };
            AddMenuItem(menu, Loc.T("board.more.lotteryOne"), () => Run(() => _shell?.OpenLotteryQuick()));
            AddMenuItem(menu, Loc.T("board.more.lotteryMany"), () => Run(() => _shell?.OpenLottery()));
            ShowBoardFlyout(menu, _moreCell.Button);
        }));
        Add(tools, Tile(Glyphs.Camera, Loc.T("board.more.screenshot"), async () =>
        {
            HideBoardFlyout(flyout);
            if (_shell is not null) await _shell.ScreenshotAsync();
        }));
        Add(tools, Tile(Glyphs.InsertMedia, Loc.T("board.more.insertImage"), async () => { HideBoardFlyout(flyout); await InsertImageAsync(); }));
        foreach (var command in commands.Where(command => command.Placement == CommandPlacement.QuickTool))
            Add(tools, Tile(ExtensionCommandIcons.For(command), command.Title, () => Launch(command)));
        Add(tools, Tile(Glyphs.Replay, Loc.T("board.more.replay"), () => Run(() => _shell?.OpenReplay())));

        var insertCommands = commands.Where(command => command.Placement == CommandPlacement.Insert).ToArray();
        if (insertCommands.Length > 0)
        {
            var insert = Section(Loc.T("controls.insert.title"), 2);
            foreach (var command in insertCommands)
                Add(insert, Card(ExtensionCommandIcons.For(command), command.Title, () => Launch(command)));
        }

        var canvas = Section(Loc.T("board.more.canvasAndView"), 4);
        Add(canvas, Tile("\uE692", Loc.T("board.more.fullscreen"), () => SetFullscreen(!_isFullscreen), () => _isFullscreen));
        if (_shell is ShellController shell)
            Add(canvas, Tile("\uE990", Loc.T("board.more.sideBoard"), shell.ToggleSideBoard, () => shell.IsSideBoardVisible));
        Add(canvas, Tile(Glyphs.Hand, Loc.T("board.more.oneFingerPan"), ToggleMorePan, () => CurrentController.Tool == InkTool.Pan));
        foreach (var command in commands.Where(command => command.Placement == CommandPlacement.CanvasView))
        {
            var button = Tile(ExtensionCommandIcons.For(command), command.Title, () => Launch(command));
            Add(canvas, button);
        }
        Add(canvas, Tile("\uEB20", Loc.T("board.more.minimap"), ToggleMinimap, () => _minimap?.Visibility == Visibility.Visible));
        Add(canvas, Tile(GlyphCanvas, Loc.T("board.more.canvasPaper"), () => ShowBoardFlyout(BuildCanvasFlyout(), _moreCell.Button)));
        Add(canvas, Tile(Glyphs.Pages, Loc.T("board.more.pageManagement"), () => Run(() => SetPagePaneOpen(true))));
        Add(canvas, Tile(Glyphs.Restart, Loc.T("board.more.resetCanvas"), () => Run(() =>
        {
            CurrentController.ViewTransform = Matrix3x2.Identity;
            CurrentController.Document.Touch();
        })));

        var extensions = Section(Loc.T("board.more.subjectsAndExtensions"), 2);
        Add(extensions, Card(Glyphs.Video, Loc.T("board.more.visualizer"), OpenVisualizer, "EasiCamera"));
        Add(extensions, Card(Glyphs.Calculator, "Desmos", () => Run(() =>
        {
            _shell?.ToggleBoard();
            Platform.System.SoftwareLauncher.LaunchDesmos();
        }), "Desmos"));

        var secondary = new List<ExtensionCommand>();
        foreach (var command in commands)
        {
            if (command.PluginId == "inkcanvas.visualizer" && command.CommandId == "open") continue;
            switch (command.Placement)
            {
                case CommandPlacement.Secondary:
                    secondary.Add(command);
                    break;
                case CommandPlacement.Extension:
                    Add(extensions, Card(ExtensionCommandIcons.For(command), command.Title, () => Launch(command)));
                    break;
            }
        }
        if (secondary.Count > 0)
            Add(extensions, Card(Glyphs.Tools, Loc.T("board.more.extensionOptions"), () =>
            {
                var menu = new MenuFlyout { Placement = FlyoutPlacementMode.Top };
                foreach (var command in secondary)
                    AddMenuItem(menu, command.Title, () => Launch(command));
                ShowBoardFlyout(menu, _moreCell.Button);
            }));

        var footer = new Grid { Margin = new Thickness(16, 0, 16, 12), ColumnSpacing = 8 };
        footer.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var files = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        files.Children.Add(FooterButton(Glyphs.SaveStrokes, Loc.T("board.more.save"), Loc.T("board.more.saveTooltip"), async () => { HideBoardFlyout(flyout); await SavePageAsync(); }));
        files.Children.Add(FooterButton(Glyphs.OpenStrokes, Loc.T("board.more.open"), Loc.T("board.more.openTooltip"), async () => { HideBoardFlyout(flyout); await OpenFileAsync(); }));
        files.Children.Add(FooterButton(Glyphs.Pages, Loc.T("board.more.file"), Loc.T("board.more.fileTooltip"), () =>
            ShowBoardFlyout(BuildFileFlyout(Find("inkcanvas.pdf", "import")), _moreCell.Button)));
        footer.Children.Add(files);
        var system = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        system.Children.Add(FooterButton(Glyphs.Settings, Loc.T("board.more.settings"), Loc.T("board.more.settings"), () => Run(() => _shell?.OpenSettings())));
        if (_services.Settings.Appearance.IsShowExitButton)
        {
            var exit = FooterButton(Glyphs.ExitWpf, Loc.T("board.more.exit"), Loc.T("board.more.exit"), () => Run(() => _shell?.Exit()));
            exit.ContentForeground = null;
            exit.Foreground = _barFg;
            exit.ApplyHoverResources(dangerForeground);
            exit.Resources["ButtonBackgroundPointerOver"] = dangerBackground;
            exit.Resources["ButtonBackgroundPressed"] = dangerBackground;
            system.Children.Add(exit);
        }
        Grid.SetColumn(system, 2);
        footer.Children.Add(system);

        flyout.Content = new Border
        {
            Width = 390,
            Background = _barBg,
            BorderBrush = tileBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = new StackPanel
            {
                Children =
                {
                    new PopupHeader(Loc.T("board.more.title"), _boardTheme) { Padding = new Thickness(16, 2, 8, 2) },
                    new ScrollViewer { Content = content, MaxHeight = 480, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollMode = ScrollMode.Auto },
                    footer,
                },
            },
        };
        return flyout;

        ExtensionCommand Find(string id, string action = "open") =>
            commands.FirstOrDefault(command => command.PluginId == id && command.CommandId == action);

        void Run(Action action)
        {
            HideBoardFlyout(flyout);
            action();
        }

        async void Launch(ExtensionCommand command)
        {
            HideBoardFlyout(flyout);
            if (_shell is not null) await _shell.ExecuteExtensionCommandAsync(command);
        }

        async void OpenVisualizer()
        {
            if (Find("inkcanvas.visualizer") is { } visualizer) { Launch(visualizer); return; }
            Run(() => _shell?.ToggleBoard());
            await Task.Delay(120);
            if (!Platform.System.SoftwareLauncher.LaunchEasiCamera("希沃视频展台"))
                await ShowMessageAsync(Loc.T("board.more.visualizerMissing"));
        }

        Grid Section(string title, int columns)
        {
            var grid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
            for (int i = 0; i < columns; i++)
                grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            var heading = new TextBlock { Text = title, Foreground = headingBrush, FontSize = 12 };
            content.Children.Add(new StackPanel { Spacing = 6, Children = { heading, grid } });
            return grid;
        }

        TouchIconButton Tile(string glyph, string label, Action action, Func<bool> isActive = null)
        {
            var button = new TouchIconButton
            {
                Glyph = glyph, Label = label, IconSize = 21, LabelFontSize = 12,
                LabelMargin = new Thickness(0, 3, 0, 0), LabelMaxWidth = 78,
                MinWidth = 76, Height = 64, HorizontalAlignment = HorizontalAlignment.Stretch,
                SelectionCornerRadius = 8, ContentForeground = _barFg,
            };
            Style(button, label, action, tileBackground);
            if (isActive is not null)
            {
                void Refresh()
                {
                    bool active = isActive();
                    button.IsSelected = active;
                    button.Background = active ? activeBackground : tileBackground;
                    button.BorderBrush = active ? activeBorder : tileBorder;
                }
                Refresh();
                button.Loaded += (_, _) => Refresh();
                button.Click += (_, _) => Refresh();
            }
            return button;
        }

        Button Card(string glyph, string label, Action action, string brand = null)
        {
            var glyphIcon = new FontIcon { Glyph = glyph, FontFamily = IconFont, FontSize = 18, Foreground = _barFg,
                VerticalAlignment = VerticalAlignment.Center };
            UIElement icon = glyphIcon;
            if (brand is not null)
            {
                glyphIcon.Foreground = new SolidColorBrush(Microsoft.UI.Colors.Black);
                var image = new Image { Width = 21, Height = 21 };
                image.ImageOpened += (_, _) => glyphIcon.Visibility = Visibility.Collapsed;
                var holder = new Border
                {
                    Width = 30, Height = 30, CornerRadius = new CornerRadius(6),
                    Background = new SolidColorBrush(Microsoft.UI.Colors.White),
                    Child = new Grid { Children = { glyphIcon, image } },
                };
                holder.Loaded += async (_, _) =>
                {
                    try
                    {
                        var asset = Path.Combine(AppContext.BaseDirectory, "Assets", "Board", brand + ".png");
                        using var stream = File.OpenRead(asset);
                        using var source = stream.AsRandomAccessStream();
                        var bitmap = new BitmapImage { DecodePixelWidth = 48 };
                        await bitmap.SetSourceAsync(source);
                        image.Source = bitmap;
                        if (bitmap.PixelWidth > 0) glyphIcon.Visibility = Visibility.Collapsed;
                    }
                    catch (IOException) { }
                    catch (System.Runtime.InteropServices.COMException) { }
                };
                icon = holder;
            }
            var row = new Grid { Margin = new Thickness(10, 0, 10, 0), ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            var caption = new TextBlock { Text = label, FontSize = 13, Foreground = _barFg,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(caption, 1);
            row.Children.Add(icon);
            row.Children.Add(caption);
            var button = new Button { Content = row, Height = 46, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch };
            Style(button, label, action, tileBackground);
            return button;
        }

        TouchIconButton FooterButton(string glyph, string caption, string label, Action action)
        {
            var button = new TouchIconButton { Glyph = glyph, Label = caption, IconSize = 15, Width = 56, Height = 44,
                ContentForeground = _barFg };
            Style(button, label, action, new SolidColorBrush(Microsoft.UI.Colors.Transparent));
            button.BorderThickness = new Thickness(0);
            return button;
        }

        void Style(Button button, string label, Action action, Brush background)
        {
            button.Padding = new Thickness(0);
            button.CornerRadius = new CornerRadius(8);
            button.Background = background;
            button.BorderBrush = tileBorder;
            button.BorderThickness = new Thickness(1);
            button.Resources["ButtonBackgroundPointerOver"] = _hoverBg;
            button.Resources["ButtonBackgroundPressed"] = _pressedBg;
            AutomationProperties.SetName(button, label);
            ToolTipService.SetToolTip(button, label);
            button.Click += (_, _) => action();
        }
    }

    private void ToggleMorePan()
    {
        if (CurrentController.Tool == InkTool.Pan) SetTool(_toolBeforeMorePan);
        else
        {
            _toolBeforeMorePan = CurrentController.Tool;
            SetTool(InkTool.Pan);
        }
    }

    private static void Add(Grid grid, FrameworkElement item)
    {
        int index = grid.Children.Count;
        int row = index / grid.ColumnDefinitions.Count;
        if (row == grid.RowDefinitions.Count) grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        Grid.SetColumn(item, index % grid.ColumnDefinitions.Count);
        Grid.SetRow(item, row);
        grid.Children.Add(item);
    }

    private static void AddMenuItem(MenuFlyout menu, string title, Action action)
    {
        var item = new MenuFlyoutItem { Text = title };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }
}
