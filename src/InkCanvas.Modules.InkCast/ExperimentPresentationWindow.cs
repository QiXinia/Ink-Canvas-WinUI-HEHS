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
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.UI;
using WinRT.Interop;

namespace InkCanvas.Modules.InkCast;

internal sealed class ExperimentPresentationWindow : Window
{
    private static readonly Color[] LightLines = [Color.FromArgb(255, 0, 94, 177), Color.FromArgb(255, 171, 53, 41),
        Color.FromArgb(255, 0, 116, 92), Color.FromArgb(255, 115, 66, 142), Color.FromArgb(255, 133, 89, 0),
        Color.FromArgb(255, 100, 70, 43)];
    private static readonly Color[] DarkLines = [Color.FromArgb(255, 101, 183, 255), Color.FromArgb(255, 255, 151, 135),
        Color.FromArgb(255, 83, 206, 170), Color.FromArgb(255, 209, 169, 247), Color.FromArgb(255, 245, 197, 90),
        Color.FromArgb(255, 216, 184, 152)];

    private readonly ICanvasToolsHost _host;
    private readonly IInkCastPresentationHost _actions;
    private readonly CanvasControl _plot = new() { MinHeight = 220, IsHitTestVisible = false, ClearColor = Microsoft.UI.Colors.Transparent };
    private readonly TextBlock _heading = new() { FontSize = 22, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _feedback = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ScrollViewer _samples = new()
    {
        HorizontalScrollMode = ScrollMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed,
    };
    private readonly Button _freeze, _insert, _disconnect, _share, _viewData, _exportCsv, _fullScreen;
    private readonly CancellationTokenSource _lifetime = new();
    private ExperimentFrame _latest, _shown;
    private bool _frozen, _ended, _closed, _busy, _showingData;

    internal ExperimentPresentationWindow(ICanvasToolsHost host, Action disconnect,
        Func<ExperimentFrame, CancellationToken, Task> share = null)
    {
        _host = host;
        _actions = host as IInkCastPresentationHost;
        Title = Loc.T("app.presentation.lab");
        _heading.Text = Title;
        var controls = new WrapPanel { Spacing = 8 };
        _freeze = Add("modules.other.visualizer.toolbar.freeze", () =>
        {
            _frozen = !_frozen;
            if (!_frozen)
            {
                ShowData(false);
                Display(_latest);
            }
            SetStatus();
            return Task.CompletedTask;
        });
        _insert = Add("app.construction.insertBoard", InsertAsync);
        _viewData = Add("app.presentation.viewSamples", () => { ShowData(!_showingData); return Task.CompletedTask; });
        _exportCsv = Add("app.presentation.exportCsv", ExportCsvAsync);
        _fullScreen = new Button { MinHeight = 44 };
        controls.Children.Add(_fullScreen);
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
        Grid.SetRow(_samples, 1);
        var footer = new StackPanel { Spacing = 4, Children = { _status, _feedback } };
        Grid.SetRow(footer, 2);
        layout.Children.Add(_plot);
        layout.Children.Add(_samples);
        layout.Children.Add(footer);
        AutomationProperties.SetLiveSetting(_status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_feedback, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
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
        var frame = WindowFrame.Attach(this, layout).UseMica();
        PresentationFullScreen.Attach(this, frame, _fullScreen);
        _host.TargetChanged += Refresh;
        Closed += (_, _) =>
        {
            _closed = true;
            _host.TargetChanged -= Refresh;
            _lifetime.Cancel();
            _lifetime.Dispose();
            _plot.RemoveFromVisualTree();
            _shown = _latest = null;
            _samples.Content = null;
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
                catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
                catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException
                    or System.Runtime.InteropServices.COMException or ArgumentException or System.Net.Http.HttpRequestException)
                { if (!_closed && !_lifetime.IsCancellationRequested) _feedback.Text = Loc.T("app.inkCast.failed"); }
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

    internal void StreamEnded(string status, bool discard = false)
    {
        if (_closed) return;
        _ended = true;
        _latest = null;
        if (discard)
        {
            _lifetime.Cancel();
            _shown = null;
            _heading.Text = Title;
            _summary.Text = _feedback.Text = "";
            ShowData(false);
            _plot.Invalidate();
        }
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
        if (_closed) return;
        _freeze.Content = Loc.T(_frozen ? "modules.other.visualizer.toolbar.resumeLive" : "modules.other.visualizer.toolbar.freeze");
        _freeze.IsEnabled = _shown is not null && !_busy && !_ended;
        bool canUseChart = _shown is not null && !_busy;
        _insert.IsEnabled = canUseChart && _actions is not null && _host.CaptureTarget() is { Kind: "board", CanEdit: true };
        _viewData.Content = Loc.T(_showingData ? "app.presentation.viewChart" : "app.presentation.viewSamples");
        _viewData.IsEnabled = _exportCsv.IsEnabled = canUseChart;
        _disconnect.IsEnabled = !_ended;
        if (_share is not null) _share.IsEnabled = canUseChart && _ended;
    }

    private async Task InsertAsync()
    {
        var frame = _shown;
        if (frame is null || _actions is null || _host.CaptureTarget() is not { Kind: "board", CanEdit: true } board) return;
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
        token.ThrowIfCancellationRequested();
        _feedback.Text = Loc.T(_actions.InsertPresentationImage(board, Title + ".png", png, width, height)
            ? "app.inkCast.insertedMedia" : "app.inkCast.boardChanged");
    }

    private void ShowData(bool visible)
    {
        _showingData = visible && _shown is not null;
        _samples.Visibility = _showingData ? Visibility.Visible : Visibility.Collapsed;
        _plot.Visibility = _showingData ? Visibility.Collapsed : Visibility.Visible;
        _samples.Content = _showingData ? BuildTable(_shown) : null;
        if (!_showingData) return;
        _samples.ChangeView(0, 0, null, disableAnimation: true);
        _frozen = true;
        if (!_ended) SetStatus();
    }

    private static Grid BuildTable(ExperimentFrame frame)
    {
        var table = new Grid { ColumnSpacing = 18, RowSpacing = 6, Padding = new Thickness(4, 0, 12, 8) };
        string[] headers = ExperimentTable.Headers(frame);
        for (int column = 0; column < headers.Length; column++)
            table.ColumnDefinitions.Add(new() { Width = GridLength.Auto, MinWidth = 72 });
        for (int row = 0; row <= frame.X.Length; row++)
        {
            table.RowDefinitions.Add(new() { Height = GridLength.Auto });
            for (int column = 0; column < headers.Length; column++)
            {
                double[] values = column == 0 ? frame.X : frame.Channels[column - 1].Values;
                var cell = new TextBlock
                {
                    Text = row == 0 ? headers[column] : values[row - 1].ToString("R", CultureInfo.CurrentCulture),
                    FontWeight = row == 0 ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                    IsTextSelectionEnabled = true,
                };
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, column);
                table.Children.Add(cell);
            }
        }
        return table;
    }

    private async Task ExportCsvAsync()
    {
        if (_shown is not { } frame) return;
        var token = _lifetime.Token;
        var picker = new FileSavePicker { SuggestedFileName = "experiment" };
        picker.FileTypeChoices.Add("CSV", new List<string> { ".csv" });
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var file = await picker.PickSaveFileAsync().AsTask(token);
        token.ThrowIfCancellationRequested();
        if (file is null) return;
        await ExperimentTable.SaveAsync(file, frame, token);
        if (!_closed && !token.IsCancellationRequested) _feedback.Text = Loc.T("app.presentation.csvSaved");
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
            canvas.DrawText(ExperimentTable.AxisName(channel.Name, channel.Unit), left, laneTop, color, label);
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
        canvas.DrawText(ExperimentTable.AxisName(frame.XName, frame.XUnit), left, plotBottom + 22, right - left, 24, foreground, label);
    }

    private static (double Min, double Max) Range(double[] values)
    {
        double min = values.Min(), max = values.Max();
        if (min != max) return (min, max);
        double padding = Math.Max(.01, Math.Abs(min) * .05);
        return (min - padding, max + padding);
    }

    private static string Format(double value) => value.ToString("G5", CultureInfo.CurrentCulture);
}
