using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using InkCanvas.Controls.Controls;
using InkCanvas.Controls.Theming;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Presentation;
using InkCanvas.Host.Contracts;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.System;
using WinRT.Interop;

namespace InkCanvas.Modules.InkCast;

internal sealed class ExperimentPresentationWindow : Window
{
    private enum ChartView { Plot, Data, Statistics }
    private readonly ICanvasToolsHost _host;
    private readonly IInkCastBoardChartHost _charts;
    private readonly BoardExperimentChartHandle _boardChart;
    private readonly ExperimentPlotModel _plotModel = new();
    private readonly CanvasControl _plot = new() { IsHitTestVisible = false, ClearColor = Microsoft.UI.Colors.Transparent };
    private readonly UserControl _chartInput = new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch, IsTabStop = false,
    };
    private readonly ScrollViewer _chartViewport = new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollMode = ScrollMode.Enabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };
    private readonly TextBlock _heading = new() { FontSize = 22, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ScrollViewer _headerViewport = new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollMode = ScrollMode.Enabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };
    private readonly TextBlock _rangeReadout = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _feedback = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ScrollViewer _samples = new()
    {
        HorizontalScrollMode = ScrollMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed,
    };
    private readonly Button _freeze, _insert, _disconnect, _share, _viewData, _exportCsv, _fullScreen, _statistics, _update;
    private readonly Button _zoomIn, _zoomOut, _resetRange;
    private readonly Button _previousRows, _nextRows;
    private readonly TextBlock _rowReadout = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly WrapPanel _rowCommands = new() { Spacing = 8, Visibility = Visibility.Collapsed };
    private const int TablePageSize = 256;
    private int _firstRow;
    private readonly CancellationTokenSource _lifetime = new();
    private ExperimentFrame _latest, _shown;
    private bool _frozen, _ended, _closed, _busy;
    private ChartView _view;
    private bool _pinnedSample;
    private double? _hoverFraction;

    internal ExperimentPresentationWindow(ICanvasToolsHost host, Action disconnect,
        Func<ExperimentFrame, CancellationToken, Task> share = null, BoardExperimentChartHandle boardChart = null)
    {
        _host = host;
        _charts = host as IInkCastBoardChartHost;
        _boardChart = boardChart;
        Title = Loc.T(boardChart is not null ? "app.presentation.savedChart" : "app.presentation.lab");
        _heading.Text = Title;
        var controls = new WrapPanel { Spacing = 8 };
        if (boardChart is null)
        {
            _freeze = Add("modules.other.visualizer.toolbar.freeze", () =>
            {
                _frozen = !_frozen;
                if (!_frozen)
                {
                    ShowView(ChartView.Plot);
                    Display(_latest);
                }
                SetStatus();
                return Task.CompletedTask;
            });
        }
        _insert = Add("app.construction.insertBoard", () => WriteChartAsync(replace: false));
        _viewData = Add("app.presentation.viewSamples", () => ToggleView(ChartView.Data));
        _exportCsv = Add("app.presentation.exportCsv", ExportCsvAsync);
        _statistics = Add("app.presentation.chartStatistics", () => ToggleView(ChartView.Statistics));
        if (boardChart is not null) _update = Add("app.presentation.updateBoardChart", () => WriteChartAsync(replace: true));
        _fullScreen = new Button { MinHeight = 44 };
        controls.Children.Add(_fullScreen);
        if (boardChart is null && disconnect is not null)
        {
            _disconnect = new Button { Content = Loc.T("controls.desktopMcp.disconnect"), MinHeight = 44 };
            _disconnect.Click += (_, _) => disconnect();
            controls.Children.Add(_disconnect);
        }
        if (boardChart is null && share is not null) _share = Add("app.presentation.cloudShareLab", () => share(_shown, _lifetime.Token));
        _previousRows = new Button { Content = Loc.T("board.toolbar.previousPage"), MinHeight = 44 };
        _nextRows = new Button { Content = Loc.T("board.toolbar.nextPage"), MinHeight = 44 };
        _previousRows.Click += (_, _) => { _firstRow -= TablePageSize; ShowTablePage(); };
        _nextRows.Click += (_, _) => { _firstRow += TablePageSize; ShowTablePage(); };
        _rowCommands.Children.Add(_previousRows);
        _rowCommands.Children.Add(_rowReadout);
        _rowCommands.Children.Add(_nextRows);
        var chartControls = new WrapPanel { Spacing = 8 };
        _zoomIn = AddChartCommand(Glyphs.ZoomIn, "app.presentation.chartZoomIn", () => ZoomPlot(true));
        _zoomOut = AddChartCommand(Glyphs.ZoomOut, "app.presentation.chartZoomOut", () => ZoomPlot(false));
        _resetRange = AddChartCommand(Glyphs.FitWidth, "app.presentation.chartResetRange", ResetRange);

        var layout = new Grid { Padding = new Thickness(18), RowSpacing = 12 };
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _headerViewport.Content = new StackPanel { Spacing = 8, Children = { _heading, controls, chartControls, _summary } };
        layout.Children.Add(_headerViewport);
        _chartInput.Content = new Border { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Child = _plot };
        _chartViewport.Content = _chartInput;
        Grid.SetRow(_chartViewport, 1);
        Grid.SetRow(_samples, 1);
        var footer = new StackPanel { Spacing = 4, Children = { _rowCommands, _rangeReadout, _status, _feedback } };
        void UpdateHeaderHeight()
        {
            // Leave at least half the space above the status area for the plot or sample table.
            double available = layout.ActualHeight - footer.ActualHeight - layout.Padding.Top - layout.Padding.Bottom - 2 * layout.RowSpacing;
            _headerViewport.MaxHeight = Math.Max(0, available / 2);
        }
        layout.SizeChanged += (_, _) => UpdateHeaderHeight();
        footer.SizeChanged += (_, _) => UpdateHeaderHeight();
        Grid.SetRow(footer, 2);
        layout.Children.Add(_chartViewport);
        layout.Children.Add(_samples);
        layout.Children.Add(footer);
        AutomationProperties.SetLiveSetting(_status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_feedback, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        AutomationProperties.SetName(_chartInput, Title);
        AutomationProperties.SetHelpText(_chartInput, Loc.T("app.presentation.chartKeyboard"));
        AutomationProperties.SetLiveSetting(_summary, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        _plot.Draw += (_, args) => ExperimentPlot.Draw(args.DrawingSession, _plotModel, (float)_plot.ActualWidth,
            (float)_plot.ActualHeight, _plot.ActualTheme == ElementTheme.Dark, includeTitle: false);
        _chartViewport.SizeChanged += (_, _) => UpdatePlotHeight();
        _chartInput.PointerEntered += PlotPointerMoved;
        _chartInput.PointerMoved += PlotPointerMoved;
        _chartInput.PointerExited += (_, _) => ClearHover();
        _chartInput.Tapped += (_, args) =>
        {
            if (!InspectAt(args.GetPosition(_chartInput), pin: true)) return;
            _chartInput.Focus(FocusState.Pointer);
            args.Handled = true;
        };
        _chartInput.PointerWheelChanged += PlotWheelChanged;
        _chartInput.KeyDown += PlotKeyDown;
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
            _plotModel.Clear();
            _samples.Content = null;
            disconnect?.Invoke();
        };
        if (boardChart is not null)
        {
            _ended = true;
            Display(boardChart.Chart.Samples);
        }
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

        Button AddChartCommand(string glyph, string key, Action action)
        {
            var button = new TouchIconButton { Glyph = glyph, Label = Loc.T(key), MinWidth = 60, MinHeight = 44 };
            AutomationProperties.SetName(button, button.Label);
            button.Click += (_, _) => action();
            chartControls.Children.Add(button);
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
            _plotModel.Clear();
            _frozen = false;
            _pinnedSample = false;
            _hoverFraction = null;
            _heading.Text = Title;
            _summary.Text = _rangeReadout.Text = _feedback.Text = "";
            ShowView(ChartView.Plot);
            _headerViewport.ChangeView(null, 0, null, disableAnimation: true);
            _chartViewport.ChangeView(null, 0, null, disableAnimation: true);
            UpdatePlotHeight();
            _plot.Invalidate();
        }
        _status.Text = Loc.T(status);
        Refresh();
    }

    private void Display(ExperimentFrame frame)
    {
        _shown = frame;
        _pinnedSample = false;
        _plotModel.Show(frame);
        if (_hoverFraction is { } fraction) _plotModel.SelectAt(fraction);
        _heading.Text = frame.Title;
        UpdatePlotHeight();
        UpdateReadouts();
        _plot.Invalidate();
    }

    private void SetStatus()
    {
        var text = Loc.T(_boardChart is not null ? "app.presentation.savedChart" : _frozen ? "app.presentation.labFrozen" : _latest is null ? "app.presentation.noData" :
            _latest.Running ? "app.presentation.labRunning" : "app.presentation.labPaused");
        if (_status.Text != text) _status.Text = text;
    }

    private void Refresh()
    {
        if (_closed) return;
        if (_freeze is not null)
        {
            _freeze.Content = Loc.T(_frozen ? "modules.other.visualizer.toolbar.resumeLive" : "modules.other.visualizer.toolbar.freeze");
            _freeze.IsEnabled = _shown is not null && !_busy && !_ended;
        }
        bool canUseChart = _shown is not null && !_busy;
        _insert.IsEnabled = canUseChart && _charts is not null && _host.CaptureTarget() is { Kind: "board", CanEdit: true };
        if (_update is not null) _update.IsEnabled = canUseChart && _boardChart.Update is not null;
        _viewData.Content = Loc.T(_view == ChartView.Data ? "app.presentation.viewChart" : "app.presentation.viewSamples");
        _statistics.Content = Loc.T(_view == ChartView.Statistics ? "app.presentation.viewChart" : "app.presentation.chartStatistics");
        _viewData.IsEnabled = _exportCsv.IsEnabled = _statistics.IsEnabled = canUseChart;
        bool canInspect = _shown is not null && _view == ChartView.Plot;
        _chartInput.IsTabStop = canInspect;
        _zoomIn.IsEnabled = canInspect && _plotModel.CanZoomIn && !_busy;
        _zoomOut.IsEnabled = _resetRange.IsEnabled = canInspect && _plotModel.IsZoomed && !_busy;
        foreach (Button button in new[] { _zoomIn, _zoomOut, _resetRange })
            button.Visibility = _view == ChartView.Plot ? Visibility.Visible : Visibility.Collapsed;
        if (_disconnect is not null) _disconnect.IsEnabled = !_ended;
        if (_share is not null) _share.IsEnabled = canUseChart && _ended;
    }

    private async Task WriteChartAsync(bool replace)
    {
        var frame = _shown;
        if (frame is null) return;
        var board = replace ? null : _host.CaptureTarget();
        if (!replace && (_charts is null || board is not { Kind: "board", CanEdit: true })) return;
        if (replace && _boardChart?.Update is null) return;
        string metadata = _boardChart?.Metadata ?? new ExperimentChartMetadata(frame).Encode();
        var token = _lifetime.Token;
        const int width = 960;
        int height = 150 + 105 * frame.Channels.Length;
        var snapshot = new ExperimentPlotModel();
        snapshot.Show(frame);
        using var target = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), width, height, 96);
        using (var draw = target.CreateDrawingSession())
        {
            draw.Clear(Microsoft.UI.Colors.White);
            ExperimentPlot.Draw(draw, snapshot, width, height, dark: false, includeTitle: true);
        }
        using var memory = new InMemoryRandomAccessStream();
        await target.SaveAsync(memory, CanvasBitmapFileFormat.Png).AsTask(token);
        memory.Seek(0);
        using var stream = memory.AsStreamForRead();
        byte[] png = new byte[checked((int)memory.Size)];
        await stream.ReadExactlyAsync(png, token);
        token.ThrowIfCancellationRequested();
        bool changed = replace ? _boardChart.Update(png, metadata) : _charts.InsertBoardChart(board, Title + ".png", png, width, height, metadata);
        _feedback.Text = Loc.T(changed ? replace ? "app.presentation.boardChartUpdated" : "app.inkCast.insertedMedia"
            : "app.presentation.boardChartChanged");
    }

    private Task ToggleView(ChartView view)
    {
        ShowView(_view == view ? ChartView.Plot : view);
        return Task.CompletedTask;
    }

    private void ShowView(ChartView view)
    {
        _view = _shown is null ? ChartView.Plot : view;
        bool plotting = _view == ChartView.Plot;
        _samples.Visibility = plotting ? Visibility.Collapsed : Visibility.Visible;
        _chartViewport.Visibility = plotting ? Visibility.Visible : Visibility.Collapsed;
        _firstRow = 0;
        if (_view == ChartView.Data) ShowTablePage();
        else
        {
            _rowCommands.Visibility = Visibility.Collapsed;
            _rowReadout.Text = "";
            _samples.Content = plotting ? null : BuildStatistics(_shown);
        }
        UpdateReadouts();
        if (plotting) return;
        _samples.ChangeView(0, 0, null, disableAnimation: true);
        FreezeForInspection();
    }

    private void ShowTablePage()
    {
        if (_view != ChartView.Data || _shown is not { } frame) return;
        int remaining = frame.X.Length - _firstRow;
        int count = Math.Min(TablePageSize, remaining);
        _samples.Content = BuildTable(frame, _firstRow, count);
        _samples.ChangeView(0, 0, null, disableAnimation: true);
        _rowCommands.Visibility = frame.X.Length > TablePageSize ? Visibility.Visible : Visibility.Collapsed;
        _rowReadout.Text = Loc.T("app.presentation.chartDataRows", _firstRow + 1, _firstRow + count, frame.X.Length);
        _previousRows.IsEnabled = _firstRow > 0;
        _nextRows.IsEnabled = remaining > TablePageSize;
    }

    private static StackPanel BuildStatistics(ExperimentFrame frame)
    {
        var panel = new StackPanel { Spacing = 12, Children =
        {
            new TextBlock { Text = Loc.T("app.presentation.chartStatsTitle"), FontSize = 18, TextWrapping = TextWrapping.Wrap },
        } };
        foreach (var summary in ExperimentTable.Statistics(frame))
        {
            var channel = new StackPanel { Spacing = 2, Children =
            {
                new TextBlock { Text = summary.Label, TextWrapping = TextWrapping.Wrap, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                new TextBlock { Text = Loc.T("app.presentation.chartStatsValues", summary.Min.ToString("G8"),
                    summary.Max.ToString("G8"), summary.Mean.ToString("G8")), TextWrapping = TextWrapping.Wrap },
            } };
            panel.Children.Add(channel);
        }
        return panel;
    }

    private void UpdatePlotHeight()
    {
        double height = Math.Max(_chartViewport.ActualHeight, ExperimentPlot.MinimumHeight(_shown?.Channels.Length ?? 1));
        if (_plot.Height != height) _plot.Height = height;
    }

    private void UpdateReadouts(bool announce = false)
    {
        if (_shown is not { } frame) return;
        int selected = _plotModel.Selected;
        if (selected >= 0)
        {
            var values = new List<string>
            {
                Loc.T("app.presentation.chartSample", selected + 1, frame.X.Length),
                Reading(frame.XName, frame.X[selected], frame.XUnit),
            };
            values.AddRange(frame.Channels.Select(channel => Reading(channel.Name, channel.Values[selected], channel.Unit)));
            _summary.Text = string.Join("   ·   ", values);
            if (announce)
            {
                _summary.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 1 });
                Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.FromElement(_summary)
                    ?.RaiseAutomationEvent(Microsoft.UI.Xaml.Automation.Peers.AutomationEvents.LiveRegionChanged);
            }
        }
        else _summary.Text = string.Join("   ·   ", frame.Channels.Select(channel => Reading(channel.Name, channel.Values[^1], channel.Unit)));
        int visible = _view == ChartView.Plot ? _plotModel.Visible.Length : frame.X.Length;
        _rangeReadout.Text = Loc.T("app.presentation.chartRange", visible, frame.X.Length);
    }

    private static string Reading(string name, double value, string unit) =>
        $"{name} {value.ToString("R", CultureInfo.CurrentCulture)} {unit}".TrimEnd();

    private void FreezeForInspection()
    {
        if (_ended || _frozen) return;
        _frozen = true;
        SetStatus();
    }

    private void PlotPointerMoved(object sender, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(_chartInput);
        if (point.PointerDeviceType == PointerDeviceType.Mouse && !_pinnedSample && !InspectAt(point.Position, pin: false))
            ClearHover();
    }

    private bool InspectAt(Point point, bool pin)
    {
        var bounds = ExperimentPlot.Bounds((float)_plot.ActualWidth, (float)_plot.ActualHeight);
        if (_closed || _shown is null || _view != ChartView.Plot || bounds.Width == 0 || !bounds.Contains(point)) return false;
        double fraction = (point.X - bounds.Left) / bounds.Width;
        bool changed = _plotModel.SelectAt(fraction);
        _hoverFraction = pin ? null : fraction;
        if (pin)
        {
            _pinnedSample = true;
            FreezeForInspection();
            Refresh();
        }
        if (changed || pin)
        {
            UpdateReadouts(announce: pin);
            _plot.Invalidate();
        }
        return true;
    }

    private void ClearHover()
    {
        _hoverFraction = null;
        if (_pinnedSample || !_plotModel.ClearSelection()) return;
        UpdateReadouts();
        _plot.Invalidate();
    }

    private void PlotWheelChanged(object sender, PointerRoutedEventArgs args)
    {
        if ((args.KeyModifiers & VirtualKeyModifiers.Control) == 0) return;
        var point = args.GetCurrentPoint(_chartInput);
        int delta = point.Properties.MouseWheelDelta;
        if (delta == 0 || (delta > 0 ? !_plotModel.CanZoomIn : !_plotModel.IsZoomed)
            || !InspectAt(point.Position, pin: true)) return;
        ZoomPlot(delta > 0);
        args.Handled = true;
    }

    private void PlotKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (!args.Handled && HandlePlotKey(args.Key)) args.Handled = true;
    }

    private bool HandlePlotKey(VirtualKey key)
    {
        if (_closed || _shown is null || _view != ChartView.Plot) return false;
        switch (key)
        {
            case VirtualKey.Left:
            case VirtualKey.Right:
                _plotModel.Step(key == VirtualKey.Left ? -1 : 1);
                break;
            case VirtualKey.Home:
            case VirtualKey.End:
                _plotModel.SelectEdge(last: key == VirtualKey.End);
                break;
            case VirtualKey.Add:
            case (VirtualKey)0xbb: // The main keyboard's plus key.
                ZoomPlot(true);
                return true;
            case VirtualKey.Subtract:
            case (VirtualKey)0xbd: // The main keyboard's minus key.
                ZoomPlot(false);
                return true;
            case VirtualKey.Number0:
            case VirtualKey.NumberPad0:
                ResetRange();
                return true;
            default:
                return false;
        }
        _pinnedSample = true;
        _hoverFraction = null;
        FreezeForInspection();
        UpdateReadouts(announce: true);
        _plot.Invalidate();
        Refresh();
        return true;
    }

    private void ZoomPlot(bool inward)
    {
        if (_view != ChartView.Plot || !_plotModel.Zoom(inward)) return;
        _pinnedSample = _plotModel.Selected >= 0;
        _hoverFraction = null;
        FreezeForInspection();
        UpdateReadouts();
        _plot.Invalidate();
        Refresh();
    }

    private void ResetRange()
    {
        if (!_plotModel.IsZoomed) return;
        _plotModel.Restore();
        UpdateReadouts();
        _plot.Invalidate();
        Refresh();
    }

    private static Grid BuildTable(ExperimentFrame frame, int first, int count)
    {
        var table = new Grid { ColumnSpacing = 18, RowSpacing = 6, Padding = new Thickness(4, 0, 12, 8) };
        string[] headers = ExperimentTable.Headers(frame);
        for (int column = 0; column < headers.Length; column++)
            table.ColumnDefinitions.Add(new() { Width = GridLength.Auto, MinWidth = 72 });
        for (int row = 0; row <= count; row++)
        {
            table.RowDefinitions.Add(new() { Height = GridLength.Auto });
            for (int column = 0; column < headers.Length; column++)
            {
                double[] values = column == 0 ? frame.X : frame.Channels[column - 1].Values;
                var cell = new TextBlock
                {
                    Text = row == 0 ? headers[column] : values[first + row - 1].ToString("R", CultureInfo.CurrentCulture),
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

}
