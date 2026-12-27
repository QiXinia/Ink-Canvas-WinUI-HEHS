using System.Globalization;
using System.Numerics;
using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.UI;

namespace InkCanvas.Modules.AnalyticGeometry;

internal sealed class GeometryProbabilityView : UserControl, IDisposable
{
    private readonly ComboBox _distributions = new() { MinHeight = 40, DisplayMemberPath = nameof(DistributionDefinition.Label),
        HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = ProbabilityDistribution.Definitions };
    private readonly StackPanel _parameters = new() { Spacing = 5 };
    private readonly List<NumberBox> _inputs = new();
    private readonly SegmentedSelector _plotType = new(new[] { Loc.T("modules.geometry.probabilityView.densityMass"), Loc.T("modules.geometry.probabilityView.cumulativeProbability") });
    private readonly SegmentedSelector _interval = new(new[] { Loc.T("modules.geometry.probabilityView.leftTail"), Loc.T("modules.geometry.probabilityView.interval"), Loc.T("modules.geometry.probabilityView.rightTail") });
    private readonly NumberBox _lower = new() { Header = Loc.T("modules.geometry.probabilityView.lowerBound"), Value = -1, MinHeight = 40 };
    private readonly NumberBox _upper = new() { Header = Loc.T("modules.geometry.probabilityView.upperBound"), Value = 1, MinHeight = 40 };
    private readonly TextBlock _answer = new() { TextWrapping = TextWrapping.Wrap };
    private readonly CanvasControl _graph = new() { Height = 202, ManipulationMode = ManipulationModes.None };
    private readonly Button _insert = new() { Content = Loc.T("modules.geometry.probabilityView.insertChart"), MinHeight = 40 };
    private readonly GeometryStatisticsView _statistics;
    private bool _syncing;
    private uint? _pointer;
    private bool _dragLower;
    private double _min, _max;
    private (double X, double Y)[] _points = [];
    private double _height;
    private ProbabilityDistribution _model;
    private DistributionDefinition _cachedDefinition;
    private double[] _cachedParameters = [];
    private bool _cachedCumulative;
    private DistributionDefinition Definition => _distributions.SelectedItem as DistributionDefinition;

