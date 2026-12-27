using System.Globalization;
using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace InkCanvas.Modules.AnalyticGeometry;

internal sealed class GeometryFunctionTable : UserControl
{
    private sealed record Row(double X, double[] Values)
    {
        public override string ToString() => string.Join('\t', Values.Prepend(X).Select(value =>
            double.IsFinite(value) ? value.ToString("G10", CultureInfo.CurrentCulture) : Loc.T("modules.geometry.functionTable.undefined")));
    }
    private readonly ComboBox _function = new() { Header = Loc.T("modules.geometry.functionTable.function"), MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumberBox _minimum = Box(Loc.T("modules.geometry.functionTable.start"), -5), _maximum = Box(Loc.T("modules.geometry.functionTable.end"), 5), _step = Box(Loc.T("modules.geometry.functionTable.step"), 1);
    private readonly NumberBox _probe = Box(Loc.T("modules.geometry.functionTable.probeX"), 0);
    private readonly SegmentedSelector _mode = new(new[] { Loc.T("modules.geometry.functionTable.valueTable"), Loc.T("modules.geometry.functionTable.pointProbe"), Loc.T("modules.geometry.functionTable.interval") }, columns: 3);
    private readonly CheckBox _columns = new() { Content = Loc.T("modules.geometry.functionTable.derivativeCurvatureDifference") };
    private readonly CheckBox _projections = new() { Content = Loc.T("modules.geometry.functionTable.coordinateProjection") };
    private readonly CheckBox _tangent = new() { Content = Loc.T("modules.geometry.functionTable.tangent") };
    private readonly CheckBox _circle = new() { Content = Loc.T("modules.geometry.functionTable.osculatingCircle") };
    private readonly WrapPanel _pointOptions = new() { Spacing = 4 };
    private readonly TextBlock _header = new() { Padding = new Thickness(12, 0, 0, 0), FontFamily = new FontFamily("Consolas") };
    private readonly ListView _rows = new() { SelectionMode = ListViewSelectionMode.Single, FontFamily = new FontFamily("Consolas") };
    private readonly MenuFlyout _functionColumns = new();
    private readonly HashSet<string> _extraFunctions = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly Action<string> _status;
    private readonly Action<FunctionSample[], bool, bool, bool> _showProbe;
    private ConstructionSnapshot _state;
    private ConstructionEvaluation _evaluation;
    private CancellationTokenSource _request;
    private Row[] _result = [];
    private string[] _resultLabels = [];
    private FunctionSample[] _samples = [];
    private string _requestedLabel;
    private string[] _functionLabels = [];

    public GeometryFunctionTable(Action<string> status, Action<string> insert, Action<FunctionSample[], bool, bool, bool> showProbe)
    {
        _status = status;
        _showProbe = showProbe;
        var layout = new Grid { RowSpacing = 6 };
        for (int index = 0; index < 6; index++) layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(_function);
        Grid.SetRow(_mode, 1);
        layout.Children.Add(_mode);
        var settings = new Grid { ColumnSpacing = 4 };
        foreach (var box in new[] { _minimum, _maximum, _step })
        {
            Grid.SetColumn(box, settings.Children.Count);
            settings.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            settings.Children.Add(box);
            box.ValueChanged += (_, _) => Schedule();
        }
        Grid.SetRow(settings, 2);
        layout.Children.Add(settings);
        Grid.SetRow(_pointOptions, 3);
        _probe.Width = 120;
        _pointOptions.Children.Add(_probe);
        foreach (var option in new[] { _columns, _projections, _tangent, _circle })
        {
            _pointOptions.Children.Add(option);
            option.MinHeight = 36;
            option.Checked += (_, _) => RefreshProbe();
            option.Unchecked += (_, _) => RefreshProbe();
        }
        _projections.IsChecked = true;
        _pointOptions.Visibility = Visibility.Collapsed;
        layout.Children.Add(_pointOptions);
        var actions = new WrapPanel { Spacing = 4 };
        var copy = new Button { Content = Loc.T("modules.geometry.functionTable.copyTable"), MinHeight = 40 };
        copy.Click += (_, _) =>
        {
            if (_result.Length == 0) return;
            var data = new DataPackage();
            data.SetText(Header(_resultLabels) + Environment.NewLine + string.Join(Environment.NewLine, _result.Select(row =>
                string.Join('\t', row.Values.Prepend(row.X).Select(value => double.IsFinite(value) ? value.ToString("G15", CultureInfo.InvariantCulture) : "")))));
            Clipboard.SetContent(data);
            _status(Loc.T("modules.geometry.functionTable.copiedValues"));
        };
        var add = new Button { Content = Loc.T("modules.geometry.functionTable.generatePointList"), MinHeight = 40 };
        add.Click += (_, _) =>
        {
            if (_result.Length == 0 || _function.SelectedItem is not string label) return;
            insert($"FunctionPoints({label},{ComputerAlgebra.Number(_minimum.Value)},{ComputerAlgebra.Number(_maximum.Value)},{ComputerAlgebra.Number(_step.Value)})");
        };
        actions.Children.Add(copy);
        actions.Children.Add(add);
        var columns = new Button { Content = Loc.T("modules.geometry.functionTable.showColumns"), MinHeight = 40, Flyout = _functionColumns };
        _functionColumns.Opening += (_, _) =>
        {
            _functionColumns.Items.Clear();
            foreach (string label in _functionLabels)
            {
                bool primary = Equals(label, _function.SelectedItem);
                var item = new ToggleMenuFlyoutItem { Text = label + "(x)", IsChecked = primary || _extraFunctions.Contains(label), IsEnabled = !primary };
                item.Click += (_, _) =>
                {
                    if (item.IsChecked) _extraFunctions.Add(label); else _extraFunctions.Remove(label);
                    Schedule();
                };
                _functionColumns.Items.Add(item);
            }
        };
        actions.Children.Add(columns);
        Grid.SetRow(actions, 4);
        layout.Children.Add(actions);
        _header.TextWrapping = TextWrapping.Wrap;
        Grid.SetRow(_header, 5);
        layout.Children.Add(_header);
        Grid.SetRow(_rows, 6);
        ScrollViewer.SetHorizontalScrollBarVisibility(_rows, ScrollBarVisibility.Auto);
        AutomationProperties.SetName(_rows, Loc.T("modules.geometry.functionTable.tableTitle"));
        layout.Children.Add(_rows);
        Content = layout;
        _mode.SelectedIndex = 0;
        _mode.SelectionChanged += () =>
        {
            actions.Visibility = _mode.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            _pointOptions.Visibility = _mode.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            _minimum.IsEnabled = _maximum.IsEnabled = _mode.SelectedIndex != 1;
            _step.IsEnabled = _mode.SelectedIndex != 2;
            _showProbe([], false, false, false);
            Schedule();
        };
        _probe.ValueChanged += (_, _) => Schedule();
        _function.SelectionChanged += (_, _) =>
        {
            if (_function.SelectedItem is string label) _extraFunctions.Remove(label);
            Schedule();
        };
        _refresh.Tick += (_, _) => { _refresh.Stop(); _ = CalculateAsync(); };
        Unloaded += (_, _) => Stop();
    }

    private static NumberBox Box(string header, double value) => new()
    {
        Header = header, Value = value, MinHeight = 40, ValidationMode = NumberBoxValidationMode.Disabled,
    };

    internal void Update(ConstructionSnapshot state, ConstructionEvaluation evaluation, string label = null)
    {
        if (label is not null) _requestedLabel = label;
        if (evaluation is null) return;
        var selected = _requestedLabel ?? _function.SelectedItem as string;
        var functions = state.Objects.Where(item => evaluation.Values.GetValueOrDefault(item.Label)?.Kind == GeometryKind.Function)
            .Select(item => item.Label).ToArray();
        if (!functions.SequenceEqual(_functionLabels))
        {
            _functionLabels = functions;
            _extraFunctions.IntersectWith(functions);
            _function.ItemsSource = functions;
        }
        _function.SelectedItem = selected is not null && functions.Contains(selected) ? selected : functions.FirstOrDefault();
        if (functions.Contains(_requestedLabel)) _requestedLabel = null;
        if (!ReferenceEquals(_evaluation, evaluation) || !ReferenceEquals(_state, state))
        {
            _state = state;
            _evaluation = evaluation;
            Schedule();
        }
    }

    internal void Resume() => Schedule();

    private void Schedule()
    {
        _result = [];
        _resultLabels = [];
        _samples = [];
        _request?.Cancel();
        if (!_refresh.IsEnabled) _refresh.Start();
    }

    private async Task CalculateAsync()
    {
        if (_function.SelectedItem is not string label || _evaluation is null)
        {
            _rows.ItemsSource = null;
            _header.Text = Loc.T("modules.geometry.functionTable.createFunctionFirst");
            _showProbe([], false, false, false);
            return;
        }
        double first = _minimum.Value, last = _maximum.Value, step = _step.Value, probe = _probe.Value;
        int mode = _mode.SelectedIndex;
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        _request = request;
        var state = _state; var evaluation = _evaluation;
        try
        {
            if (mode == 1)
            {
                if (!double.IsFinite(probe) || !double.IsFinite(step) || step <= 0)
                    throw new FormatException(Loc.T("modules.geometry.functionTable.invalidProbe"));
                var arguments = Enumerable.Range(-4, 9).Select(index => probe + index * step).ToArray();
                var samples = await Task.Run(() => ConstructionKernel.InspectFunction(state, evaluation, label, arguments, request.Token), request.Token);
                if (!ReferenceEquals(request, _request) || request.IsCancellationRequested) return;
                _samples = samples;
                RefreshProbe();
                return;
            }
            if (mode == 2)
            {
                var interval = await Task.Run(() => ConstructionKernel.InspectFunctionInterval(state, evaluation, label, first, last, request.Token), request.Token);
                if (!ReferenceEquals(request, _request) || request.IsCancellationRequested) return;
                _header.Text = Loc.T("modules.geometry.functionTable.intervalHeader") + label;
                _rows.ItemsSource = new[]
                {
                    Loc.T("modules.geometry.functionTable.minimum", Format(interval.Minimum.X), Format(interval.Minimum.Y)),
                    Loc.T("modules.geometry.functionTable.maximum", Format(interval.Maximum.X), Format(interval.Maximum.Y)),
                    Loc.T("modules.geometry.functionTable.zeros") + (interval.Roots.Count == 0 ? Loc.T("modules.geometry.functionTable.notDetected") : string.Join("、", interval.Roots.Select(Format))),
                    Loc.T("modules.geometry.functionTable.integral") + Format(interval.Integral),
                    Loc.T("modules.geometry.functionTable.area") + Format(interval.Area),
                    Loc.T("modules.geometry.functionTable.mean") + Format(interval.Mean),
                    Loc.T("modules.geometry.functionTable.arcLength") + Format(interval.Length),
                };
                return;
            }
            var labels = _functionLabels.Where(name => !Equals(name, label) && _extraFunctions.Contains(name)).Prepend(label).ToArray();
            var rows = await Task.Run(() =>
            {
                var xs = ConstructionKernel.FunctionTableArguments(first, last, step).ToArray();
                if ((long)xs.Length * labels.Length > 100_000)
                    throw new FormatException(Loc.T("modules.geometry.functionTable.tooManyValues"));
                var values = labels.Select(name => ConstructionKernel.FunctionValues(state, evaluation, name, xs, request.Token)).ToArray();
                return xs.Select((x, index) => new Row(x, values.Select(column => column[index]).ToArray())).ToArray();
            }, request.Token);
            if (!ReferenceEquals(request, _request) || request.IsCancellationRequested) return;
            _result = rows;
            _resultLabels = labels;
            _rows.ItemsSource = rows;
            _header.Text = Header(labels);
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(request, _request))
            {
                _rows.ItemsSource = null;
                _showProbe([], false, false, false);
                _header.Text = Loc.T("modules.geometry.functionTable.timeout");
            }
        }
        catch (Exception error)
        {
            if (ReferenceEquals(request, _request))
            {
                _rows.ItemsSource = null;
                _showProbe([], false, false, false);
                _header.Text = error.GetBaseException().Message;
            }
        }
        finally { if (ReferenceEquals(request, _request)) _request = null; }
    }

