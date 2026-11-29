using InkCanvas.Controls.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.Modules.AnalyticGeometry;

/// <summary>Math input for the dock and the compact plot editor.</summary>
public sealed class FormulaKeyboard : UserControl
{
    public const string ConfirmKey = "↵";
    private const int Letters = 2;
    private const int KeyHeight = 46;
    private const int Gap = 5;
    private static readonly string[] TabLabels = ["123", "f(x)", "ABC", "αβγ", "结构", "代数", "几何"];
    private static readonly string[] TabNames = ["数字与运算", "常用函数", "英文字母", "希腊字母与符号", "公式结构", "代数命令", "几何命令"];
    private static readonly string[][] NumberPad =
    [
        ["7", "8", "9", "÷"], ["4", "5", "6", "×"], ["1", "2", "3", "−"], ["0", ".", "=", "+"],
    ];
    private static readonly string[][] BasicKeys =
    [
        ["x", "y", "π", "z", "t", "e"], ["分数", "平方根", "上标", "下标", "a", "b"],
        ["x²", "(", "c", "绝对值", "<", ">"], [",", ")", "x³", "≤", "≥", ";"],
    ];
    private static readonly string[][] LetterRows =
    [
        ["q", "w", "e", "r", "t", "y", "u", "i", "o", "p"],
        ["a", "s", "d", "f", "g", "h", "j", "k", "l"],
        ["⇧", "z", "x", "c", "v", "b", "n", "m", " "],
    ];
    private static readonly string[][] Pages =
    [
        [],
        ["sin", "cos", "tan", "asin", "acos", "atan", "ln", "log", "log10", "exp", "sqrt", "abs", "sinh", "cosh", "tanh",
            "floor", "ceil", "round", "min", "max", "pow", "atan2"],
        [],
        ["π", "θ", "α", "β", "γ", "δ", "ε", "λ", "μ", "σ", "φ", "ω", "∞", "≈", "≠", "≤", "≥", "∠", "°",
            "<", ">", "e", "i", "n", "k", ",", ";", ":"],
        ["分数", "平方根", "上标", "下标", "括号", "倒数", "绝对值", "x²", "x³", "[]", "{}", "[", "]", "矩阵", "分段", "(", ")", ","],
        ["Simplify()", "Expand()", "Factor()", "Numeric()", "Solve()", "Substitute()", "Derivative()", "Integral()", "Limit()",
            "Determinant()", "Inverse()", "Transpose()", "Rank()", "Real()", "Imaginary()", "矩阵", "分段"],
        ["Point()", "Line()", "Segment()", "Circle()", "Polygon()", "Intersect()", "Midpoint()", "Vector()", "Parallel()",
            "Perpendicular()", "Rotate()", "Translate()", "Reflect()", "Dilate()", "Distance()", "Area()", "Curve()", "Surface()",
            "Plane()", "Sphere()", "Prism()", "Pyramid()", "Net()", "Revolve()"],
    ];

