using System.Text.RegularExpressions;
using InkCanvas.AnalyticGeometry.Construction;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.System;

namespace InkCanvas.Modules.AnalyticGeometry;

public sealed partial class GeometryWorkbenchWindow
{
    private static readonly Regex CommandPrefix = new(@"(?:^|[=(,;{+\-*/]\s*)([A-Za-z][A-Za-z0-9]{1,39})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly (string Command, string Hint, int Arguments)[] CommonCommands =
    [
        ("Point", "横坐标、纵坐标", 2), ("Midpoint", "两个端点或线段", 2), ("Line", "两点", 2),
        ("Segment", "两个端点", 2), ("Circle", "圆心、半径或圆上的点", 2), ("Incircle", "三角形的三个顶点", 3),
        ("Intersect", "两个相交的对象", 2), ("Tangent", "点和曲线，或两条圆锥曲线", 2),
        ("IntersectPath", "直线与多边形，或两个多边形", 2), ("Union", "两个多边形或两个列表", 2),
        ("Difference", "原多边形、要减去的多边形", 2),
        ("ApplyMatrix", "矩阵、要变换的对象", 2), ("Shear", "对象、基准直线、剪切系数", 3),
        ("TriangleCenter", "三个顶点、中心编号", 4), ("Trilinear", "三个顶点、三个三线系数", 6),
        ("ConvexHull", "点列表", 1), ("MinimumSpanningTree", "点列表", 1),
        ("DelaunayTriangulation", "点列表", 1), ("Voronoi", "点列表", 1), ("TravelingSalesman", "点列表", 1),
        ("ShortestDistance", "线段列表、起点、终点、是否按长度加权", 4),
        ("Intersection", "两个列表", 2), ("Normalize", "实数或二维点列表", 1),
        ("Polygon", "依次排列的顶点", 3), ("ClosestPoint", "路径、参考点", 2),
        ("Derivative", "函数", 1), ("Integral", "函数、下界、上界", 3),
        ("LeftSum", "函数、区间起点、区间终点、矩形数", 4), ("UpperSum", "函数、区间起点、区间终点、矩形数", 4),
        ("LowerSum", "函数、区间起点、区间终点、矩形数", 4), ("TrapezoidalSum", "函数、区间起点、区间终点、梯形数", 4),
        ("RectangleSum", "函数、区间起点、区间终点、矩形数、采样位置", 5),
        ("Spline", "点列表", 1), ("ImplicitDerivative", "隐式表达式", 1),
        ("Locus", "依赖点、路径上的驱动点", 2), ("LocusEquation", "依赖点、驱动点", 2),
        ("Relation", "两个对象", 2), ("Prove", "几何命题", 1), ("ProveDetails", "几何命题", 1),
        ("FitPoly", "点列表、多项式次数", 2), ("Histogram", "区间边界、原始数据、是否使用密度", 3),
        ("TTest", "样本列表、原假设均值、备择方向", 3), ("ChiSquaredTest", "观测频数矩阵", 1),
        ("Sum", "数值列表", 1), ("Mean", "数值列表", 1), ("CellRange", "首个单元格、末尾单元格", 2),
        ("Cell", "列号、行号", 2), ("ColumnName", "单元格地址", 1),
        ("FillCells", "单元格地址或范围、填充值", 2), ("FillRow", "行号、列表", 2), ("FillColumn", "列号、列表", 2),
        ("FunctionPoints", "函数、起点、终点、步长", 4),
        ("CharacteristicPolynomial", "方阵", 1), ("MinimalPolynomial", "有理数方阵", 1),
        ("Eigenvalues", "方阵", 1), ("Eigenvectors", "数值方阵", 1),
        ("LUDecomposition", "实数方阵", 1), ("QRDecomposition", "实数矩阵", 1), ("SVD", "实数矩阵", 1),
        ("GroebnerLex", "多项式列表、可选变量列表", 1), ("GroebnerLexDeg", "多项式列表、可选变量列表", 1),
        ("GroebnerDegRevLex", "多项式列表、可选变量列表", 1),
        ("Sequence", "表达式、变量、起点、终点、步长", 5),
        ("DefineTool", "工具名称、输入变量列表、表达式", 3),
        ("Solve", "等式、变量", 2), ("Factor", "多项式", 1),
        ("Normal", "均值、标准差、取值、是否累积", 4),
        ("BinomialDist", "试验次数、成功概率、取值、是否累积", 4),
        ("InverseNormal", "均值、标准差、概率", 3),
    ];
    private Flyout _completionFlyout;
    private StackPanel _completionRows;
    private DispatcherTimer _completionRefresh;
    private (string Command, string Hint, int Arguments)[] _completionResults = [];
    private int _completionIndex, _completionStart;

    private void BindCommandCompletion()
    {
        _completionRefresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(85) };
        _completionRefresh.Tick += (_, _) => { _completionRefresh.Stop(); RefreshCompletion(); };
        _input.TextEdited += () =>
        {
            _completionRefresh.Stop();
            _completionRefresh.Start();
        };
        _input.LostFocus += (_, _) => CloseCompletion();
        _input.HandleCompletionKey = key =>
        {
            if (_completionFlyout?.IsOpen != true || _completionResults.Length == 0) return false;
            if (key == VirtualKey.Escape) { CloseCompletion(); return true; }
            if (key == VirtualKey.Tab) { ApplyCompletion(_completionIndex); return true; }
            if (key is not (VirtualKey.Down or VirtualKey.Up)) return false;
            _completionIndex = (_completionIndex + (key == VirtualKey.Down ? 1 : _completionResults.Length - 1)) % _completionResults.Length;
            ShowCompletionSelection();
            return true;
        };
    }