    public GeometryProbabilityView(Action<string> insert, Func<string, GeometryValue> evaluate)
    {
        _graph.Draw += Draw;
        _graph.PointerPressed += StartIntervalDrag;
        _graph.PointerMoved += (_, args) => { if (args.Pointer.PointerId == _pointer) UpdateIntervalDrag(args); };
        _graph.PointerReleased += (_, args) => { if (args.Pointer.PointerId == _pointer) { _pointer = null; _graph.ReleasePointerCapture(args.Pointer); } };
        _graph.PointerCaptureLost += (_, args) => { if (args.Pointer.PointerId == _pointer) _pointer = null; };
        AutomationProperties.SetName(_graph, Loc.T("modules.geometry.probabilityView.chartTitle"));
        AutomationProperties.SetName(_distributions, Loc.T("modules.geometry.probabilityView.distributionName"));
        var plot = new StackPanel { Spacing = 8, Children = { _distributions, _parameters, _plotType, _graph, _interval, _lower, _upper, _answer, _insert } };
        var distributions = new ScrollViewer { Content = plot, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        _statistics = new GeometryStatisticsView(evaluate, insert) { Visibility = Visibility.Collapsed };
        var tabs = new SegmentedSelector(new[] { Loc.T("modules.geometry.probabilityView.distribution"), Loc.T("modules.geometry.probabilityView.statisticalTests") });
        tabs.SelectionChanged += () =>
        {
            distributions.Visibility = tabs.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            _statistics.Visibility = tabs.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            UpdateValues();
        };
        var layout = new Grid { RowSpacing = 8 };
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(distributions, 1);
        Grid.SetRow(_statistics, 1);
        layout.Children.Add(tabs);
        layout.Children.Add(distributions);
        layout.Children.Add(_statistics);
        Content = layout;
        tabs.SelectedIndex = 0;
        _distributions.SelectionChanged += (_, _) => BuildParameters();
        _plotType.SelectionChanged += Refresh;
        _interval.SelectionChanged += Refresh;
        _lower.ValueChanged += (_, _) => Refresh();
        _upper.ValueChanged += (_, _) => Refresh();
        _insert.Click += (_, _) =>
        {
            if (Definition is not { } definition || _points.Length == 0) return;
            var parameters = _inputs.Select(input => ComputerAlgebra.Number(input.Value));
            insert(definition.Command + "(" + string.Join(',', parameters)
                + (definition.Discrete ? "," : ",x,") + (_plotType.SelectedIndex == 1 ? "true)" : "false)"));
        };
        _plotType.SelectedIndex = 0;
        _interval.SelectedIndex = 1;
        _distributions.SelectedIndex = 0;
        ActualThemeChanged += (_, _) => _graph.Invalidate();
    }

    internal void UpdateValues()
    {
        if (_statistics.Visibility == Visibility.Visible) _statistics.UpdateValues();
    }

    private void BuildParameters()
    {
        if (Definition is not { } definition) return;
        _syncing = true;
        _parameters.Children.Clear();
        _inputs.Clear();
        for (int index = 0; index < definition.Parameters.Length; index++)
        {
            var input = new NumberBox { Header = definition.Parameters[index], Value = definition.Defaults[index],
                MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
            input.ValueChanged += (_, _) => Refresh();
            _parameters.Children.Add(input);
            _inputs.Add(input);
        }
        var model = ProbabilityDistribution.Create(definition, definition.Defaults);
        _lower.Value = model.Quantile(.25);
        _upper.Value = model.Quantile(.75);
        _syncing = false;
        Refresh();
    }

    private void Refresh()
    {
        if (_syncing || Definition is not { } definition) return;
        _lower.Visibility = _interval.SelectedIndex == 0 ? Visibility.Collapsed : Visibility.Visible;
        _upper.Visibility = _interval.SelectedIndex == 2 ? Visibility.Collapsed : Visibility.Visible;
        try
        {
            var parameters = _inputs.Select(input => input.Value).ToArray();
            bool cumulative = _plotType.SelectedIndex == 1;
            if (_model is null || definition != _cachedDefinition || cumulative != _cachedCumulative
                || !parameters.AsSpan().SequenceEqual(_cachedParameters))
            {
                _model = ProbabilityDistribution.Create(definition, parameters);
                (_min, _max) = _model.PlotRange();
                int count = _model.IsDiscrete ? Math.Max(1, (int)Math.Min(400, _max - _min + 1)) : 192;
                double step = count > 1 ? (_max - _min) / (count - 1) : 0;
                _points = Enumerable.Range(0, count).Select(index =>
                {
                    double x = _min + index * step;
                    if (_model.IsDiscrete) x = Math.Round(x);
                    return (x, cumulative ? _model.Cumulative(x) : _model.Density(x));
                }).Where(point => double.IsFinite(point.Item2)).ToArray();
                _height = cumulative ? 1 : Math.Max(1e-12, _points.Select(point => point.Y).DefaultIfEmpty(1).Max());
                _cachedDefinition = definition;
                _cachedParameters = parameters;
                _cachedCumulative = cumulative;
            }
            double probability = _interval.SelectedIndex switch
            {
                0 => _model.Cumulative(_upper.Value),
                2 => 1 - _model.Below(_lower.Value),
                _ => _model.Interval(_lower.Value, _upper.Value),
            };
            _answer.Text = double.IsFinite(probability) ? "P = " + probability.ToString("G10", CultureInfo.CurrentCulture) : Loc.T("modules.geometry.probabilityView.invalidBounds");
            _insert.IsEnabled = _points.Length > 0;
        }
        catch (Exception error) when (error is FormatException or ArgumentException or ArithmeticException)
        {
            _model = null;
            _points = [];
            _answer.Text = Loc.T("modules.geometry.probabilityView.invalidParameters");
            _insert.IsEnabled = false;
        }
        _graph.Invalidate();
    }

    private const float LeftInset = 14, RightInset = 16, BottomInset = 27, TopInset = 16;
    private void Draw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (_points.Length == 0 || sender.ActualWidth <= LeftInset + RightInset) return;
        var draw = args.DrawingSession;
        float width = (float)sender.ActualWidth - LeftInset - RightInset;
        float bottom = (float)sender.ActualHeight - BottomInset;
        float height = bottom - TopInset;
        bool dark = ActualTheme == ElementTheme.Dark;
        var axis = dark ? Microsoft.UI.Colors.LightGray : Microsoft.UI.Colors.DimGray;
        var ink = dark ? Microsoft.UI.Colors.LightSkyBlue : Microsoft.UI.Colors.RoyalBlue;
        var shade = Color.FromArgb(67, ink.R, ink.G, ink.B);
        float X(double x) => LeftInset + (float)((x - _min) / (_max - _min)) * width;
        float Y(double y) => bottom - Math.Clamp((float)(y / _height), 0, 1) * height;
        bool InRange(double x) => (_interval.SelectedIndex == 0 || x >= _lower.Value) && (_interval.SelectedIndex == 2 || x <= _upper.Value);
        bool discrete = Definition.Discrete;
        bool cumulative = _plotType.SelectedIndex == 1;
        float barWidth = (float)Math.Clamp(width / Math.Max(1, _max - _min + 1) * .73, 1, 16);
        if (!discrete && !cumulative)
        {
            var selected = _points.Where(point => InRange(point.X)).ToArray();
            if (selected.Length > 1)
            {
                var polygon = new Vector2[selected.Length + 2];
                polygon[0] = new Vector2(X(selected[0].X), bottom);
                for (int index = 0; index < selected.Length; index++)
                    polygon[index + 1] = new Vector2(X(selected[index].X), Y(selected[index].Y));
                polygon[^1] = new Vector2(X(selected[^1].X), bottom);
                using var region = Microsoft.Graphics.Canvas.Geometry.CanvasGeometry.CreatePolygon(sender, polygon);
                draw.FillGeometry(region, shade);
            }
        }
        Vector2? previous = null;
        foreach (var point in _points)
        {
            var pixel = new Vector2(X(point.X), Y(point.Y));
            if (discrete && !cumulative)
                draw.FillRectangle(pixel.X - barWidth / 2, pixel.Y, barWidth, bottom - pixel.Y, InRange(point.X) ? ink : shade);
            else
            {
                if (previous is { } p)
                {
                    if (discrete)
                    {
                        draw.DrawLine(p.X, p.Y, pixel.X, p.Y, ink, 2);
                        draw.DrawLine(pixel.X, p.Y, pixel.X, pixel.Y, ink, 2);
                    }
                    else draw.DrawLine(p, pixel, ink, 2);
                }
                previous = pixel;
            }
        }
        draw.DrawLine(LeftInset, bottom, LeftInset + width, bottom, axis);
        DrawBound(_lower, _interval.SelectedIndex != 0);
        DrawBound(_upper, _interval.SelectedIndex != 2);
        draw.DrawText(_min.ToString("G4"), LeftInset, bottom + 3, axis);
        draw.DrawText(_max.ToString("G4"), Math.Max(LeftInset, width - 24), bottom + 3, axis);

        void DrawBound(NumberBox box, bool visible)
        {
            if (!visible || !double.IsFinite(box.Value) || box.Value < _min || box.Value > _max) return;
            float x = X(box.Value);
            draw.DrawLine(x, TopInset, x, bottom, ink, 1);
            draw.FillCircle(x, bottom, 5, ink);
        }
    }

    private void StartIntervalDrag(object sender, PointerRoutedEventArgs args)
    {
        if (_points.Length == 0 || _pointer.HasValue || !_graph.CapturePointer(args.Pointer)) return;
        var x = PointerValue(args);
        _dragLower = _interval.SelectedIndex == 2 || _interval.SelectedIndex == 1 && Math.Abs(x - _lower.Value) < Math.Abs(x - _upper.Value);
        _pointer = args.Pointer.PointerId;
        UpdateIntervalDrag(args);
    }

    private void UpdateIntervalDrag(PointerRoutedEventArgs args)
    {
        var value = PointerValue(args);
        if (Definition.Discrete) value = Math.Round(value);
        if (_dragLower) _lower.Value = _interval.SelectedIndex == 1 ? Math.Min(value, _upper.Value) : value;
        else _upper.Value = _interval.SelectedIndex == 1 ? Math.Max(value, _lower.Value) : value;
        args.Handled = true;
    }

    private double PointerValue(PointerRoutedEventArgs args)
    {
        double width = Math.Max(1, _graph.ActualWidth - LeftInset - RightInset);
        double position = (args.GetCurrentPoint(_graph).Position.X - LeftInset) / width;
        return _min + Math.Clamp(position, 0, 1) * (_max - _min);
    }

    public void Dispose()
    {
        _graph.Draw -= Draw;
        _graph.RemoveFromVisualTree();
    }
}
