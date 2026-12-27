using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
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
    private static string[] TabLabels => ["123", "f(x)", "ABC", "αβγ", Loc.T("modules.geometry.formulaKeyboard.categoryStructure"), Loc.T("modules.geometry.formulaKeyboard.categoryAlgebra"), Loc.T("modules.geometry.formulaKeyboard.categoryGeometry")];
    private static string[] TabNames => [Loc.T("modules.geometry.formulaKeyboard.categoryNumbers"), Loc.T("modules.geometry.formulaKeyboard.categoryFunctions"), Loc.T("modules.geometry.formulaKeyboard.categoryLatin"), Loc.T("modules.geometry.formulaKeyboard.categoryGreek"), Loc.T("modules.geometry.formulaKeyboard.categoryFormulaStructure"), Loc.T("modules.geometry.formulaKeyboard.categoryAlgebraCommands"), Loc.T("modules.geometry.formulaKeyboard.categoryGeometryCommands")];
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
        AutomationProperties.SetName(this, Loc.T("modules.geometry.formulaKeyboard.keyboardName"));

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
        AutomationProperties.SetName(tabs, Loc.T("modules.geometry.formulaKeyboard.categoryName"));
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
            AddRow(grid, new[] { "x", "分数", "平方根", "x²" }, 0);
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

    private static void NameKey(ButtonBase button, string key)
    {
        AutomationProperties.SetAutomationId(button, "FormulaKey:" + key);
        AutomationProperties.SetName(button, Loc.T("modules.geometry.formulaKeyboard.keyName", KeyLabel(key)));
    }

    private static string KeyLabel(string key) => key switch
    {
        "分数" => Loc.T("modules.geometry.formulaKeyboard.keyFraction"), "平方根" => Loc.T("modules.geometry.formulaKeyboard.keySquareRoot"),
        "上标" => Loc.T("modules.geometry.formulaKeyboard.keySuperscript"), "下标" => Loc.T("modules.geometry.formulaKeyboard.keySubscript"),
        "绝对值" => Loc.T("modules.geometry.formulaKeyboard.keyAbsolute"), "括号" => Loc.T("modules.geometry.formulaKeyboard.keyParentheses"),
        "倒数" => Loc.T("modules.geometry.formulaKeyboard.keyReciprocal"), "矩阵" => Loc.T("modules.geometry.formulaKeyboard.keyMatrix"),
        "分段" => Loc.T("modules.geometry.formulaKeyboard.keyPiecewise"), ConfirmKey => Loc.T("modules.geometry.formulaKeyboard.keyConfirm"),
        " " => Loc.T("modules.geometry.formulaKeyboard.keySpace"), _ => key,
    };

    private object KeyContent(string key)
    {
        string label = key switch
        {
            "平方根" => "√x", "上标" => "xⁿ", "下标" => "xₙ", "绝对值" => "|x|", "括号" => "(x)",
            "倒数" => "1/x", "分段" => Loc.T("modules.geometry.formulaKeyboard.keyPiecewise"), "矩阵" => Loc.T("modules.geometry.formulaKeyboard.keyMatrix"), ConfirmKey => Loc.T("modules.geometry.formulaKeyboard.keyConfirm"), " " => Loc.T("modules.geometry.formulaKeyboard.keySpace"),
            "Simplify()" => Loc.T("modules.geometry.formulaKeyboard.commandSimplify"), "Expand()" => Loc.T("modules.geometry.formulaKeyboard.commandExpand"), "Factor()" => Loc.T("modules.geometry.formulaKeyboard.commandFactor"), "Numeric()" => Loc.T("modules.geometry.formulaKeyboard.commandApproximate"),
            "Solve()" => Loc.T("modules.geometry.formulaKeyboard.commandSolve"), "Substitute()" => Loc.T("modules.geometry.formulaKeyboard.commandSubstitute"), "Derivative()" => "d/dx", "Integral()" => "∫",
            "Limit()" => "lim", "Determinant()" => "det", "Inverse()" => "A⁻¹", "Transpose()" => "Aᵀ",
            "Rank()" => "rank", "Real()" => "Re", "Imaginary()" => "Im", "Point()" => Loc.T("modules.geometry.formulaKeyboard.commandPoint"), "Line()" => Loc.T("modules.geometry.formulaKeyboard.commandLine"),
            "Segment()" => Loc.T("modules.geometry.formulaKeyboard.commandSegment"), "Circle()" => Loc.T("modules.geometry.formulaKeyboard.commandCircle"), "Polygon()" => Loc.T("modules.geometry.formulaKeyboard.commandPolygon"), "Intersect()" => Loc.T("modules.geometry.formulaKeyboard.commandIntersection"), "Midpoint()" => Loc.T("modules.geometry.formulaKeyboard.commandMidpoint"),
            "Vector()" => Loc.T("modules.geometry.formulaKeyboard.commandVector"), "Parallel()" => Loc.T("modules.geometry.formulaKeyboard.commandParallel"), "Perpendicular()" => Loc.T("modules.geometry.formulaKeyboard.commandPerpendicular"), "Rotate()" => Loc.T("modules.geometry.formulaKeyboard.commandRotate"),
            "Translate()" => Loc.T("modules.geometry.formulaKeyboard.commandTranslate"), "Reflect()" => Loc.T("modules.geometry.formulaKeyboard.commandReflect"), "Dilate()" => Loc.T("modules.geometry.formulaKeyboard.commandScale"), "Distance()" => Loc.T("modules.geometry.formulaKeyboard.commandDistance"), "Area()" => Loc.T("modules.geometry.formulaKeyboard.commandArea"),
            "Curve()" => Loc.T("modules.geometry.formulaKeyboard.commandCurve"), "Surface()" => Loc.T("modules.geometry.formulaKeyboard.commandSurface"), "Plane()" => Loc.T("modules.geometry.formulaKeyboard.commandPlane"), "Sphere()" => Loc.T("modules.geometry.formulaKeyboard.commandSphere"), "Prism()" => Loc.T("modules.geometry.formulaKeyboard.commandPrism"),
            "Pyramid()" => Loc.T("modules.geometry.formulaKeyboard.commandPyramid"), "Net()" => Loc.T("modules.geometry.formulaKeyboard.commandNet"), "Revolve()" => Loc.T("modules.geometry.formulaKeyboard.commandSolidOfRevolution"), _ => key,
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
        "分数" => Loc.T("modules.geometry.formulaKeyboard.tooltipFraction"), "平方根" => Loc.T("modules.geometry.formulaKeyboard.tooltipSquareRoot"), "上标" => Loc.T("modules.geometry.formulaKeyboard.tooltipSuperscript"), "下标" => Loc.T("modules.geometry.formulaKeyboard.tooltipSubscript"),
        "⌫" => Loc.T("modules.geometry.formulaKeyboard.tooltipBackspace"), "⇥" => Loc.T("modules.geometry.formulaKeyboard.tooltipNextPlaceholder"), "←" => Loc.T("modules.geometry.formulaKeyboard.tooltipMoveLeft"),
        "→" => Loc.T("modules.geometry.formulaKeyboard.tooltipMoveRight"), "⇧" => Loc.T("modules.geometry.formulaKeyboard.tooltipUppercase"), ConfirmKey => Loc.T("modules.geometry.formulaKeyboard.tooltipConfirm"), " " => Loc.T("modules.geometry.formulaKeyboard.keySpace"), _ => key,
    };
}
