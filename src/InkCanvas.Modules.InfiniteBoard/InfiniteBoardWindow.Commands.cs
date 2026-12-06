using System.Numerics;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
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
        commands.PrimaryCommands.Add(Menu(Loc.T("modules.infinite.command.file"), Glyphs.OpenStrokes,
            (Loc.T("modules.infinite.command.new"), () => _ = SwitchAsync(open: false)), (Loc.T("modules.infinite.command.open"), () => _ = SwitchAsync(open: true)),
            (Loc.T("modules.infinite.command.save"), () => _ = SaveAsync()), (Loc.T("modules.infinite.command.saveAs"), () => _ = SaveAsync(true)),
            (Loc.T("modules.infinite.command.exportContentPng"), () => _ = ExportPngAsync()), (Loc.T("modules.infinite.command.exportViewPng"), () => _ = ExportPngAsync(viewport: true))));
        commands.PrimaryCommands.Add(Menu(Loc.T("modules.infinite.command.insert"), Glyphs.InsertMedia,
            (Loc.T("modules.infinite.command.image"), () => _ = InsertImageAsync()), (Loc.T("modules.infinite.command.textBox"), () => _ = EditTextAsync(note: false)),
            (Loc.T("modules.infinite.command.stickyNote"), () => _ = EditTextAsync(note: true)), (Loc.T("modules.infinite.command.formula"), () => _ = EditFormulaAsync())));
        AddTool(Loc.T("modules.infinite.command.pen"), Glyphs.PenWpf, InkTool.Pen);
        AddTool(Loc.T("modules.infinite.command.highlighter"), Glyphs.HighlightWpf, InkTool.Highlighter);
        AddTool(Loc.T("modules.infinite.command.eraser"), Glyphs.Eraser, InkTool.Eraser);
        AddTool(Loc.T("modules.infinite.command.select"), Glyphs.SelectWpf, InkTool.Select);
        AddTool(Loc.T("modules.infinite.command.pan"), Glyphs.Hand, InkTool.Pan);
        commands.PrimaryCommands.Add(CreateShapeCommand());
        commands.PrimaryCommands.Add(Menu(Loc.T("modules.infinite.command.paper"), Glyphs.Settings,
            (Loc.T("modules.infinite.paper.blank"), () => SetPaper(BoardBackground.White)), (Loc.T("modules.infinite.paper.dotted"), () => SetPaper(BoardBackground.Grid)),
            (Loc.T("modules.infinite.paper.lined"), () => SetPaper(BoardBackground.Lined)), (Loc.T("modules.infinite.paper.grid"), () => SetPaper(BoardBackground.Coordinate)),
            (Loc.T("modules.infinite.paper.cream"), () => SetPaper(BoardBackground.Cream)), (Loc.T("modules.infinite.paper.dark"), () => SetPaper(BoardBackground.Black))));
        commands.PrimaryCommands.Add(CreatePenCommand());
        commands.SecondaryCommands.Add(Command(Loc.T("modules.infinite.command.canvasSettings"), Glyphs.Settings, () => _ = EditCanvasSettingsAsync()));
        _undo = Command(Loc.T("modules.infinite.command.undo"), Glyphs.Undo, () => ChangeDocument(Controller.Undo));
        _redo = Command(Loc.T("modules.infinite.command.redo"), Glyphs.Redo, () => ChangeDocument(Controller.Redo));
        commands.PrimaryCommands.Add(_undo);
        commands.PrimaryCommands.Add(_redo);
        _navigationButton = new AppBarToggleButton { Label = Loc.T("modules.infinite.command.navigation"), Icon = Icon(Glyphs.FitPage) };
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
        controls.Children.Add(ViewButton(Loc.T("modules.infinite.command.zoomOut"), Glyphs.ZoomOut, () => Zoom(1 / 1.25f, Controller.ViewCenter)));
        controls.Children.Add(_zoom);
        controls.Children.Add(ViewButton(Loc.T("modules.infinite.command.zoomIn"), Glyphs.ZoomIn, () => Zoom(1.25f, Controller.ViewCenter)));
        controls.Children.Add(ViewButton(Loc.T("modules.infinite.command.fitContent"), Glyphs.FitPage, FitContent));
        controls.Children.Add(ViewButton(Loc.T("modules.infinite.command.resetView"), Glyphs.Restart, ResetView));
        controls.Children.Add(ViewButton(Loc.T("modules.infinite.command.minimap"), Glyphs.FitPage, ToggleMinimap));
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
        var button = new AppBarButton { Label = Loc.T("modules.infinite.command.shapes"), Icon = Icon(Glyphs.ShapesWpf), Flyout = flyout };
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
            if (EditableSelection is not null) flyout.Items.Add(MenuItem(Loc.T("modules.infinite.command.editObject"), () => _ = EditSelectionAsync()));
            var ordering = new MenuFlyoutSubItem { Text = Loc.T("modules.infinite.command.layer") };
            ordering.Items.Add(MenuItem(Loc.T("modules.infinite.command.bringToFront"), () => ChangeDocument(() => Controller.ArrangeSelection(LayerAction.BringToFront))));
            ordering.Items.Add(MenuItem(Loc.T("modules.infinite.command.sendToBack"), () => ChangeDocument(() => Controller.ArrangeSelection(LayerAction.SendToBack))));
            flyout.Items.Add(ordering);
            flyout.Items.Add(MenuItem(Loc.T("modules.infinite.command.deleteSelection"), () => ChangeDocument(Controller.DeleteSelection)));
            flyout.Items.Add(MenuItem(Loc.T("modules.infinite.command.artboardFromSelection"), () => _ = AddLocationAsync(artboard: true)));
            flyout.Items.Add(new MenuFlyoutSeparator());
        }
        flyout.Items.Add(MenuItem(Loc.T("modules.infinite.command.selectAll"), SelectAll));
        flyout.Items.Add(MenuItem(Loc.T("modules.infinite.command.addBookmark"), () => _ = AddLocationAsync(artboard: false)));
        flyout.Items.Add(MenuItem(Loc.T("modules.infinite.command.fitContent"), FitContent));
        flyout.Items.Add(MenuItem(Loc.T("modules.infinite.command.resetView"), ResetView));
        if (args.TryGetPosition(_surface, out var point))
            flyout.ShowAt(_surface, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = point });
        else flyout.ShowAt(_surface);
        args.Handled = true;
    }
}
