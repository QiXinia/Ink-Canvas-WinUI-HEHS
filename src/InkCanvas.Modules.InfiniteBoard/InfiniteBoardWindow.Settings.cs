using System.Text.Json;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.History;
using InkCanvas.Core.Localization;
using InkCanvas.Features.Board;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace InkCanvas.Modules.InfiniteBoard;

internal sealed partial class InfiniteBoardWindow
{
    private const string PaperKey = "inkcanvas.infinite-board.paper";
    private static (BoardBackground Value, string Label)[] PaperChoices =>
    [
        (BoardBackground.White, Loc.T("modules.infinite.paper.blank")), (BoardBackground.Grid, Loc.T("modules.infinite.paper.dotted")),
        (BoardBackground.Lined, Loc.T("modules.infinite.paper.lined")), (BoardBackground.Coordinate, Loc.T("modules.infinite.paper.grid")),
        (BoardBackground.Cream, Loc.T("modules.infinite.paper.cream")), (BoardBackground.Black, Loc.T("modules.infinite.paper.dark")), (BoardBackground.Green, Loc.T("modules.infinite.paper.green")),
    ];
    private CanvasPaper _paper;
    private Color _patternColor;

    private void LoadPaper(BoardService board)
    {
        PaperColors colors = null;
        if (board.ReadExtension(PaperKey) is { Length: > 0 and <= 1024 } data)
        {
            try { colors = JsonSerializer.Deserialize<PaperColors>(data); }
            catch (JsonException error) { Core.Diagnostics.FileLog.WriteLogToFile("无边画布背景读取失败 " + error.Message); }
        }
        _paper = new CanvasPaper(board.Background, board.GridSpacing, colors).Normalize();
    }

    private static void WritePaperColors(BoardService board, PaperColors colors) =>
        board.WriteExtension(PaperKey, colors is null ? null : JsonSerializer.SerializeToUtf8Bytes(colors));

    private bool ChangePaper(CanvasPaper next)
    {
        var previous = _paper;
        if (next == previous) return false;
        Apply(next);
        Controller.History.Push(new DelegateAction(Loc.T("modules.infinite.settings.changePaper"), () => Apply(next), () => Apply(previous)));
        return true;

        void Apply(CanvasPaper paper)
        {
            if (paper.Colors != _paper.Colors) WritePaperColors(_board, paper.Colors);
            _paper = paper;
            _board.Background = paper.Background;
            _board.GridSpacing = paper.Spacing;
            UpdatePaper();
            MarkChanged();
            ControllerChanged?.Invoke();
        }
    }