    private readonly ContentControl _tabHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly ScrollViewer _keyHost = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        ZoomMode = ZoomMode.Disabled,
        MaxHeight = 4 * KeyHeight + 3 * Gap,
        IsTabStop = false,
    };
    private readonly Dictionary<(int Page, int Columns), Grid> _pages = new();
    private readonly List<(Button Button, string Letter)> _letterButtons = [];
    private readonly List<ToggleButton> _shiftButtons = [];
    private readonly SolidColorBrush _fractionStroke = new();
    private SegmentedSelector _fullTabs, _wrappedTabs;
    private int _page;
    private bool _shifted;

    public event Action<string> KeyPressed;

    public FormulaKeyboard()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;
        MaxWidth = 880;
        AutomationProperties.SetName(this, "公式键盘");

        var layout = new Grid { RowSpacing = 6 };
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.Children.Add(_tabHost);
        Grid.SetRow(_keyHost, 1);
        layout.Children.Add(_keyHost);

        var actions = new Grid { ColumnSpacing = Gap };
        foreach (string key in new[] { "←", "→", "⇥", "⌫", ConfirmKey })
        {
            var button = CreateKey(key);
            Grid.SetColumn(button, actions.ColumnDefinitions.Count);
            actions.ColumnDefinitions.Add(new() { Width = new GridLength(key == ConfirmKey ? 1.5 : 1, GridUnitType.Star) });
            actions.Children.Add(button);
        }
        Grid.SetRow(actions, 2);
        layout.Children.Add(actions);

        var card = new Border { Style = ResourceStyle("IcModuleCardStyle"), Child = layout, Padding = new Thickness(8) };
        Content = card;
        void ApplyPalette()
        {
            card.Background = ThemeBrushes.Resolve(this, "IcSurfaceBrush");
            card.BorderBrush = ThemeBrushes.Resolve(this, "IcStrokeBrush");
            if (ThemeBrushes.Resolve(this, "IcTextPrimaryBrush") is SolidColorBrush text)
                _fractionStroke.Color = text.Color;
        }
        ApplyPalette();
        ActualThemeChanged += (_, _) => ApplyPalette();
        SizeChanged += (_, _) => UpdateLayoutForWidth();
        Loaded += (_, _) => { ApplyPalette(); UpdateLayoutForWidth(); };
    }

    public void SendKey(string key) => KeyPressed?.Invoke(key);

    private SegmentedSelector CreateTabs(int columns)
    {
        var tabs = new SegmentedSelector(TabNames, columns);
        AutomationProperties.SetName(tabs, "公式键盘分类");
        for (int i = 0; i < TabLabels.Length; i++)
        {
            tabs.SetOptionContent(i, new TextBlock { Text = TabLabels[i], FontSize = 14 }, 44);
            tabs.SetOptionHelp(i, TabNames[i]);
        }
        tabs.SelectionChanged += () =>
        {
            if (!ReferenceEquals(_tabHost.Content, tabs) || _page == tabs.SelectedIndex) return;
            _page = tabs.SelectedIndex;
            SetShift(false);
            ShowPage();
        };
        return tabs;
    }

    private void UpdateLayoutForWidth()
    {
        if (ActualWidth <= 0) return;
        var tabs = ActualWidth >= 350 ? (_fullTabs ??= CreateTabs(TabLabels.Length)) : (_wrappedTabs ??= CreateTabs(4));
        if (!ReferenceEquals(_tabHost.Content, tabs))
        {
            tabs.SelectedIndex = _page;
            _tabHost.Content = tabs;
        }
        ShowPage();
    }

    private void ShowPage()
    {
        int columns = ActualWidth switch
        {
            >= 600 => _page == 0 || _page == Letters ? 10 : 8,
            >= 362 => 7,
            >= 313 => 6,
            >= 264 => 5,
            _ => 4,
        };
        if (!_pages.TryGetValue((_page, columns), out var grid))
            _pages[(_page, columns)] = grid = _page == 0 ? CreateNumberPad(columns) : CreatePage(_page, columns);
        if (ReferenceEquals(_keyHost.Content, grid)) return;
        _keyHost.Content = grid;
        _keyHost.ChangeView(null, 0, null, disableAnimation: true);
    }

    private Grid CreateNumberPad(int columns)
    {
        int symbols = columns - 4;
        var grid = KeyGrid(columns, symbols == 0 ? 5 : 4);
        int numberStart = symbols == 0 ? 1 : 0;
        if (symbols == 0)
            AddRow(grid, ["x", "分数", "平方根", "x²"], 0);
        for (int row = 0; row < NumberPad.Length; row++)
        {
            if (symbols > 0)
                AddRow(grid, BasicKeys[row].Take(symbols), row);
            AddRow(grid, NumberPad[row], row + numberStart, symbols);
        }
        return grid;
    }

    private Grid CreatePage(int page, int columns)
    {
        bool letters = page == Letters;
        var rows = letters && columns == 10 ? LetterRows
            : (letters ? LetterRows.SelectMany(row => row) : Pages[page]).Chunk(columns).ToArray();
        var grid = KeyGrid(columns, Math.Max(4, rows.Length));
        for (int row = 0; row < rows.Length; row++) AddRow(grid, rows[row], row, letters: letters);
        return grid;
    }

    private static Grid KeyGrid(int columns, int rows)
    {
        var grid = new Grid { RowSpacing = Gap, ColumnSpacing = Gap };
        for (int i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < rows; i++) grid.RowDefinitions.Add(new() { Height = new GridLength(KeyHeight) });
        return grid;
    }

    private void AddRow(Grid grid, IEnumerable<string> keys, int row, int column = 0, bool letters = false)
    {
        foreach (string key in keys)
        {
            var button = CreateKey(key, letters);
            Grid.SetRow(button, row);
            Grid.SetColumn(button, column);
            if (key == " ") Grid.SetColumnSpan(button, grid.ColumnDefinitions.Count - column);
            grid.Children.Add(button);
            column++;
        }
    }

    private ButtonBase CreateKey(string key, bool letters = false)
    {
        bool letter = letters && key.Length == 1 && char.IsAsciiLetterLower(key[0]);
        ButtonBase button = key switch
        {
            "←" or "→" or "⌫" => new RepeatButton { Delay = 360, Interval = 65, ClickMode = ClickMode.Press },
            "⇧" => new ToggleButton { IsChecked = _shifted },
            _ => new Button { Style = ResourceStyle(key == ConfirmKey ? "AccentButtonStyle" : "IcModuleButtonStyle") },
        };
        button.MinHeight = KeyHeight;
        button.MinWidth = 0;
        button.Padding = new Thickness(3, 0, 3, 0);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.VerticalAlignment = VerticalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        button.AllowFocusOnInteraction = false;
        button.CornerRadius = new CornerRadius(7);
        button.Content = KeyContent(key);
        button.FontSize = button.Content is string label && (label.Length >= 3 || label[0] is >= '\u4e00' and <= '\u9fff') ? 14 : 19;
        if (key.Length == 1 && char.IsAsciiDigit(key[0])) button.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        NameKey(button, key);
        ToolTipService.SetToolTip(button, Tip(key));
        if (button is ToggleButton shift)
        {
            _shiftButtons.Add(shift);
            shift.Checked += (_, _) => SetShift(true);
            shift.Unchecked += (_, _) => SetShift(false);
        }
        else if (letter && button is Button letterButton)
        {
            _letterButtons.Add((letterButton, key));
            SetLetter(letterButton, key);
            button.Click += (_, _) =>
            {
                SendKey(_shifted ? key.ToUpperInvariant() : key);
                SetShift(false);
            };
        }
        else button.Click += (_, _) => SendKey(key);
        return button;
    }

    private void SetShift(bool shifted)
    {
        if (_shifted == shifted) return;
        _shifted = shifted;
        foreach (var button in _shiftButtons) button.IsChecked = shifted;
        foreach (var (button, letter) in _letterButtons) SetLetter(button, letter);
    }

    private void SetLetter(Button button, string letter)
    {
        string text = _shifted ? letter.ToUpperInvariant() : letter;
        button.Content = text;
        NameKey(button, text);
        ToolTipService.SetToolTip(button, text);
    }

    private static Style ResourceStyle(string key) =>
        Application.Current?.Resources.TryGetValue(key, out var value) == true ? value as Style : null;

    private static void NameKey(ButtonBase button, string key) =>
        AutomationProperties.SetName(button, "公式键 " + (key == " " ? "空格" : key));

    private object KeyContent(string key)
    {
        string label = key switch
        {
            "平方根" => "√x", "上标" => "xⁿ", "下标" => "xₙ", "绝对值" => "|x|", "括号" => "(x)",
            "倒数" => "1/x", "分段" => "分段", "矩阵" => "矩阵", ConfirmKey => "确定 ↵", " " => "空格",
            "Simplify()" => "化简", "Expand()" => "展开", "Factor()" => "因式", "Numeric()" => "近似",
            "Solve()" => "求解", "Substitute()" => "代入", "Derivative()" => "d/dx", "Integral()" => "∫",
            "Limit()" => "lim", "Determinant()" => "det", "Inverse()" => "A⁻¹", "Transpose()" => "Aᵀ",
            "Rank()" => "rank", "Real()" => "Re", "Imaginary()" => "Im", "Point()" => "点", "Line()" => "直线",
            "Segment()" => "线段", "Circle()" => "圆", "Polygon()" => "多边形", "Intersect()" => "交点", "Midpoint()" => "中点",
            "Vector()" => "向量", "Parallel()" => "平行线", "Perpendicular()" => "垂线", "Rotate()" => "旋转",
            "Translate()" => "平移", "Reflect()" => "对称", "Dilate()" => "缩放", "Distance()" => "距离", "Area()" => "面积",
            "Curve()" => "曲线", "Surface()" => "曲面", "Plane()" => "平面", "Sphere()" => "球", "Prism()" => "棱柱",
            "Pyramid()" => "棱锥", "Net()" => "展开图", "Revolve()" => "旋转体", _ => key,
        };
        if (key != "分数") return label;
        var fraction = new Grid { Width = 22, RowSpacing = 1, IsHitTestVisible = false };
        fraction.RowDefinitions.Add(new() { Height = GridLength.Auto });
        fraction.RowDefinitions.Add(new() { Height = new GridLength(1) });
        fraction.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var numerator = new TextBlock { Text = "a", FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center };
        fraction.Children.Add(numerator);
        var bar = new Border { Background = _fractionStroke };
        Grid.SetRow(bar, 1);
        fraction.Children.Add(bar);
        var denominator = new TextBlock { Text = "b", FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetRow(denominator, 2);
        fraction.Children.Add(denominator);
        return fraction;
    }

    private static string Tip(string key) => key switch
    {
        "分数" => "插入分数", "平方根" => "插入平方根", "上标" => "插入上标", "下标" => "插入下标",
        "⌫" => "退格，按住连续删除", "⇥" => "下一个公式占位符", "←" => "光标左移，按住连续移动",
        "→" => "光标右移，按住连续移动", "⇧" => "下一个字母切换为大写", ConfirmKey => "确认当前公式", " " => "空格", _ => key,
    };
}
