using InkCanvas.Core.Localization;
using InkCanvas.Ink.Rendering;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.Controls.Controls;

internal sealed class MarkdownFormula : Grid
{
    private readonly string _latex;
    private readonly float _fontSize;
    private readonly bool _display;
    private readonly Image _image = new() { Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _fallback;
    private FormulaLayout _layout;
    private CanvasDevice _device;
    private ElementTheme _renderedTheme;
    private double _renderedScale;

    public MarkdownFormula(string latex, bool display, ElementTheme theme, double dpiScale)
    {
        _latex = latex.Trim();
        _display = display;
        _fontSize = display ? 20 : 15;
        if (!display) MaxWidth = 260;
        _fallback = new TextBlock
        {
            Text = _latex, FontFamily = new FontFamily("Cambria Math"), FontSize = _fontSize,
            TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = display,
        };
        Children.Add(_image);
        Children.Add(_fallback);
        _image.Visibility = Visibility.Collapsed;
        AutomationProperties.SetName(this, Loc.T("controls.markdownFormula.name"));
        AutomationProperties.SetHelpText(this, _latex);
        if (_latex.Length <= 512) ToolTipService.SetToolTip(this, _latex);
        Loaded += (_, _) => Draw(ActualTheme, XamlRoot?.RasterizationScale ?? dpiScale);
        ActualThemeChanged += (_, _) =>
        {
            if (!_display || IsLoaded) Draw(ActualTheme, XamlRoot?.RasterizationScale ?? dpiScale);
        };
        Unloaded += (_, _) =>
        {
            _image.Source = null;
            _image.Visibility = Visibility.Collapsed;
            _fallback.Visibility = Visibility.Visible;
        };
        // RichTextBlock can measure an inline child before that child's Loaded event.
        if (!display) Draw(theme, dpiScale);
    }

    private void Draw(ElementTheme theme, double dpiScale)
    {
        if (_image.Source is not null && _renderedTheme == theme && _renderedScale == dpiScale) return;
        try
        {
            var device = CanvasDevice.GetSharedDevice();
            if (!ReferenceEquals(device, _device))
            {
                _device = device;
                _layout = FormulaSceneRenderer.Measure(device, _latex, _fontSize, out _);
            }
            if (_layout is null || _layout.Width <= 0 || _layout.Height <= 0) return;

            const float padding = 3;
            float maxWidth = (float)Math.Min(2048, MaxWidth) - padding * 2;
            float scale = Math.Min(1f, Math.Min(maxWidth / _layout.Width, 480 / _layout.Height));
            float width = MathF.Ceiling(_layout.Width * scale + padding * 2);
            float height = MathF.Ceiling(_layout.Height * scale + padding * 2);
            float dpi = (float)(Math.Clamp(dpiScale, 1, 2.5) * 96);
            var source = new CanvasImageSource(device, width, height, dpi);
            var color = theme == ElementTheme.Dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
            using (var drawing = source.CreateDrawingSession(Microsoft.UI.Colors.Transparent))
            {
                drawing.Transform = System.Numerics.Matrix3x2.CreateScale(scale)
                    * System.Numerics.Matrix3x2.CreateTranslation(padding, padding);
                FormulaSceneRenderer.DrawLayout(drawing, _layout, color);
            }
            _image.Width = width;
            _image.Height = height;
            _image.Source = source;
            _image.Visibility = Visibility.Visible;
            _fallback.Visibility = Visibility.Collapsed;
            _renderedTheme = theme;
            _renderedScale = dpiScale;
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException)
        {
            Core.Diagnostics.FileLog.WriteLogToFile("公式预览失败。" + error.Message, Core.Diagnostics.LogType.Info);
            _image.Source = null;
            _image.Visibility = Visibility.Collapsed;
            _fallback.Visibility = Visibility.Visible;
        }
    }
}
