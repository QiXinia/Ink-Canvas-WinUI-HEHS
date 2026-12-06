using InkCanvas.Core.Localization;
using InkCanvas.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.Controls.Controls;

/// <summary>Finite-width board gesture settings; native switch and combo layouts remain intact.</summary>
public sealed class BoardGesturePanel : UserControl
{
    private readonly GestureSettings _settings;
    private readonly List<ToggleSwitch> _gestures = new();
    private readonly TextBlock _hint;
    private readonly bool _automatic;
    public event Action Changed;
    public PopupHeader Header { get; }

    public BoardGesturePanel(GestureSettings settings, int theme) : this(settings, theme, false) { }

    public BoardGesturePanel(GestureSettings settings, int theme, bool automatic)
    {
        _automatic = automatic;
        _settings = settings;
        var foreground = new SolidColorBrush(theme == 2 ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black);
        var panel = new StackPanel { Spacing = 8, Padding = new Thickness(12, 10, 12, 12) };
        Add("multiTouch", Loc.T("controls.gesturePanel.multiTouch"), !automatic && settings.IsEnableMultiTouchMode, value => { settings.IsEnableMultiTouchMode = value; RefreshAvailability(); }, automaticControl: true);
        _hint = new TextBlock { Foreground = foreground, FontSize = 11, TextWrapping = TextWrapping.Wrap, Opacity = .75 };
        panel.Children.Add(_hint);
        Add("translate", Loc.T("controls.gesturePanel.translate"), automatic || settings.IsEnableTwoFingerTranslate, value => settings.IsEnableTwoFingerTranslate = value, true, automaticControl: true);
        Add("zoom", Loc.T("controls.gesturePanel.zoom"), settings.IsEnableTwoFingerZoom, value => settings.IsEnableTwoFingerZoom = value, true);
        Add("rotate", Loc.T("controls.gesturePanel.rotate"), settings.IsEnableTwoFingerRotation, value => settings.IsEnableTwoFingerRotation = value, true);
        panel.Children.Add(new Border { Height = 1, Background = foreground, Opacity = .2 });
        Add("rotateSelection", Loc.T("controls.gesturePanel.rotateSelection"), settings.IsEnableTwoFingerRotationOnSelection,
            value => settings.IsEnableTwoFingerRotationOnSelection = value);
        var center = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 0 };
        foreach (var label in new[] { Loc.T("controls.gesturePanel.canvasCenter"), Loc.T("controls.gesturePanel.selectionCenter"), Loc.T("controls.gesturePanel.twoFingerCenter") }) center.Items.Add(label);
        center.SelectedIndex = Math.Clamp((int)settings.MatrixTransformCenterPoint, 0, 2);
        AutomationProperties.SetName(center, Loc.T("controls.gesturePanel.transformCenter"));
        center.SelectionChanged += (_, _) =>
        {
            if (center.SelectedIndex < 0) return;
            settings.MatrixTransformCenterPoint = (MatrixTransformCenterPointOptions)center.SelectedIndex;
            Changed?.Invoke();
        };
        panel.Children.Add(new TextBlock { Text = Loc.T("controls.gesturePanel.transformCenter"), FontSize = 12, Foreground = foreground });
        panel.Children.Add(center);
        var root = new StackPanel();
        Header = new PopupHeader(Loc.T("controls.gesturePanel.title"), theme);
        root.Children.Add(Header);
        root.Children.Add(panel);
        Content = new Border { Width = 312, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
            BorderBrush = Theming.PopupBrushes.ToolPanelBorder(theme),
            Background = new SolidColorBrush(theme == 2 ? Windows.UI.Color.FromArgb(245, 20, 20, 20) : Windows.UI.Color.FromArgb(245, 255, 255, 255)), Child = root };
        RefreshAvailability();

        void Add(string id, string label, bool initial, Action<bool> update, bool gesture = false, bool automaticControl = false)
        {
            var row = new Grid { ColumnSpacing = 10, MinHeight = 32 };
            row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var text = new TextBlock { Text = label, Foreground = foreground, FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var toggle = new ToggleSwitch { IsOn = initial, OnContent = "", OffContent = "", MinWidth = 0,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                Tag = id };
            AutomationProperties.SetName(toggle, label);
            if (automatic && automaticControl)
            {
                toggle.IsEnabled = false;
                AutomationProperties.SetHelpText(toggle, Loc.T("controls.gesturePanel.autoHelp"));
            }
            if (gesture) _gestures.Add(toggle);
            toggle.Toggled += (_, _) => { if (toggle.IsEnabled) { update(toggle.IsOn); Changed?.Invoke(); } };
            Grid.SetColumn(toggle, 1); row.Children.Add(text); row.Children.Add(toggle); panel.Children.Add(row);
        }
    }

    private void RefreshAvailability()
    {
        foreach (var toggle in _gestures) toggle.IsEnabled = (_automatic || !_settings.IsEnableMultiTouchMode)
            && !(_automatic && Equals(toggle.Tag, "translate"));
        if (_hint is not null) _hint.Text = _automatic ? Loc.T("controls.gesturePanel.hintAutomatic")
            : _settings.IsEnableMultiTouchMode ? Loc.T("controls.gesturePanel.hintSelection")
                : Loc.T("controls.gesturePanel.hintCanvas");
    }
}
