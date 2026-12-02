using System.Numerics;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Settings;
using InkCanvas.Features.Board;
using InkCanvas.Ink;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace InkCanvas.Modules.InfiniteBoard;

internal sealed partial class InfiniteBoardWindow
{
    private readonly Dictionary<InkTool, AppBarToggleButton> _toolButtons = new();
    private AppBarButton _undo, _redo;
    private AppBarToggleButton _navigationButton;
    private (int Value, int Precision) _zoomDisplay = (-1, -1);
    private bool _syncingTools;

    internal void ConfigureFrame()
    {
        WindowFrame.Attach(this, _root).UseMica();
        UpdateTitle();
    }

    private CommandBar CreateCommands()
    {
        var commands = new CommandBar
        {
            DefaultLabelPosition = CommandBarDefaultLabelPosition.Bottom,
            IsDynamicOverflowEnabled = true,
        };
        commands.PrimaryCommands.Add(Menu("文件", Glyphs.OpenStrokes,
            ("新建", () => _ = SwitchAsync(open: false)), ("打开", () => _ = SwitchAsync(open: true)),
            ("保存", () => _ = SaveAsync()), ("另存为", () => _ = SaveAsync(true)),
            ("导出内容为 PNG", () => _ = ExportPngAsync()), ("导出当前视图为 PNG", () => _ = ExportPngAsync(viewport: true))));
        commands.PrimaryCommands.Add(Menu("插入", Glyphs.InsertMedia,
            ("图片", () => _ = InsertImageAsync()), ("文本框", () => _ = EditTextAsync(note: false)),
            ("便签", () => _ = EditTextAsync(note: true)), ("公式", () => _ = EditFormulaAsync())));
        AddTool("画笔", Glyphs.PenWpf, InkTool.Pen);
        AddTool("荧光笔", Glyphs.HighlightWpf, InkTool.Highlighter);
        AddTool("橡皮", Glyphs.Eraser, InkTool.Eraser);
        AddTool("选择", Glyphs.SelectWpf, InkTool.Select);
        AddTool("平移", Glyphs.Hand, InkTool.Pan);
        commands.PrimaryCommands.Add(CreateShapeCommand());
        commands.PrimaryCommands.Add(Menu("纸张", Glyphs.Settings,
            ("白纸", () => SetPaper(BoardBackground.White)), ("点阵", () => SetPaper(BoardBackground.Grid)),
            ("横线", () => SetPaper(BoardBackground.Lined)), ("方格", () => SetPaper(BoardBackground.Coordinate)),
            ("米色", () => SetPaper(BoardBackground.Cream)), ("深色", () => SetPaper(BoardBackground.Black))));
        commands.PrimaryCommands.Add(CreatePenCommand());
        commands.SecondaryCommands.Add(Command("画布设置", Glyphs.Settings, () => _ = EditCanvasSettingsAsync()));
        _undo = Command("撤销", Glyphs.Undo, () => ChangeDocument(Controller.Undo));
        _redo = Command("重做", Glyphs.Redo, () => ChangeDocument(Controller.Redo));
        commands.PrimaryCommands.Add(_undo);
        commands.PrimaryCommands.Add(_redo);
        _navigationButton = new AppBarToggleButton { Label = "导航", Icon = Icon(Glyphs.FitPage) };
        _navigationButton.Checked += (_, _) => _navigation.IsPaneOpen = true;
        _navigationButton.Unchecked += (_, _) => _navigation.IsPaneOpen = false;
        commands.PrimaryCommands.Add(_navigationButton);
        return commands;

        void AddTool(string label, string glyph, InkTool tool)
        {
            var button = new AppBarToggleButton { Label = label, Icon = Icon(glyph) };
            void ChooseTool(object sender, RoutedEventArgs args)
            {
                if (_syncingTools) return;
                if (tool == InkTool.Pan) ToggleHand();
                else ChangeDocument(() => Controller.Tool = tool);
                UpdateTool();
            }
            button.Checked += ChooseTool;
            button.Unchecked += ChooseTool;
            _toolButtons.Add(tool, button);
            commands.PrimaryCommands.Add(button);
        }
    }

    private FrameworkElement CreateViewControls()
    {
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Padding = new(4) };
        controls.Children.Add(ViewButton("缩小", Glyphs.ZoomOut, () => Zoom(1 / 1.25f, Controller.ViewCenter)));
        controls.Children.Add(_zoom);
        controls.Children.Add(ViewButton("放大", Glyphs.ZoomIn, () => Zoom(1.25f, Controller.ViewCenter)));
        controls.Children.Add(ViewButton("适合内容", Glyphs.FitPage, FitContent));
        controls.Children.Add(ViewButton("复位视图", Glyphs.Restart, ResetView));
        controls.Children.Add(ViewButton("漫游缩略图", Glyphs.FitPage, ToggleMinimap));
        var card = new Border
        {
            Child = controls, CornerRadius = new(8), BorderThickness = new(1),
            Margin = new(0, 0, 12, 12), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
        };
        card.Background = (Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"];
        card.BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"];
        return card;
    }