    private void RefreshCompletion()
    {
        if (_closed || _input.XamlRoot is null || !_input.IsCaretAtEnd || !InputHasFocus())
        { CloseCompletion(); return; }
        var prefix = CommandPrefix.Match(_input.Text);
        if (!prefix.Success) { CloseCompletion(); return; }
        string typed = prefix.Groups[1].Value;
        var common = DrawingTools.Skip(1).Where(tool => tool.Command != AttachDetachTool && tool.Command.Length > 0)
            .Select(tool => (Command: tool.Command, Hint: tool.Name, Arguments: Math.Clamp(tool.Recipes.FirstOrDefault()?.Picks.Length ?? tool.MinimumPoints, 1, 8)));
        var distributions = ProbabilityDistribution.Definitions.Select(definition =>
            (Command: definition.Command, Hint: definition.Label, Arguments: definition.Parameters.Length + (definition.Discrete ? 1 : 2)));
        var custom = Document.State.Tools.Select(tool => (Command: tool.Name, Hint: "自定义工具", Arguments: tool.Inputs.Length));
        var candidates = CommonCommands.Concat(custom).Concat(common).Concat(distributions)
            .DistinctBy(item => item.Command, StringComparer.OrdinalIgnoreCase)
            .Where(item => item.Command.StartsWith(typed, StringComparison.OrdinalIgnoreCase)).Take(5).ToArray();
        if (candidates.Length == 0) { CloseCompletion(); return; }
        if (_completionFlyout is null)
        {
            _completionRows = new StackPanel { Spacing = 3, MinWidth = 240, MaxWidth = 380 };
            AutomationProperties.SetName(_completionRows, "指令候选");
            _completionFlyout = new Flyout { Content = _completionRows, Placement = FlyoutPlacementMode.TopEdgeAlignedLeft,
                ShowMode = FlyoutShowMode.Transient };
        }
        _completionResults = candidates;
        _completionIndex = 0;
        _completionStart = prefix.Groups[1].Index;
        _completionRows.Children.Clear();
        foreach (var (candidate, index) in candidates.Select((value, index) => (value, index)))
        {
            int choice = index;
            var button = new Button { MinHeight = 44, AllowFocusOnInteraction = false, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Content = new StackPanel { Children = {
                    new TextBlock { Text = candidate.Command },
                    new TextBlock { Text = candidate.Hint, FontSize = 11, Opacity = .75, TextWrapping = TextWrapping.Wrap },
                } } };
            AutomationProperties.SetName(button, candidate.Command + " 指令");
            button.Click += (_, _) => ApplyCompletion(choice);
            _completionRows.Children.Add(button);
        }
        ShowCompletionSelection();
        if (!_completionFlyout.IsOpen) _completionFlyout.ShowAt(_input);
    }

    private bool InputHasFocus()
    {
        var focus = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(_input.XamlRoot) as DependencyObject;
        while (focus is not null)
        {
            if (ReferenceEquals(focus, _input)) return true;
            focus = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(focus);
        }
        return false;
    }

    private void ShowCompletionSelection()
    {
        for (int index = 0; index < _completionRows.Children.Count; index++)
        {
            var button = (Button)_completionRows.Children[index];
            button.Background = index == _completionIndex ? InkCanvas.Controls.Controls.ThemeBrushes.Resolve(_root, "IcStrokeBrush") : null;
        }
    }

    private void ApplyCompletion(int index)
    {
        string input = _input.Text;
        if (index >= _completionResults.Length || _completionStart >= input.Length) { CloseCompletion(); return; }
        var command = _completionResults[index];
        if (!command.Command.StartsWith(input[_completionStart..], StringComparison.OrdinalIgnoreCase)) { CloseCompletion(); return; }
        CloseCompletion();
        _input.ApplyCompletion(input[.._completionStart] + command.Command + "(" + string.Join(',', Enumerable.Repeat("□", command.Arguments)) + ")");
    }

    private void CloseCompletion()
    {
        _completionRefresh?.Stop();
        _completionFlyout?.Hide();
        _completionResults = [];
    }
}