    internal void SetProbe(double x)
    {
        if (_mode.SelectedIndex == 1 && double.IsFinite(x)) _probe.Value = x;
    }

    internal void OpenInspector() => _mode.SelectedIndex = 1;
    internal void OpenTable() => _mode.SelectedIndex = 0;

    private static string Header(IEnumerable<string> labels) => string.Join('\t', labels.Select(label => label + "(x)").Prepend("x"));

    private static string Format(double value) => double.IsFinite(value) ? value.ToString("G8", CultureInfo.CurrentCulture) : Loc.T("modules.geometry.functionTable.undefined");

    private void RefreshProbe()
    {
        if (_mode.SelectedIndex != 1 || _samples.Length == 0) return;
        bool detailed = _columns.IsChecked == true;
        _header.Text = detailed ? "x    y    f′(x)    f″(x)    κ    Δy" : "x    y";
        _rows.ItemsSource = _samples.Select((sample, index) =>
        {
            var text = Format(sample.X) + "    " + Format(sample.Y);
            if (!detailed) return text;
            return text + "    " + string.Join("    ", Format(sample.Slope), Format(sample.SecondDerivative),
                Format(Math.Abs(sample.Curvature)), index == 0 ? "—" : Format(sample.Y - _samples[index - 1].Y));
        }).ToArray();
        _rows.SelectedIndex = _samples.Length / 2;
        _showProbe(_samples, _projections.IsChecked == true, _tangent.IsChecked == true, _circle.IsChecked == true);
    }

    internal void RefreshOverlay()
    {
        if (_mode.SelectedIndex == 1 && _samples.Length > 0)
            _showProbe(_samples, _projections.IsChecked == true, _tangent.IsChecked == true, _circle.IsChecked == true);
    }

    internal void Stop()
    {
        _refresh.Stop();
        _request?.Cancel();
        _request = null;
        _samples = [];
        _showProbe([], false, false, false);
    }
}