    private AppBarButton CreateShapeCommand()
    {
        var flyout = new Flyout();
        InkController bound = null;
        object extension = null;
        ElementTheme theme = default;
        ControllerChanged += () =>
        {
            flyout.Hide();
            flyout.Content = null;
            bound = null;
            extension = null;
        };
        flyout.Opening += (_, _) =>
        {
            if (bound == Controller && ReferenceEquals(extension, Controller.PolygonExtension) && theme == _root.ActualTheme) return;
            bound = Controller;
            extension = bound.PolygonExtension;
            theme = _root.ActualTheme;
            var shapes = new ShapePreview(bound, theme == ElementTheme.Dark ? 2 : 1) { Width = 250 };
            shapes.Header.Visibility = Visibility.Collapsed;
            shapes.SelectionMade += (_, _) => flyout.Hide();
            flyout.Content = new ScrollViewer { Content = shapes, MaxHeight = 450 };
        };
        var button = new AppBarButton { Label = "图形", Icon = Icon(Glyphs.ShapesWpf), Flyout = flyout };
        return button;
    }

    private void AddCanvasShortcuts()
    {
        _root.KeyDown += (_, args) =>
        {
            if (args.Handled || !CanChangeCanvas
                || KeyboardShortcutScope.IsTextInput(args.OriginalSource as DependencyObject)
                || KeyboardShortcutScope.HasTextInputFocus(_root)) return;
            var chord = KeyboardShortcutScope.ReadChord(args.Key);
            var shortcuts = _host.Settings.Shortcuts;
            if (shortcuts.Matches(ShortcutAction.Undo, chord)) Controller.Undo();
            else if (shortcuts.Matches(ShortcutAction.Redo, chord)) Controller.Redo();
            else if (Controller.Tool != InkTool.Pan && shortcuts.Matches(ShortcutAction.Clear, chord)) ClearCanvas(false);
            else return;
            args.Handled = true;
        };
        AddShortcut(VirtualKey.A, VirtualKeyModifiers.Control, SelectAll, canvasOnly: true);
        AddShortcut(VirtualKey.Delete, VirtualKeyModifiers.None, () => ChangeDocument(Controller.DeleteSelection), canvasOnly: true);
        AddShortcut(VirtualKey.F2, VirtualKeyModifiers.None, () => _ = EditSelectionAsync(), canvasOnly: true);
        AddShortcut(VirtualKey.Number0, VirtualKeyModifiers.Control, ResetView, canvasOnly: true);
    }

    private void SelectAll() => ChangeDocument(() =>
    {
        Controller.Tool = InkTool.Select;
        Controller.SelectAll();
    });

    private void UpdateHistory()
    {
        _undo.IsEnabled = Controller.History.CanUndo;
        _redo.IsEnabled = Controller.History.CanRedo;
    }

    private void ChangeDocument(Action action)
    {
        if (CanChangeCanvas) action();
    }

    private void ResetView() => ChangeDocument(() => Controller.SetView(Matrix3x2.Identity));
    private void SetPaper(BoardBackground paper) => ChangeDocument(() => ChangePaper(_paper with { Background = paper }));

    private static AppBarButton Command(string label, string glyph, Action action)
    {
        var button = new AppBarButton { Label = label, Icon = Icon(glyph) };
        button.Click += (_, _) => action();
        return button;
    }

    private static TouchIconButton ViewButton(string label, string glyph, Action action)
    {
        var button = new TouchIconButton { Glyph = glyph, ShowLabel = false, MinWidth = 34, MinHeight = 36, IconSize = 17 };
        AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
        button.Click += (_, _) => action();
        return button;
    }

    private static FontIcon Icon(string glyph) => new() { Glyph = glyph, FontFamily = IconFontStyle.Font, FontSize = 18 };

    private static AppBarButton Menu(string label, string glyph, params (string Name, Action Action)[] actions)
    {
        var flyout = new MenuFlyout();
        foreach (var (name, action) in actions) flyout.Items.Add(MenuItem(name, action));
        return new AppBarButton { Label = label, Icon = Icon(glyph), Flyout = flyout };
    }

    private static MenuFlyoutItem MenuItem(string text, Action action)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += (_, _) => action();
        return item;
    }

    private void ShowCanvasMenu(UIElement sender, ContextRequestedEventArgs args)
    {
        if (!CanChangeCanvas) return;
        var flyout = new MenuFlyout();
        if (Controller.HasSelection)
        {
            if (EditableSelection is not null) flyout.Items.Add(MenuItem("编辑对象", () => _ = EditSelectionAsync()));
            var ordering = new MenuFlyoutSubItem { Text = "层级" };
            ordering.Items.Add(MenuItem("置于顶层", () => ChangeDocument(() => Controller.ArrangeSelection(LayerAction.BringToFront))));
            ordering.Items.Add(MenuItem("置于底层", () => ChangeDocument(() => Controller.ArrangeSelection(LayerAction.SendToBack))));
            flyout.Items.Add(ordering);
            flyout.Items.Add(MenuItem("删除选区", () => ChangeDocument(Controller.DeleteSelection)));
            flyout.Items.Add(MenuItem("以选区新建画板区域", () => _ = AddLocationAsync(artboard: true)));
            flyout.Items.Add(new MenuFlyoutSeparator());
        }
        flyout.Items.Add(MenuItem("全选", SelectAll));
        flyout.Items.Add(MenuItem("添加视图书签", () => _ = AddLocationAsync(artboard: false)));
        flyout.Items.Add(MenuItem("适合内容", FitContent));
        flyout.Items.Add(MenuItem("复位视图", ResetView));
        if (args.TryGetPosition(_surface, out var point))
            flyout.ShowAt(_surface, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = point });
        else flyout.ShowAt(_surface);
        args.Handled = true;
    }
}
