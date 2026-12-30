using System.Numerics;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Shapes;
using InkCanvas.Controls.Theming;
using InkCanvas.Ink;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace InkCanvas.Controls.Controls;

/// <summary>Shared compact selection actions for the desktop and board.</summary>
public sealed partial class SelectionToolbar : UserControl
{
    private readonly Func<InkController> _controller;
    private readonly StackPanel _primary = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal };
    private readonly Border _secondary = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TouchIconButton _fold, _clone, _style, _geometry;
    private string _section;
    private bool _collapsed;
    private int _theme = 1;
    private string _imageSelection;
    private Action _refreshProperties;
    private Action _refreshLayers;
    private Action _refreshAdvanced;

    public SelectionToolbar(Func<InkController> controller, Action export, Action sendToBoard, string sendLabel, Action ungroup = null)
    {
        _controller = controller;
        _fold = Button(Loc.T("controls.selectionToolbar.collapse"),"\uF2AB", ToggleCollapsed);
        _clone = Button(Loc.T("controls.selectionToolbar.clone"),"\uF32C", () => { Controller.CloneMode = !Controller.CloneMode; Refresh(); });
        _style = Button(Loc.T("controls.selectionToolbar.style"),"\uF2F6", () => ToggleSection("style", Loc.T("controls.selectionToolbar.style"), BuildStyle));
        _geometry = Button(Loc.T("controls.selectionToolbar.shape"),Glyphs.ShapesWpf, () => ToggleSection("shape", Loc.T("controls.selectionToolbar.shape"), BuildGeometry));
        ToolTipService.SetToolTip(_clone, Loc.T("controls.selectionToolbar.cloneTooltip"));
        _actions.Children.Add(_clone);
        _actions.Children.Add(_style);
        _actions.Children.Add(_geometry);
        _actions.Children.Add(Button(Loc.T("controls.selectionToolbar.transform"),"\uF13E", () => ToggleSection("transform", Loc.T("controls.selectionToolbar.transform"), BuildTransform)));
        _actions.Children.Add(Button(Loc.T("controls.selectionToolbar.layers"),"\uF7BE", () => ToggleSection("layers", Loc.T("controls.selectionToolbar.layers"), BuildLayers)));
        _actions.Children.Add(Button(Loc.T("controls.selectionToolbar.more"),"\uE833", () => ToggleSection("more", Loc.T("controls.selectionToolbar.more"), () =>
        {
            var smartScript = Button(Loc.T("controls.selectionToolbar.smartScript"), Glyphs.Assistant,
                () => ToggleSection("smartScript", Loc.T("controls.selectionToolbar.smartScript"), BuildSmartScript));
            smartScript.IsEnabled = Controller.HasHandwritingSelection;
            var panel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    smartScript,
                    Button(Loc.T("controls.selectionToolbar.saveAsImage"),"\uE91B", () => { ClosePanels(); export(); }),
                    Button(sendLabel, "\uF379", () => { ClosePanels(); sendToBoard(); }),
                    Button(Loc.T("controls.selectionToolbar.deselect"),"\uF36A", () => Controller.ClearSelection()),
                },
            };
            if (ungroup is not null && Controller.SelectedElements.OfType<IGroupedSelectionElement>().Any(item => item.SelectionGroupId.Length > 0))
                panel.Children.Add(Button(Loc.T("controls.selectionToolbar.ungroup"),Glyphs.Select, ungroup));
            return panel;
        })));
        _actions.Children.Add(Button(Loc.T("controls.selectionToolbar.delete"),"\uF34D", () => Controller.DeleteSelection()));
        _primary.Children.Add(_fold);
        _primary.Children.Add(_actions);
        Content = new StackPanel { Children = { _primary, _secondary } };
    }

    private InkController Controller => _controller();
    public bool IsCollapsed => _collapsed;
    public event Action LayoutChanged;

    public void ApplyTheme(int theme)
    {
        _theme = theme;
        RequestedTheme = PopupBrushes.IsDark(theme) ? ElementTheme.Dark : ElementTheme.Light;
        ThemeChildren(_primary);
        ThemeChildren(_secondary);
    }

    private void ThemeChildren(UIElement element)
    {
        if (element is PopupHeader header) header.ApplyTheme(_theme);
        else if (element is TouchIconButton button) ThemeButton(button);
        else if (element is TextBlock text) text.Foreground = PopupBrushes.FloatBarForeground(_theme);
        else if (element is Panel panel)
            foreach (var child in panel.Children) ThemeChildren(child);
        else if (element is Border border && border.Child is not null) ThemeChildren(border.Child);
    }

    private void ThemeButton(TouchIconButton button)
    {
        button.ContentForeground = PopupBrushes.FloatBarForeground(_theme);
        button.HoverBackground = PopupBrushes.FloatBarButtonHover(_theme);
        button.PressedBackground = PopupBrushes.FloatBarButtonPressed(_theme);
        button.SelectionBackground = PopupBrushes.FloatBarSelected();
        button.ApplyHoverResources(button.ContentForeground);
        button.RefreshVisual();
        if (button.Tag is ShapeKind kind)
        {
            button.SetContent(new Viewbox { Width = 28, Height = 18, Stretch = Stretch.Uniform,
                Child = ShapeIcons.Create(kind, PopupBrushes.FloatBarForeground(_theme)) });
        }
    }

    public void ToggleCollapsed()
    {
        _collapsed = !_collapsed;
        _actions.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
        _fold.Label = _collapsed ? Loc.T("controls.selectionToolbar.expand") : Loc.T("controls.selectionToolbar.collapse");
        _fold.Glyph = _collapsed ? "\uF2B1" : "\uF2AB";
        AutomationProperties.SetName(_fold, _fold.Label);
        ClosePanels();
        LayoutChanged?.Invoke();
    }

    public void ClosePanels()
    {
        if (_section is null) return;
        _section = null;
        _refreshProperties = null;
        _refreshLayers = null;
        _gridOptionsGroup = null;
        bool advanced = _refreshAdvanced is not null;
        _refreshAdvanced = null;
        _secondary.Child = null;
        _secondary.Visibility = Visibility.Collapsed;
        if (advanced) Controller.CancelAdvancedSelection();
        LayoutChanged?.Invoke();
    }

    public void Refresh()
    {
        _clone.IsSelected = Controller.CloneMode;
        var images = SelectedImages();
        _style.IsEnabled = Controller.Selection.Count > 0 || images.Length > 0;
        _geometry.IsEnabled = Controller.HasEditableShapes;
        if (Controller.PreviewStrokes is not null) return;
        _style.Label = images.Length > 0 ? Loc.T("controls.selectionToolbar.properties") : Loc.T("controls.selectionToolbar.style");
        string selection = string.Join(",", images.Select(image => image.Id)) + (Controller.Selection.Count > 0 ? "|ink" : "");
        if (selection != _imageSelection)
        {
            _imageSelection = selection;
            ClosePanels();
        }
        UpdateGridOptionsPanel();
        _refreshProperties?.Invoke();
        _refreshLayers?.Invoke();
        RefreshAdvancedSelection();
    }

    public void RefreshAdvancedSelection()
    {
        if (_refreshAdvanced is null) return;
        if (Controller.CanUseAdvancedSelection && Controller.AdvancedSelection is not null) _refreshAdvanced();
        else ClosePanels();
    }

    private void ToggleSection(string id, string title, Func<UIElement> build)
    {
        if (_section == id) { ClosePanels(); return; }
        if (_refreshAdvanced is not null) ClosePanels();
        _section = id;
        _refreshProperties = null;
        _refreshLayers = null;
        _gridOptionsGroup = null;
        var header = new PopupHeader(title, _theme, canPin: false);
        header.CloseRequested += ClosePanels;
        _secondary.Child = new StackPanel { Children = { header, build() } };
        _secondary.Visibility = Visibility.Visible;
        LayoutChanged?.Invoke();
    }

    private UIElement BuildStyle()
    {
        if (Controller.Selection.Count == 0 && SelectedImages().Length > 0) return BuildImageProperties();
        var colors = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        for (int i = 0; i < 5; i++) colors.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        colors.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
        colors.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
        int index = 0;
        foreach (var (name, color) in new[]
        {
            (Loc.T("controls.selectionToolbar.colorBlack"), InkColor.Opaque(0, 0, 0)), (Loc.T("controls.selectionToolbar.colorWhite"), InkColor.Opaque(255, 255, 255)),
            (Loc.T("controls.selectionToolbar.colorRed"), InkColor.Opaque(220, 38, 38)), (Loc.T("controls.selectionToolbar.colorOrange"), InkColor.Opaque(234, 88, 12)),
            (Loc.T("controls.selectionToolbar.colorYellow"), InkColor.Opaque(234, 179, 8)), (Loc.T("controls.selectionToolbar.colorGreen"), InkColor.Opaque(22, 163, 74)),
            (Loc.T("controls.selectionToolbar.colorCyan"), InkColor.Opaque(13, 148, 136)), (Loc.T("controls.selectionToolbar.colorBlue"), InkColor.Opaque(37, 99, 235)),
            (Loc.T("controls.selectionToolbar.colorPink"), InkColor.Opaque(199, 46, 199)),
        })
        {
            var button = Button(name, "", () => Controller.RecolorSelection(color));
            button.Height = 44;
            button.SetContent(new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(100, 128, 128, 128)), BorderThickness = new Thickness(1) });
            Grid.SetColumn(button, index % 5);
            Grid.SetRow(button, index / 5);
            colors.Children.Add(button);
            index++;
        }
        var panel = new StackPanel { Spacing = 4, Children =
        {
            colors,
            new StackPanel { Orientation = Orientation.Horizontal, Children =
            {
                Button(Loc.T("controls.selectionToolbar.thicker"),"\uF10A", () => Controller.ScaleSelectionWidth(1.25f)),
                Button(Loc.T("controls.selectionToolbar.thinner"),"\uEBCB", () => Controller.ScaleSelectionWidth(.8f)),
                Button(Loc.T("controls.selectionToolbar.resetThickness"),"\uF1A0", () => Controller.RestoreSelectionWidth()),
            } },
        } };
        if (SelectedImages().Length > 0) panel.Children.Add(BuildImageProperties());
        return panel;
    }

    private UIElement BuildLayers()
    {
        var choices = new[]
        {
            (Loc.T("controls.selectionToolbar.bringToFront"), Glyphs.PositionToFront, LayerAction.BringToFront),
            (Loc.T("controls.selectionToolbar.moveForward"), Glyphs.PositionForward, LayerAction.MoveForward),
            (Loc.T("controls.selectionToolbar.moveBackward"), Glyphs.PositionBackward, LayerAction.MoveBackward),
            (Loc.T("controls.selectionToolbar.sendToBack"), Glyphs.PositionToBack, LayerAction.SendToBack),
        };
        var panel = new StackPanel();
        var buttons = new List<(TouchIconButton Button, LayerAction Action)>();
        for (int rowIndex = 0; rowIndex < 2; rowIndex++)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (label, glyph, action) in choices.Skip(rowIndex * 2).Take(2))
            {
                var button = Button(label, glyph, () => { Controller.ArrangeSelection(action); Refresh(); });
                row.Children.Add(button); buttons.Add((button, action));
            }
            panel.Children.Add(row);
        }
        _refreshLayers = () =>
        {
            foreach (var (button, action) in buttons) button.IsEnabled = Controller.CanArrangeSelection(action);
        };
        _refreshLayers();
        return panel;
    }

    private UIElement BuildGeometry()
    {
        var edit = Button(Loc.T("controls.selectionToolbar.controlPoints"),"\uF3DD", () => { Controller.ToggleShapeEditing(); ClosePanels(); });
        ToolTipService.SetToolTip(edit, Loc.T("controls.selectionToolbar.controlPointsHelp"));
        var fill = Button(Loc.T("controls.selectionToolbar.fill"),"\uF2F6", () => ToggleSection("shapeFill", Loc.T("controls.selectionToolbar.shapeFillTitle"), BuildShapeFill));
        var line = Button(Loc.T("controls.selectionToolbar.lineStyle"),"\uF8D9", () => ToggleSection("shapeLine", Loc.T("controls.selectionToolbar.shapeLineTitle"), BuildShapeLines));
        line.Tag = ShapeKind.DashedLine;
        ThemeButton(line);
        var connect = Button(Loc.T("controls.selectionToolbar.connect"),"\uE71B", () => { Controller.ConnectSelectedShapes(); Refresh(); });
        var detach = Button(Loc.T("controls.selectionToolbar.disconnect"),"\uE7A4", () => { Controller.DetachShapeConnections(); Refresh(); });
        var grid = Button(Loc.T("controls.selectionToolbar.gridOptions"),Glyphs.ShapesWpf, ShowGridOptions);
        var number = Button(Loc.T("controls.selectionToolbar.numberLineOptions"),Glyphs.ShapesWpf, () => ToggleSection("numberLine", Loc.T("controls.selectionToolbar.numberLineOptions"), BuildNumberLineOptions));
        var guides = Button(Loc.T("controls.selectionToolbar.geometryGuides"),Glyphs.ShapesWpf, () => ToggleSection("geometryGuides", Loc.T("controls.selectionToolbar.geometryGuides"), BuildTeachingGuides));
        _refreshProperties = () =>
        {
            edit.IsEnabled = Controller.CanEditShape; edit.IsSelected = Controller.ShapeEditEnabled;
            fill.IsEnabled = Controller.CanFillShapes;
            connect.IsEnabled = Controller.CanConnectShapes;
            detach.IsEnabled = Controller.HasConnectedShapes;
            grid.Visibility = Controller.SelectedGridShape.HasValue ? Visibility.Visible : Visibility.Collapsed;
            number.Visibility = Controller.SelectedNumberLine.HasValue ? Visibility.Visible : Visibility.Collapsed;
            guides.Visibility = Controller.SelectedTeachingGuides.Available != TeachingGuides.None ? Visibility.Visible : Visibility.Collapsed;
        };
        _refreshProperties();
        return new StackPanel { Spacing = 4, Children =
        {
            new StackPanel { Orientation = Orientation.Horizontal, Children = { edit, fill, line } },
            new StackPanel { Orientation = Orientation.Horizontal, Children = { connect, detach, grid, number, guides } },
        } };
    }

    private UIElement BuildTeachingGuides()
    {
        var panel = new StackPanel { Spacing = 4, Padding = new Thickness(8) };
        var (available, enabled) = Controller.SelectedTeachingGuides;
        foreach (var (flag, title) in new[] { (TeachingGuides.Axis, Loc.T("controls.selectionToolbar.guideAxis")), (TeachingGuides.Directrix, Loc.T("controls.selectionToolbar.guideDirectrix")),
            (TeachingGuides.LatusRectum, Loc.T("controls.selectionToolbar.guideLatusRectum")), (TeachingGuides.Height, Loc.T("controls.selectionToolbar.guideAltitude")), (TeachingGuides.AxialSection, Loc.T("controls.selectionToolbar.guideAxialSection")) })
        {
            if (!available.HasFlag(flag)) continue;
            var check = new CheckBox { Content = title, IsChecked = enabled.HasFlag(flag) };
            check.Click += (_, _) => Controller.SetTeachingGuide(flag, check.IsChecked == true);
            panel.Children.Add(check);
        }
        return panel;
    }

    private UIElement BuildNumberLineOptions()
    {
        var panel = new StackPanel { Spacing = 4, Padding = new Thickness(8) };
        if (Controller.SelectedNumberLine is not { } options) return panel;
        Add(Loc.T("controls.selectionToolbar.reverseArrows"), options.Reversed, (value, enabled) => value with { Reversed = enabled });
        Add(Loc.T("controls.selectionToolbar.showInterval"), options.ShowInterval, (value, enabled) => value with { ShowInterval = enabled });
        Add(Loc.T("controls.selectionToolbar.startClosed"), options.StartClosed, (value, enabled) => value with { StartClosed = enabled });
        Add(Loc.T("controls.selectionToolbar.endClosed"), options.EndClosed, (value, enabled) => value with { EndClosed = enabled });
        return panel;

        void Add(string title, bool initial, Func<NumberLineOptions, bool, NumberLineOptions> set)
        {
            var check = new CheckBox { Content = title, IsChecked = initial };
            check.Click += (_, _) =>
            {
                if (Controller.SelectedNumberLine is { } current)
                    Controller.SetNumberLineOptions(set(current, check.IsChecked == true));
            };
            panel.Children.Add(check);
        }
    }

    private UIElement BuildSmartScript()
    {
        var panel = new StackPanel { Spacing = 4, Padding = new Thickness(6, 4, 6, 6) };
        bool enabled = Controller.HasHandwritingSelection;
        var beautify = Button(Loc.T("controls.selectionToolbar.smartScriptApply"), Glyphs.Assistant, () =>
        {
            Controller.RefineSelectionWithSmartScript();
            Refresh();
        });
        beautify.IsEnabled = enabled;
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Children = { beautify },
        });
        var styles = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var (key, style, glyph) in new[]
        {
            ("controls.selectionToolbar.styleNatural", SmartScriptStyle.Natural, "\uE70F"),
            ("controls.selectionToolbar.stylePrint", SmartScriptStyle.Print, "\uE8D2"),
            ("controls.selectionToolbar.styleRunning", SmartScriptStyle.Running, "\uE76D"),
            ("controls.selectionToolbar.styleSoftBrush", SmartScriptStyle.SoftBrush, "\uEE56"),
            ("controls.selectionToolbar.styleRounded", SmartScriptStyle.Rounded, "\uE91F"),
        })
        {
            var chosen = style;
            var btn = Button(Loc.T(key), glyph, () =>
            {
                Controller.RefineSelectionWithSmartScript(styleOverride: chosen);
                Refresh();
            });
            btn.IsEnabled = enabled;
            styles.Children.Add(btn);
        }
        panel.Children.Add(styles);
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            Children =
            {
                Button(Loc.T("controls.selectionToolbar.charTighter"), "\uEBCB", () => Controller.AdjustSelectionSpacing(characterSpacing: 0.85f)),
                Button(Loc.T("controls.selectionToolbar.charStandard"), "\uF1A0", () => Controller.AdjustSelectionSpacing(characterSpacing: 1.0f)),
                Button(Loc.T("controls.selectionToolbar.charWider"), "\uF10A", () => Controller.AdjustSelectionSpacing(characterSpacing: 1.20f)),
            },
        });
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            Children =
            {
                Button(Loc.T("controls.selectionToolbar.lineTighter"), "\uEBCB", () => Controller.AdjustSelectionSpacing(lineSpacing: 0.88f)),
                Button(Loc.T("controls.selectionToolbar.lineStandard"), "\uF1A0", () => Controller.AdjustSelectionSpacing(lineSpacing: 1.0f)),
                Button(Loc.T("controls.selectionToolbar.lineWider"), "\uF10A", () => Controller.AdjustSelectionSpacing(lineSpacing: 1.18f)),
            },
        });
        return panel;
    }

    private UIElement BuildShapeLines()
    {
        var panel = new StackPanel();
        var choices = new[] { (Loc.T("controls.selectionToolbar.originalLineStyle"), ShapeLineStyle.Original), (Loc.T("controls.selectionToolbar.solid"), ShapeLineStyle.Solid),
            (Loc.T("controls.selectionToolbar.dashed"), ShapeLineStyle.Dashed), (Loc.T("controls.selectionToolbar.dotted"), ShapeLineStyle.Dotted) };
        for (int rowIndex = 0; rowIndex < 2; rowIndex++)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (label, style) in choices.Skip(rowIndex * 2).Take(2))
                row.Children.Add(LineButton(label, style,"\uF8D9", () => Controller.SetShapeLineStyle(style)));
            panel.Children.Add(row);
        }
        return panel;
    }

    private UIElement BuildShapeFill()
    {
        var panel = new StackPanel();
        panel.Children.Add(Button(Loc.T("controls.selectionToolbar.noFill"),"\uF36A", () => Controller.SetShapeFill(null)));
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (label, color) in new[] { (Loc.T("controls.selectionToolbar.colorRed"), InkColor.Opaque(220, 38, 38)), (Loc.T("controls.selectionToolbar.colorYellow"), InkColor.Opaque(250, 204, 21)),
            (Loc.T("controls.selectionToolbar.colorGreen"), InkColor.Opaque(22, 163, 74)), (Loc.T("controls.selectionToolbar.colorBlue"), InkColor.Opaque(37, 99, 235)), (Loc.T("controls.selectionToolbar.colorWhite"), InkColor.Opaque(255, 255, 255)) })
        {
            var button = Button(label, "", () => Controller.SetShapeFill(color));
            button.SetContent(new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(100, 128, 128, 128)), BorderThickness = new Thickness(1) });
            row.Children.Add(button);
        }
        panel.Children.Add(row);
        return panel;
    }

    private IImageSelectionElement[] SelectedImages() => Controller.SelectedElements.OfType<IImageSelectionElement>()
        .Where(image => image.ImageData is { Length: > 0 }).ToArray();

    private UIElement BuildImageProperties()
    {
        bool keepAspect = true;
        bool refreshing = false;
        SegmentedSelector opacity = null;
        var width = new TextBlock { FontSize = 12, Foreground = PopupBrushes.FloatBarForeground(_theme),
            Width = 112, VerticalAlignment = VerticalAlignment.Center };
        var height = new TextBlock { FontSize = 12, Foreground = PopupBrushes.FloatBarForeground(_theme),
            Width = 112, VerticalAlignment = VerticalAlignment.Center };
        TouchIconButton aspect = null;
        aspect = Button(Loc.T("controls.selectionToolbar.lockAspect"),"\uE79E", () => { keepAspect = !keepAspect; aspect.IsSelected = keepAspect; });
        aspect.IsSelected = true;
        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(4) };
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children =
        {
            width, Button(Loc.T("controls.selectionToolbar.decreaseWidth"),"\uE738", () => Resize(true, .9f)), Button(Loc.T("controls.selectionToolbar.increaseWidth"),"\uF10A", () => Resize(true, 1.1f)),
        } });
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children =
        {
            height, Button(Loc.T("controls.selectionToolbar.decreaseHeight"),"\uE738", () => Resize(false, .9f)), Button(Loc.T("controls.selectionToolbar.increaseHeight"),"\uF10A", () => Resize(false, 1.1f)),
        } });
        panel.Children.Add(aspect);
        panel.Children.Add(new TextBlock { Text = Loc.T("controls.selectionToolbar.opacity"), FontSize = 12, Foreground = PopupBrushes.FloatBarForeground(_theme) });
        opacity = new SegmentedSelector(new[] { "0%", "25%", "50%", "75%", "100%" }) { Width = 220 };
        opacity.RequestedTheme = PopupBrushes.IsDark(_theme) ? ElementTheme.Dark : ElementTheme.Light;
        opacity.SelectedIndex = (int)Math.Round(SelectedImages()[0].Opacity * 4);
        opacity.SelectionChanged += () => { if (!refreshing) Controller.SetSelectionImageOpacity(opacity.SelectedIndex / 4f); };
        panel.Children.Add(opacity);
        _refreshProperties = UpdateSize;
        UpdateSize();
        return panel;

        void UpdateSize()
        {
            var frame = Controller.SelectionFrame;
            width.Text = Loc.T("controls.selectionToolbar.widthFormat", (frame.Bounds.Width * Vector2.TransformNormal(Vector2.UnitX, frame.Transform).Length()).ToString("0.#"));
            height.Text = Loc.T("controls.selectionToolbar.heightFormat", (frame.Bounds.Height * Vector2.TransformNormal(Vector2.UnitY, frame.Transform).Length()).ToString("0.#"));
            refreshing = true;
            var images = SelectedImages();
            if (images.Length > 0) opacity.SelectedIndex = (int)Math.Round(images[0].Opacity * 4);
            refreshing = false;
        }

        void Resize(bool horizontal, float factor)
        {
            var frame = Controller.SelectionFrame;
            if (!Matrix3x2.Invert(frame.Transform, out var inverse)) return;
            var local = Matrix3x2.CreateTranslation(-frame.Bounds.Center)
                * Matrix3x2.CreateScale(horizontal || keepAspect ? factor : 1, !horizontal || keepAspect ? factor : 1)
                * Matrix3x2.CreateTranslation(frame.Bounds.Center);
            Controller.TransformSelectionUndoable(inverse * local * frame.Transform, "resize image", scaleWidth: false);
            UpdateSize();
        }
    }

    private UIElement BuildTransform()
    {
        var panel = new StackPanel();
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children =
        {
            Button(Loc.T("controls.selectionToolbar.enlarge"),"\uF8DD", () => Transform(Matrix3x2.CreateScale(1.25f), "enlarge selection")),
            Button(Loc.T("controls.selectionToolbar.shrink"),"\uE71F", () => Transform(Matrix3x2.CreateScale(.8f), "shrink selection")),
        } });
        foreach (int sign in new[] { -1, 1 })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (int degrees in new[] { 15, 45, 90 })
            {
                int angle = sign * degrees;
                row.Children.Add(Button(Loc.T("controls.selectionToolbar.angleFormat", angle),"\uF13E", () => Transform(Matrix3x2.CreateRotation(angle * MathF.PI / 180), "rotate selection")));
            }
            panel.Children.Add(row);
        }
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children =
        {
            Button(Loc.T("controls.selectionToolbar.flipHorizontal"),"\uF18E", () => Transform(Matrix3x2.CreateScale(-1, 1), "flip horizontal")),
            Button(Loc.T("controls.selectionToolbar.flipVertical"),"\uF18E", () => Transform(Matrix3x2.CreateScale(1, -1), "flip vertical")),
        } });
        if (Controller.CanUseAdvancedSelection)
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children =
            {
                Button(Loc.T("controls.selectionToolbar.advancedRotate"),"\uF13E", () => OpenAdvanced(AdvancedSelectionMode.Rotate)),
                Button(Loc.T("controls.selectionToolbar.symmetry"),"\uF18E", () => OpenAdvanced(AdvancedSelectionMode.PointReflection)),
            } });
        return panel;
    }

    private void OpenAdvanced(AdvancedSelectionMode mode)
    {
        if (!Controller.BeginAdvancedSelection(mode)) return;
        ToggleSection(mode == AdvancedSelectionMode.Rotate ? "advancedRotate" : "symmetry",
            mode == AdvancedSelectionMode.Rotate ? Loc.T("controls.selectionToolbar.advancedRotate") : Loc.T("controls.selectionToolbar.symmetry"),
            () => BuildAdvanced(mode));
    }

    private UIElement BuildAdvanced(AdvancedSelectionMode mode)
    {
        var useCenter = Button(Loc.T("controls.selectionToolbar.selectionCenter"),"\uE7B8", () => Controller.SetAdvancedRotationCenterToSelection());
        var point = Button(Loc.T("controls.selectionToolbar.pointSymmetry"),"\uF18E", () => Controller.BeginAdvancedSelection(AdvancedSelectionMode.PointReflection));
        var axis = Button(Loc.T("controls.selectionToolbar.axisSymmetry"),"\uF18E", () => Controller.BeginAdvancedSelection(AdvancedSelectionMode.AxisReflection));
        var apply = Button(Loc.T("controls.selectionToolbar.apply"),"\uF295", () => { if (Controller.CommitAdvancedSelection()) ClosePanels(); });
        var cancel = Button(Loc.T("controls.selectionToolbar.cancel"),Glyphs.Close, ClosePanels);
        var help = new TextBlock { Width = 212, Height = 36, FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Foreground = PopupBrushes.FloatBarForeground(_theme) };
        var angle = new TextBlock { FontSize = 12, Text = Loc.T("controls.selectionToolbar.angleValue", "0"), Foreground = PopupBrushes.FloatBarForeground(_theme) };
        var slider = new PointerSlider { Width = 212, Minimum = -180, Maximum = 180, StepFrequency = 1 };
        AutomationProperties.SetName(slider, Loc.T("controls.selectionToolbar.rotationAngle"));
        bool refreshing = false;
        slider.ValueChanged += (_, args) => { if (!refreshing) Controller.SetAdvancedRotationAngle((float)args.NewValue); };

        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(4, 0, 4, 4) };
        if (mode == AdvancedSelectionMode.Rotate) panel.Children.Add(useCenter);
        else panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { point, axis } });
        panel.Children.Add(help);
        if (mode == AdvancedSelectionMode.Rotate)
        {
            panel.Children.Add(angle);
            panel.Children.Add(slider);
        }
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { apply, cancel } });

        _refreshAdvanced = () =>
        {
            if (Controller.AdvancedSelection is not { } state) return;
            point.IsSelected = state.Mode == AdvancedSelectionMode.PointReflection;
            axis.IsSelected = state.Mode == AdvancedSelectionMode.AxisReflection;
            apply.IsEnabled = Controller.CanCommitAdvancedSelection;
            string instruction = state.Mode switch
            {
                AdvancedSelectionMode.Rotate => state.First.HasValue ? Loc.T("controls.selectionToolbar.rotateHintActive") : Loc.T("controls.selectionToolbar.rotateHintIdle"),
                AdvancedSelectionMode.PointReflection => state.First.HasValue ? Loc.T("controls.selectionToolbar.pointHintActive") : Loc.T("controls.selectionToolbar.pointHintIdle"),
                _ => state.IsReady ? Loc.T("controls.selectionToolbar.axisHintReady")
                    : state.First.HasValue ? Loc.T("controls.selectionToolbar.axisHintFirst") : Loc.T("controls.selectionToolbar.axisHintIdle"),
            };
            if (help.Text != instruction) help.Text = instruction;
            if (state.Mode != AdvancedSelectionMode.Rotate) return;
            string value = Loc.T("controls.selectionToolbar.angleValue", state.Angle.ToString("0.#"));
            if (angle.Text != value) angle.Text = value;
            refreshing = true;
            if (!slider.IsAdjusting && Math.Abs(slider.Value - state.Angle) >= .5) slider.Value = state.Angle;
            refreshing = false;
        };
        _refreshAdvanced();
        return panel;
    }

    private void Transform(Matrix3x2 local, string name)
    {
        var center = Controller.SelectionBounds.Center;
        Controller.TransformSelectionUndoable(Matrix3x2.CreateTranslation(-center) * local * Matrix3x2.CreateTranslation(center), name, scaleWidth: false);
    }

    private TouchIconButton LineButton(string name, ShapeLineStyle style, string glyph, Action action)
    {
        var button = Button(name, glyph, action);
        button.Tag = style switch
        {
            ShapeLineStyle.Solid => ShapeKind.Line,
            ShapeLineStyle.Dotted => ShapeKind.DotLine,
            _ => ShapeKind.DashedLine,
        };
        ThemeButton(button);
        return button;
    }

    private TouchIconButton Button(string name, string glyph, Action action)
    {
        var button = new TouchIconButton { Width = 44, Height = 48, Padding = new Thickness(2),
            Glyph = glyph, Label = name, LabelFontSize = name.Length > 3 ? 9 : 10, IconSize = 18, IconAreaHeight = 24,
            CornerRadius = new CornerRadius(5) };
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        button.Click += (_, _) => action();
        ThemeButton(button);
        return button;
    }
}
