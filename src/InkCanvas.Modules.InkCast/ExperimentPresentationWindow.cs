using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using InkCanvas.Controls.Controls;
using InkCanvas.Controls.Theming;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Presentation;
using InkCanvas.Host.Contracts;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Streams;
using Windows.UI;

namespace InkCanvas.Modules.InkCast;

internal sealed class ExperimentPresentationWindow : Window
{
    private static readonly Color[] LightLines = [Color.FromArgb(255, 0, 94, 177), Color.FromArgb(255, 171, 53, 41),
        Color.FromArgb(255, 0, 116, 92), Color.FromArgb(255, 115, 66, 142), Color.FromArgb(255, 133, 89, 0),
        Color.FromArgb(255, 100, 70, 43)];
    private static readonly Color[] DarkLines = [Color.FromArgb(255, 101, 183, 255), Color.FromArgb(255, 255, 151, 135),
        Color.FromArgb(255, 83, 206, 170), Color.FromArgb(255, 209, 169, 247), Color.FromArgb(255, 245, 197, 90),
        Color.FromArgb(255, 216, 184, 152)];

    private readonly IInkCastPresentationHost _actions;
    private readonly CanvasToolTarget _target;
    private readonly CanvasControl _plot = new() { MinHeight = 220, IsHitTestVisible = false, ClearColor = Microsoft.UI.Colors.Transparent };
    private readonly TextBlock _heading = new() { FontSize = 22, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _freeze, _insert, _disconnect, _share;
    private readonly CancellationTokenSource _lifetime = new();
    private ExperimentFrame _latest, _shown;
    private bool _frozen, _ended, _closed, _busy;

    internal ExperimentPresentationWindow(ICanvasToolsHost host, CanvasToolTarget target, Action disconnect,
        Func<ExperimentFrame, CancellationToken, Task> share = null)
    {
        _actions = host as IInkCastPresentationHost;
        _target = target;
        Title = Loc.T("app.presentation.lab");
        _heading.Text = Title;
        var controls = new WrapPanel { Spacing = 8 };
        _freeze = Add("modules.other.visualizer.toolbar.freeze", () =>
        {
            _frozen = !_frozen;
            if (!_frozen) Display(_latest);
            SetStatus();
            return Task.CompletedTask;
        });
        _insert = Add("app.construction.insertBoard", InsertAsync);
        _disconnect = new Button { Content = Loc.T("controls.desktopMcp.disconnect"), MinHeight = 44 };
        _disconnect.Click += (_, _) => disconnect();
        controls.Children.Add(_disconnect);
        if (share is not null) _share = Add("app.presentation.cloudShareLab", () => share(_shown, _lifetime.Token));

        var layout = new Grid { Padding = new Thickness(18), RowSpacing = 12 };
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.Children.Add(new StackPanel { Spacing = 8, Children = { _heading, controls, _summary } });
        Grid.SetRow(_plot, 1);
        Grid.SetRow(_status, 2);
        layout.Children.Add(_plot);
        layout.Children.Add(_status);
        AutomationProperties.SetLiveSetting(_status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        _plot.Draw += (_, args) =>
        {
            if (_shown is not null) DrawPlot(args.DrawingSession, _shown, (float)_plot.ActualWidth, (float)_plot.ActualHeight,
                _plot.ActualTheme == ElementTheme.Dark, includeTitle: false);
        };
        void ApplyTheme()
        {
            layout.Background = PopupBrushes.WindowSurface(layout.ActualTheme == ElementTheme.Dark ? 2 : 1);
            _plot.Invalidate();
        }
        layout.Loaded += (_, _) => ApplyTheme();
        layout.ActualThemeChanged += (_, _) => ApplyTheme();
        Content = layout;
        host.ConfigureNormalWindow(this, 960, 700);
        WindowFrame.Attach(this, layout).UseMica();
        Closed += (_, _) =>
        {
            _closed = true;
            _lifetime.Cancel();
            _lifetime.Dispose();
            _plot.RemoveFromVisualTree();
            _shown = _latest = null;
            disconnect();
        };
        SetStatus();
        Refresh();

        Button Add(string key, Func<Task> action)
        {
            var button = new Button { Content = Loc.T(key), MinHeight = 44 };
            button.Click += async (_, _) =>
            {
                if (_busy || _closed) return;
                _busy = true;
                Refresh();
                try { await action(); }
                catch (OperationCanceledException) when (_closed) { }
                catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException
                    or System.Runtime.InteropServices.COMException or ArgumentException or System.Net.Http.HttpRequestException)
                { if (!_closed) _status.Text = Loc.T("app.inkCast.failed"); }
                finally { _busy = false; if (!_closed) Refresh(); }
            };
            controls.Children.Add(button);
            return button;
        }
    }

    internal void ShowFrame(ExperimentFrame frame)
    {
        if (_closed || _ended) return;
        _latest = frame;
        if (!_frozen) Display(frame);
        SetStatus();
        Refresh();
    }

    internal void StreamEnded(string status)
    {
        if (_closed) return;
        _ended = true;
        _status.Text = Loc.T(status);
        Refresh();
    }

    private void Display(ExperimentFrame frame)
    {
        _shown = frame;
        _heading.Text = frame.Title;
        _summary.Text = string.Join("   ·   ", frame.Channels.Select(channel =>
            $"{channel.Name} {Format(channel.Values[^1])} {channel.Unit}".TrimEnd()));
        _plot.Invalidate();
    }

    private void SetStatus()
    {
        var text = Loc.T(_frozen ? "app.presentation.labFrozen" : _latest is null ? "app.presentation.noData" :
            _latest.Running ? "app.presentation.labRunning" : "app.presentation.labPaused");
        if (_status.Text != text) _status.Text = text;
    }

    private void Refresh()
    {
        _freeze.Content = Loc.T(_frozen ? "modules.other.visualizer.toolbar.resumeLive" : "modules.other.visualizer.toolbar.freeze");
        _freeze.IsEnabled = _shown is not null && !_busy && !_ended;
        bool canUseChart = _shown is not null && (_frozen || _ended) && !_busy;
        _insert.IsEnabled = canUseChart && _actions is not null && _target?.Kind == "board";
        _disconnect.IsEnabled = !_ended;
        if (_share is not null) _share.IsEnabled = canUseChart && _ended;
    }

    private async Task InsertAsync()
    {
        var frame = _shown;
        if (frame is null || !(_frozen || _ended) || _actions is null) return;
        var token = _lifetime.Token;
        const int width = 960;
        int height = 150 + 105 * frame.Channels.Length;
        using var target = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), width, height, 96);
        using (var draw = target.CreateDrawingSession())
        {
            draw.Clear(Microsoft.UI.Colors.White);
            DrawPlot(draw, frame, width, height, dark: false, includeTitle: true);
        }
        using var memory = new InMemoryRandomAccessStream();
        await target.SaveAsync(memory, CanvasBitmapFileFormat.Png).AsTask(token);
        memory.Seek(0);
        using var stream = memory.AsStreamForRead();
        byte[] png = new byte[checked((int)memory.Size)];
        await stream.ReadExactlyAsync(png, token);
        if (!_closed) _status.Text = Loc.T(_actions.InsertPresentationImage(_target, Title + ".png", png, width, height)
            ? "app.inkCast.insertedMedia" : "app.inkCast.boardChanged");
    }

    private static void DrawPlot(CanvasDrawingSession canvas, ExperimentFrame frame, float width, float height, bool dark, bool includeTitle)
    {
        float left = 78, right = width - 20, top = includeTitle ? 62 : 10, plotBottom = height - 52;
        if (right - left < 24 || plotBottom - top < 25) return;
        Color foreground = dark ? Microsoft.UI.Colors.WhiteSmoke : Microsoft.UI.Colors.Black;
        Color grid = dark ? Color.FromArgb(255, 84, 84, 84) : Color.FromArgb(255, 212, 217, 227);
        var colors = dark ? DarkLines : LightLines;
        using var label = new CanvasTextFormat { FontSize = 13, WordWrapping = CanvasWordWrapping.NoWrap };
        if (includeTitle)
        {
            using var heading = new CanvasTextFormat { FontSize = 22 };
            canvas.DrawText(frame.Title, 20, 18, foreground, heading);
        }
        var (minX, maxX) = Range(frame.X);
        float laneHeight = (plotBottom - top) / frame.Channels.Length;
        for (int channelIndex = 0; channelIndex < frame.Channels.Length; channelIndex++)
        {
            var channel = frame.Channels[channelIndex];
            Color color = colors[channelIndex];
            float laneTop = top + channelIndex * laneHeight;
            float yTop = laneTop + Math.Min(22, laneHeight * .32f);
            float yBottom = laneTop + laneHeight - 5;
            if (yTop >= yBottom) continue;
            var (minY, maxY) = Range(channel.Values);
            canvas.DrawText(AxisName(channel.Name, channel.Unit), left, laneTop, color, label);
            canvas.DrawText(Format(maxY), 4, yTop - 3, foreground, label);
            if (yBottom - yTop >= 30) canvas.DrawText(Format(minY), 4, yBottom - 14, foreground, label);
            canvas.DrawLine(left, yTop, right, yTop, grid);
            canvas.DrawLine(left, yBottom, right, yBottom, grid);
            for (int division = 0; division <= 4; division++)
            {
                float x = left + (right - left) * division / 4;
                canvas.DrawLine(x, yTop, x, yBottom, grid);
            }
            Vector2 Position(int index) => new(left + (float)((frame.X[index] - minX) / (maxX - minX)) * (right - left),
                yBottom - (float)((channel.Values[index] - minY) / (maxY - minY)) * (yBottom - yTop));
            var previous = Position(0);
            for (int index = 1; index < frame.X.Length; index++)
            {
                var next = Position(index);
                canvas.DrawLine(previous, next, color, 2);
                previous = next;
            }
            canvas.FillCircle(previous, 3, color);
        }
        canvas.DrawText(Format(minX), left, plotBottom, foreground, label);
        label.HorizontalAlignment = CanvasHorizontalAlignment.Right;
        canvas.DrawText(Format(maxX), left, plotBottom, right - left, 20, foreground, label);
        label.HorizontalAlignment = CanvasHorizontalAlignment.Center;
        canvas.DrawText(AxisName(frame.XName, frame.XUnit), left, plotBottom + 22, right - left, 24, foreground, label);
    }

    private static (double Min, double Max) Range(double[] values)
    {
        double min = values.Min(), max = values.Max();
        if (min != max) return (min, max);
        double padding = Math.Max(.01, Math.Abs(min) * .05);
        return (min - padding, max + padding);
    }

    private static string AxisName(string name, string unit) => string.IsNullOrWhiteSpace(unit) ? name : $"{name} ({unit})";
    private static string Format(double value) => value.ToString("G5", CultureInfo.CurrentCulture);
}