    private static Color WindowsColor(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    private static uint PackedColor(Color color) => (uint)(color.A << 24 | color.R << 16 | color.G << 8 | color.B);
    private static bool IsDark(Color color) => 299 * color.R + 587 * color.G + 114 * color.B < 128_000;
    private static uint CurrentPaperColor(BoardBackground background, PaperColors colors) => colors?.Background ?? DefaultPaperColor(background);
    private static uint DefaultPatternColor(Color paper) => IsDark(paper) ? 0xff566171 : 0xffccd4e0;

    private static uint DefaultPaperColor(BoardBackground background) => background switch
    {
        BoardBackground.Black => 0xff1b1f24,
        BoardBackground.Green => 0xff1e3b2f,
        BoardBackground.Cream => 0xfff7f1e1,
        _ => 0xfffafbfd,
    };

    private void ApplyInputPreferences()
    {
        var options = _preferences.Options;
        Gestures.IsEnableTwoFingerTranslate = options.TouchPan;
        Gestures.IsEnableTwoFingerZoom = options.TouchZoom;
        Gestures.IsEnableTwoFingerRotation = options.TouchRotation;
    }

    private void UpdateGestures()
    {
        Controller.TouchGesturesEnabled = Gestures.IsEnableTwoFingerGesture;
        Controller.MultiTouchEnabled = Gestures.IsEnableMultiTouchMode;
        Controller.ConfigureGestures(Gestures.IsEnableTwoFingerZoom, Gestures.IsEnableTwoFingerTranslate, Gestures.IsEnableTwoFingerRotation);
    }

    private async Task EditCanvasSettingsAsync()
    {
        if (!CanChangeCanvas) return;
        var options = _preferences.Options;
        var panel = new StackPanel { Spacing = 8 };
        AddHeading(Loc.T("modules.infinite.settings.currentCanvas"));
        var types = new ComboBox
        {
            ItemsSource = PaperChoices.Select(item => item.Label).ToArray(),
            SelectedIndex = Array.FindIndex(PaperChoices, item => item.Value == _paper.Background),
        };
        BoardBackground SelectedPaper() => PaperChoices[Math.Max(0, types.SelectedIndex)].Value;
        var spacing = Numeric(_paper.Spacing, 12, 160);
        var paperColor = new ColorSetting(Loc.T("modules.infinite.settings.background"), _paper.Colors?.Background, DefaultPaperColor(SelectedPaper()));
        var patternColor = new ColorSetting(Loc.T("modules.infinite.settings.gridColor"), _paper.Colors?.Pattern, DefaultPatternColor(WindowsColor(paperColor.EffectiveValue)));
        AddRow(Loc.T("modules.infinite.settings.paperStyle"), types, 160);
        var spacingRow = AddRow(Loc.T("modules.infinite.settings.gridSpacing"), spacing, 116);
        AddRow(Loc.T("modules.infinite.settings.background"), paperColor.Visual);
        var patternRow = AddRow(Loc.T("modules.infinite.settings.gridColor"), patternColor.Visual);
        void UpdateColorDefaults()
        {
            paperColor.SetFallback(DefaultPaperColor(SelectedPaper()));
            patternColor.SetFallback(DefaultPatternColor(WindowsColor(paperColor.EffectiveValue)));
            var visibility = SelectedPaper() is BoardBackground.Grid or BoardBackground.Lined or BoardBackground.Coordinate
                ? Visibility.Visible : Visibility.Collapsed;
            spacingRow.Visibility = patternRow.Visibility = visibility;
        }
        types.SelectionChanged += (_, _) => UpdateColorDefaults();
        paperColor.Changed += UpdateColorDefaults;
        UpdateColorDefaults();
        var saveDefaults = new CheckBox { Content = Loc.T("modules.infinite.settings.saveDefault") };
        panel.Children.Add(saveDefaults);

        AddHeading(Loc.T("modules.infinite.settings.viewAndExport"));
        var showMinimap = Toggle(options.ShowMinimap);
        AddRow(Loc.T("modules.infinite.settings.showMinimap"), showMinimap);
        var wheel = Numeric(options.WheelZoomPercent, 5, 60);
        AddRow(Loc.T("modules.infinite.settings.wheelZoom"), wheel, 116);
        var pan = Toggle(Gestures.IsEnableTwoFingerTranslate);
        var zoom = Toggle(Gestures.IsEnableTwoFingerZoom);
        var rotation = Toggle(Gestures.IsEnableTwoFingerRotation);
        AddRow(Loc.T("modules.infinite.settings.touchPan"), pan);
        AddRow(Loc.T("modules.infinite.settings.touchZoom"), zoom);
        AddRow(Loc.T("modules.infinite.settings.touchRotate"), rotation);
        var transparent = Toggle(options.TransparentPng);
        AddRow(Loc.T("modules.infinite.settings.transparentPng"), transparent);

        var dialog = CreateEditor(Loc.T("modules.infinite.command.canvasSettings"), SettingsScroll(panel));
        dialog.PrimaryButtonText = Loc.T("modules.infinite.pens.apply");
        if (!await ShowEditorAsync(dialog)) return;
        var paper = new CanvasPaper(SelectedPaper(), (float)FiniteValue(spacing, _paper.Spacing),
            new(paperColor.Value, patternColor.Value)).Normalize();
        var updated = options with
        {
            NewCanvasPaper = saveDefaults.IsChecked == true ? paper : options.NewCanvasPaper,
            ShowMinimap = showMinimap.IsOn,
            WheelZoomPercent = (int)Math.Round(FiniteValue(wheel, options.WheelZoomPercent)),
            TouchPan = pan.IsOn,
            TouchZoom = zoom.IsOn,
            TouchRotation = rotation.IsOn,
            TransparentPng = transparent.IsOn,
        };
        if (!SaveOptions(updated)) return;
        if (updated.ShowMinimap != options.ShowMinimap) SetMinimap(updated.ShowMinimap);
        ApplyInputPreferences();
        UpdateGestures();
        if (!ChangePaper(paper)) ControllerChanged?.Invoke();

        void AddHeading(string text) => panel.Children.Add(new TextBlock { Text = text, FontSize = 16,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new(0, 8, 0, 0) });
        SettingsRow AddRow(string title, FrameworkElement control, double width = 0)
        {
            AutomationProperties.SetName(control, title);
            var row = new SettingsRow(title, control, DialogTheme, editorWidth: width);
            panel.Children.Add(row);
            return row;
        }
    }

    private bool SaveOptions(InfiniteBoardOptions options)
    {
        if (options == _preferences.Options) return true;
        try { _preferences.Save(options); return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { Error(Loc.T("modules.infinite.settings.saveFailed"), error); return false; }
    }

    private int DialogTheme => _root.ActualTheme == ElementTheme.Dark ? 2 : 1;

    private ScrollViewer SettingsScroll(FrameworkElement content) => new()
    {
        Content = content, MaxHeight = Math.Clamp(_root.ActualHeight - 190, 160, 540),
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Padding = new(0, 0, 12, 0),
    };

    private static NumberBox Numeric(double value, double min, double max, double step = 1) => new()
    {
        Minimum = min, Maximum = max, Value = value, SmallChange = step, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
    };

    private static double FiniteValue(NumberBox number, double fallback) =>
        double.IsFinite(number.Value) ? Math.Clamp(number.Value, number.Minimum, number.Maximum) : fallback;

    private static ToggleSwitch Toggle(bool active) => new() { IsOn = active, OnContent = "", OffContent = "", MinWidth = 0 };

    private sealed class ColorSetting
    {
        private readonly SolidColorBrush _swatch = new();
        private readonly TextBlock _hex = new();
        private readonly Button _button;
        private readonly CheckBox _automatic;
        private uint _color, _fallback;
        private ColorPicker _picker;
        internal FrameworkElement Visual { get; }
        internal event Action Changed;
        internal uint? Value => _automatic?.IsChecked == true ? null : _color;
        internal uint EffectiveValue => Value ?? _fallback;

        internal ColorSetting(string label, uint? color, uint? fallback = null)
        {
            _fallback = fallback ?? 0xff000000;
            _color = color ?? _fallback;
            _button = new Button { MinHeight = 36, Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8, Children =
                {
                    new Border { Background = _swatch, Width = 18, Height = 18, CornerRadius = new(3) },
                    _hex,
                },
            } };
            AutomationProperties.SetName(_button, label);
            var flyout = new Flyout();
            flyout.Opening += (_, _) =>
            {
                if (_picker is not null) { _picker.Color = WindowsColor(_color); return; }
                _picker = new ColorPicker
                {
                    Color = WindowsColor(_color), IsHexInputVisible = true, IsColorChannelTextInputVisible = false,
                    IsAlphaEnabled = false, IsColorSliderVisible = false,
                    IsColorSpectrumVisible = true, Width = 228, MaxHeight = 300,
                };
                AutomationProperties.SetName(_picker, Loc.T("modules.infinite.settings.colorPickerName", label));
                _picker.ColorChanged += (_, args) =>
                {
                    _color = PackedColor(args.NewColor);
                    Refresh();
                    Changed?.Invoke();
                };
                flyout.Content = _picker;
            };
            _button.Flyout = flyout;
            if (fallback.HasValue)
            {
                _automatic = new CheckBox { Content = Loc.T("modules.infinite.settings.automatic"), IsChecked = !color.HasValue, MinWidth = 0 };
                AutomationProperties.SetName(_automatic, Loc.T("modules.infinite.settings.automaticName", label));
                _automatic.Checked += OnAutomatic;
                _automatic.Unchecked += OnAutomatic;
                Visual = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _automatic, _button } };
            }
            else Visual = _button;
            Refresh();
        }

        internal void SetFallback(uint value)
        {
            if (_fallback == value) return;
            _fallback = value;
            if (Value is null) _color = value;
            Refresh();
        }

        private void OnAutomatic(object sender, RoutedEventArgs args)
        {
            Refresh();
            Changed?.Invoke();
        }

        private void Refresh()
        {
            _button.IsEnabled = Value.HasValue;
            _swatch.Color = WindowsColor(EffectiveValue);
            _hex.Text = $"#{EffectiveValue & 0xffffff:X6}";
        }
    }
}
