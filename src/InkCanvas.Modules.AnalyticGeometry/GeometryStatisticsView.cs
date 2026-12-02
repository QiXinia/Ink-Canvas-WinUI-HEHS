using System.Globalization;
using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.AnalyticGeometry.Construction;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace InkCanvas.Modules.AnalyticGeometry;

internal sealed class GeometryStatisticsView : UserControl
{
    private sealed record Method(string Name, string Command, string[] Fields, bool Estimate = false, bool Pooled = false,
        bool HasTail = true);
    private static readonly string[] OneMean = ["样本均值", "标准差", "样本量"];
    private static readonly string[] TwoMeans = ["均值 1", "标准差 1", "样本量 1", "均值 2", "标准差 2", "样本量 2"];
    private static readonly string[] TwoProportions = ["比例 1", "样本量 1", "比例 2", "样本量 2"];
    private static readonly Method[] Methods =
    [
        new("单样本均值 t 检验", "TTest", [..OneMean, "原假设均值"]),
        new("双样本均值 t 检验", "TTest2", TwoMeans, Pooled: true),
        new("配对 t 检验", "TTestPaired", ["样本列表 1", "样本列表 2"]),
        new("单样本均值 Z 检验", "ZMeanTest", [..OneMean, "原假设均值"]),
        new("双样本均值 Z 检验", "ZMean2Test", TwoMeans),
        new("单样本比例 Z 检验", "ZProportionTest", ["样本比例", "样本量", "原假设比例"]),
        new("双样本比例 Z 检验", "ZProportion2Test", TwoProportions),
        new("单样本均值 t 区间", "TMeanEstimate", OneMean, Estimate: true),
        new("双样本均值 t 区间", "TMean2Estimate", TwoMeans, Estimate: true, Pooled: true),
        new("单样本均值 Z 区间", "ZMeanEstimate", OneMean, Estimate: true),
        new("双样本均值 Z 区间", "ZMean2Estimate", TwoMeans, Estimate: true),
        new("单样本比例 Z 区间", "ZProportionEstimate", ["样本比例", "样本量"], Estimate: true),
        new("双样本比例 Z 区间", "ZProportion2Estimate", TwoProportions, Estimate: true),
        new("卡方独立性检验", "ChiSquaredTest", ["观测频数矩阵"], HasTail: false),
        new("卡方拟合优度检验", "ChiSquaredTest", ["观测频数列表", "期望频数列表"], HasTail: false),
        new("单因素方差分析", "ANOVA", ["样本列表组"], HasTail: false),
    ];

    private readonly ComboBox _method = new() { ItemsSource = Methods, DisplayMemberPath = nameof(Method.Name),
        HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 40 };
    private readonly StackPanel _fields = new() { Spacing = 6 };
    private readonly ComboBox _tail = new() { Header = "备择假设", ItemsSource = new[] { "≠", "<", ">" }, SelectedIndex = 0, MinHeight = 40 };
    private readonly CheckBox _pooled = new() { Content = "假定方差相等", MinHeight = 40 };
    private readonly NumberBox _confidence = new() { Header = "置信水平", Value = .95, MinHeight = 40 };
    private readonly TextBlock _answer = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _insert = new() { Content = "将结果插入代数视图", MinHeight = 40, IsEnabled = false };
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Func<string, GeometryValue> _evaluate;
    private string _expression;

    public GeometryStatisticsView(Func<string, GeometryValue> evaluate, Action<string> insert)
    {
        _evaluate = evaluate;
        AutomationProperties.SetName(_method, "统计方法");
        AutomationProperties.SetName(_answer, "统计结果");
        Content = new ScrollViewer { Content = new StackPanel { Spacing = 8, Children =
            { _method, _fields, _tail, _confidence, _pooled, _answer, _insert } } };
        _method.SelectionChanged += (_, _) => BuildFields();
        _tail.SelectionChanged += (_, _) => Schedule();
        _confidence.ValueChanged += (_, _) => Schedule();
        _pooled.Checked += (_, _) => Schedule();
        _pooled.Unchecked += (_, _) => Schedule();
        _refresh.Tick += (_, _) => { _refresh.Stop(); Calculate(); };
        Unloaded += (_, _) => _refresh.Stop();
        _insert.Click += (_, _) => { if (_expression is not null) insert(_expression); };
        _method.SelectedIndex = 0;
    }

    internal void UpdateValues()
    {
        if (IsLoaded) Schedule();
    }

    private void BuildFields()
    {
        if (_method.SelectedItem is not Method method) return;
        _fields.Children.Clear();
        foreach (string field in method.Fields)
        {
            var box = new TextBox { Header = field, MaxLength = 4096, MinHeight = 40,
                InputScope = field.Contains("列表") || field.Contains("矩阵") ? null : new InputScope { Names = { new() { NameValue = InputScopeNameValue.Number } } } };
            if (field == "样本列表组") box.PlaceholderText = "{1,2,3}, {3,4,5}";
            else if (field.Contains("列表")) box.PlaceholderText = "{1,2,3} 或列表名";
            else if (field.Contains("矩阵")) box.PlaceholderText = "{{3,4},{5,6}}";
            box.TextChanged += (_, _) => Schedule();
            _fields.Children.Add(box);
        }
        _tail.Visibility = !method.Estimate && method.HasTail ? Visibility.Visible : Visibility.Collapsed;
        _confidence.Visibility = method.Estimate ? Visibility.Visible : Visibility.Collapsed;
        _pooled.Visibility = method.Pooled ? Visibility.Visible : Visibility.Collapsed;
        Schedule();
    }

    private void Schedule()
    {
        _insert.IsEnabled = false;
        _refresh.Stop();
        _refresh.Start();
    }

    private void Calculate()
    {
        _expression = null;
        if (_method.SelectedItem is not Method method) return;
        var arguments = _fields.Children.OfType<TextBox>().Select(box => box.Text.Trim()).ToList();
        if (arguments.Any(string.IsNullOrWhiteSpace))
        {
            _answer.Text = "";
            return;
        }
        if (method.Estimate)
        {
            if (!double.IsFinite(_confidence.Value)) { _answer.Text = "请输入置信水平。"; return; }
            arguments.Add(ComputerAlgebra.Number(_confidence.Value));
        }
        else if (method.HasTail) arguments.Add($"\"{_tail.SelectedItem}\"");
        if (method.Pooled) arguments.Add(_pooled.IsChecked == true ? "true" : "false");
        string expression = method.Command + "(" + string.Join(',', arguments) + ")";
        try
        {
            var result = _evaluate(expression);
            if (result is not { Defined: true, Items.Count: 2 })
            {
                _answer.Text = result?.Error ?? "等待代数对象重算。";
                return;
            }
            string first = result.Items[0].Number.ToString("G9", CultureInfo.CurrentCulture);
            string second = result.Items[1].Number.ToString("G9", CultureInfo.CurrentCulture);
            _answer.Text = method.Estimate ? $"区间 [{first}, {second}]" : $"p = {first}     统计量 = {second}";
            _expression = expression;
            _insert.IsEnabled = true;
        }
        catch (Exception error) { _answer.Text = error.GetBaseException().Message; }
    }
}
