using System.Globalization;
using System.Numerics;
using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Controls.Controls;
using InkCanvas.Controls.Lifecycle;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Host.Contracts;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;
using VirtualKey = Windows.System.VirtualKey;

namespace InkCanvas.Modules.AnalyticGeometry;

public sealed partial class GeometryWorkbenchWindow : Window
{
    private readonly GeometryDisplaySettings _display;
    private readonly ConstructionTextOutlines _textOutlines = new();
    private sealed class AlgebraRow
    {
        public ListViewItem Item { get; init; }
        public Ellipse VisibilityDot { get; init; }
        public MathFormulaView FormulaView { get; init; }
        public TextBlock FallbackTitle { get; init; }
        public TextBlock ValueText { get; init; }
        public Grid SliderPanel { get; init; }
        public PointerSlider Slider { get; init; }
        public TextBlock SliderRange { get; init; }
        public TouchIconButton PlayButton { get; init; }
        public bool SyncingSlider { get; set; }
        public string Definition { get; set; }
        public GeometryValue Value { get; set; }
        public uint Color { get; set; }
        public bool Visible { get; set; }
        public bool FormulaDeferred { get; set; }
        public double SliderMin { get; set; } = double.NaN;
        public double SliderMax { get; set; } = double.NaN;
        public double SliderStep { get; set; } = double.NaN;
    }

    private readonly ICanvasToolsHost _host;
    private CanvasToolTarget _target;
    private IReadOnlyList<InkStroke> _editing = Array.Empty<InkStroke>();
    private readonly object _previewOwner = new();
    private readonly Grid _root = new() { RowSpacing = 0 };
    private readonly ConstructionKernel _kernel = new();
    private readonly ListView _objects = new() { SelectionMode = ListViewSelectionMode.Single, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly Dictionary<string, AlgebraRow> _rows = new();
    private Dictionary<string, ConstructionObject> _algebraObjects = new(StringComparer.Ordinal);
    private string[] _algebraLabels = [];
    private List<ConstructionObject> _algebraSnapshot;
    private readonly StackPanel _properties = new() { Spacing = 8, Padding = new Thickness(12) };
    private readonly StackPanel _casHistory = new() { Spacing = 10, Padding = new Thickness(12) };
    private readonly MathFormulaEditor _input = new(Loc.T("modules.geometry.workbench.inputPlaceholder"), Loc.T("modules.geometry.workbench.inputFormula"));
    private MathFormulaEditor _focused;
    private readonly TextBlock _status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Opacity = 0.78, Margin = new Thickness(12, 4, 12, 6) };
    private readonly Button _insert = new() { Content = Loc.T("modules.geometry.workbench.insertIntoCanvas"), MinHeight = 38, Padding = new Thickness(14, 6, 14, 6) };
    private readonly CheckBox _live = new() { Content = Loc.T("modules.geometry.workbench.livePreviewToCanvas"), MinHeight = 38, VerticalAlignment = VerticalAlignment.Center };
    private readonly SegmentedSelector _mode = new(new[] { "2D", "3D" }) { Width = 108, Height = 36 };
    private Border _toolBanner;
    private TextBlock _toolBannerText;
    private Expander _keyboardDock;
    private SegmentedSelector _inputMethod;
    private SegmentedSelector _sidebarTabs;
    private GeometrySpreadsheetView _spreadsheet;
    private GeometryProtocolView _protocol;
    private GeometryProbabilityView _probability;
    private GeometryFunctionTable _functionTable;
    private Border _sidebarContainer;
    private ColumnDefinition _sidebarColumn;
    private bool _sidebarCollapsed;
    private bool _syncingView;
    private readonly DispatcherQueueTimer _debounce, _animation;
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource _calculation;
    private Task _pending = Task.CompletedTask;
    private bool _closed, _updatingRows, _playing;
    private int _renderedRevision = -1;
    private int _viewDependencyRevision = -1;
    private bool _hasViewDependentObjects;
    private ElementTheme _rowsTheme = (ElementTheme)(-1);
    private int _protocolStep = int.MaxValue;
    private int _suppressScriptsRevision = -1;
    private DateTime _animationTime;

    public ConstructionDocument Document { get; } = new();
    public ConstructionEvaluation Evaluation { get; private set; }
    public AlgebraResult LastCasResult { get; private set; }
    public FormulaKeyboard Keyboard { get; } = new();
    public HandwritingInput Handwriting { get; } = new();
    public string StatusText => _status.Text;
    internal MathFormulaEditor FormulaInput => _input;
    public string FormulaMathML => _input.MathML;
    public bool FormulaUsesRichEdit => _input.UsesRichEdit;

    public GeometryWorkbenchWindow(ICanvasToolsHost host) : this(host, new GeometryDisplaySettings()) { }

    internal GeometryWorkbenchWindow(ICanvasToolsHost host, GeometryDisplaySettings display)
    {
        _host = host;
        Handwriting.PickerOwner = () => WinRT.Interop.WindowNative.GetWindowHandle(this);
        _display = display;
        _display.Changed += ApplyDisplaySettings;
        Title = Loc.T("modules.geometry.workbench.title");
        _debounce = DispatcherQueue.CreateTimer();
        _debounce.IsRepeating = false;
        _debounce.Interval = TimeSpan.FromMilliseconds(14);
        _debounce.Tick += (_, _) => _pending = CalculateCoreAsync();
        _animation = DispatcherQueue.CreateTimer();
        _animation.Interval = TimeSpan.FromMilliseconds(40);
        _animation.Tick += (_, _) => Animate();
        _casRefresh = DispatcherQueue.CreateTimer();
        _casRefresh.IsRepeating = false;
        _casRefresh.Interval = TimeSpan.FromMilliseconds(120);
        _casRefresh.Tick += (_, _) => _ = RefreshCasWorksheetAsync();
        BuildInterface();
        Content = _root;
        LocalizedTypography.ApplyToWindow(this);
        host.ConfigureNormalWindow(this, 1380, 940);
        WindowFrame.Attach(this, _root).UseMica();
        Document.EvaluationChanged += QueueCalculation;
        Document.ObjectsChanged += ObjectsChanged;
        Document.ViewChanged += ViewChanged;
        Document.Changed += DispatchConstructionChanges;
        Document.UndoPointStored += DispatchUndoPointStored;
        Document.HistoryRestored += DispatchHistoryRestored;
        RegisterGeometryShortcuts();
        ConnectGraphics(_primaryView);
        _objects.ItemTemplate = (DataTemplate)XamlReader.Load("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ContentControl HorizontalContentAlignment="Stretch" />
            </DataTemplate>
            """);
        _objects.ContainerContentChanging += AlgebraContainerChanging;
        _objects.SelectionChanged += (_, _) => { if (!_updatingRows) SelectObject(_objects.SelectedItem as string); };
        _root.ActualThemeChanged += (_, _) => { if (Evaluation is not null) RefreshObjects(); };
        _host.TargetChanged += TargetChanged;
        Closed += (_, _) => DisposeWorkbench();
        CaptureTarget();
        if (Document.State.Objects.Count == 0) Document.Execute("a=1;f(x)=a*x^2;A=(-2,1);B=(2,1);s=Segment(A,B);M=Midpoint(A,B)");
    }

    private void ApplyDisplaySettings()
    {
        _primaryView.SetTypography(_display.Typography);
        _secondaryView?.SetTypography(_display.Typography);
        _spatialView?.SetTypography(_display.Typography);
        PreviewCanvas();
    }

    private void BuildInterface()
    {
        _root.RowDefinitions.Add(new() { Height = GridLength.Auto }); // Row 0: GeoGebra Header Bar
        _root.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) }); // Row 1: Main Split Workspace
        _root.RowDefinitions.Add(new() { Height = GridLength.Auto }); // Row 2: Bottom Keyboard / Handwriting Dock
        _root.RowDefinitions.Add(new() { Height = GridLength.Auto }); // Row 3: Status Bar

        // --- Row 0: Compact GeoGebra Top Header Bar ---
        var topBar = new Grid { Padding = new Thickness(12, 4, 12, 6), ColumnSpacing = 8 };
        topBar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        topBar.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        topBar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        var leftActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        _mode.SelectedIndex = 0;
        _mode.SelectionChanged += () =>
        {
            if (_syncingView) return;
            bool spatial = _mode.SelectedIndex == 1;
            if (Document.State.SpatialGraphics?.Bounds.Open == true)
            {
                ActivateGraphics(spatial ? _spatialView : _primaryView);
                return;
            }
            ActivateGraphics(_primaryView);
            Document.SetView(Document.State with { ThreeDimensional = spatial });
        };
        leftActions.Children.Add(_mode);
        leftActions.Children.Add(HeaderIconButton(Glyphs.Undo, Loc.T("modules.geometry.workbench.undo"), () => { StopAnimation(); Document.Undo(); }));
        leftActions.Children.Add(HeaderIconButton(Glyphs.Redo, Loc.T("modules.geometry.workbench.redo"), () => { StopAnimation(); Document.Redo(); }));
        leftActions.Children.Add(HeaderIconButton(Glyphs.Play, Loc.T("modules.geometry.workbench.playParameters"), ToggleAnimation));

        var fileButton = new Button { Content = Loc.T("modules.geometry.workbench.fileMenu"), MinHeight = 36, Padding = new Thickness(10, 4, 10, 4) };
        var fileMenu = new MenuFlyout();
        fileMenu.Opening += (_, _) => DispatchEvent("", "OnOpenMenu", "file");
        void AddMenuItem(string text, Action action)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (_, _) => Guard(action);
            fileMenu.Items.Add(item);
        }
        AddMenuItem(Loc.T("modules.geometry.workbench.newConstruction"), NewConstruction);
        AddMenuItem(Loc.T("modules.geometry.workbench.openFile"), () => RunFileAction(OpenAsync));
        AddMenuItem(Loc.T("modules.geometry.workbench.saveFile"), () => RunFileAction(SaveAsync));
        AddMenuItem(Loc.T("modules.geometry.workbench.insertImage"), () => RunFileAction(InsertConstructionImageAsync));
        fileMenu.Items.Add(new MenuFlyoutSeparator());
        var exportSub = new MenuFlyoutSubItem { Text = Loc.T("modules.geometry.workbench.exportMenu") };
        foreach (string format in new[] { "SVG", "PNG", "PDF", "TikZ", "PSTricks", "STL" })
        {
            string value = format;
            var sub = new MenuFlyoutItem { Text = value };
            sub.Click += (_, _) => RunFileAction(() => ExportAsync(value));
            exportSub.Items.Add(sub);
        }
        exportSub.Items.Add(new MenuFlyoutSeparator());
        var animatedGif = new MenuFlyoutItem { Text = Loc.T("modules.geometry.workbench.animatedGif") };
        animatedGif.Click += (_, _) => RunFileAction(ExportGifAsync);
        exportSub.Items.Add(animatedGif);
        fileMenu.Items.Add(exportSub);
        fileMenu.Items.Add(new MenuFlyoutSeparator());
        AddMenuItem(Loc.T("modules.geometry.workbench.useCurrentCanvas"), CaptureTarget);
        fileButton.Flyout = fileMenu;
        leftActions.Children.Add(fileButton);
        leftActions.Children.Add(BuildPerspectiveMenu());

        var examplesButton = new Button { Content = Loc.T("modules.geometry.workbench.commandsAndExamples"), MinHeight = 36, Padding = new Thickness(10, 4, 10, 4) };
        examplesButton.Click += (_, _) => ShowCommandHelp(examplesButton);
        leftActions.Children.Add(examplesButton);
        topBar.Children.Add(leftActions);

        var rightActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        rightActions.Children.Add(_live);
        _insert.Style = Application.Current?.Resources.TryGetValue("AccentButtonStyle", out object accentStyle) == true
            ? accentStyle as Style : null;
        rightActions.Children.Add(_insert);
        Grid.SetColumn(rightActions, 2);
        topBar.Children.Add(rightActions);
        _root.Children.Add(topBar);

        _insert.Click += (_, _) => InsertShape();
        _live.Checked += (_, _) => PreviewCanvas();
        _live.Unchecked += (_, _) => _target?.Controller.ClearExtensionPreview(_previewOwner);

        // --- Row 1: GeoGebra Split Workspace (Left Rail + Sidebar + Full-Bleed Graphics View) ---
        var workspace = new Grid { ColumnSpacing = 0 };
        Grid.SetRow(workspace, 1);
        _root.Children.Add(workspace);

        // Col 0: GeoGebra Vertical Navigation Rail
        var rail = new Grid { Width = 54, Padding = new Thickness(4, 6, 4, 8) };
        rail.RowDefinitions.Add(new() { Height = GridLength.Auto });
        rail.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        rail.RowDefinitions.Add(new() { Height = GridLength.Auto });

        var railStack = new StackPanel { Spacing = 4 };
        var railDefs = new[]
        {
            (Glyphs.Calculator, Loc.T("modules.geometry.workbench.viewAlgebra")),
            (Glyphs.ShapesWpf, Loc.T("modules.geometry.workbench.viewTools")),
            (Glyphs.Settings, Loc.T("modules.geometry.workbench.viewProperties")),
            (Glyphs.Tools, "CAS"),
            (Glyphs.Calculator, Loc.T("modules.geometry.workbench.viewTable")),
            (Glyphs.Tools, Loc.T("modules.geometry.workbench.viewSteps")),
            (Glyphs.Calculator, Loc.T("modules.geometry.workbench.viewProbability")),
            (Glyphs.Calculator, Loc.T("modules.geometry.workbench.viewFunctionTable")),
        };
        var railButtons = new TouchIconButton[railDefs.Length];
        for (int i = 0; i < railDefs.Length; i++)
        {
            var btn = new TouchIconButton
            {
                Glyph = railDefs[i].Item1,
                Label = railDefs[i].Item2,
                IconSize = 18,
                LabelFontSize = 10,
                MinWidth = 46,
                MinHeight = 48,
                Padding = new Thickness(2, 4, 2, 4),
            };
            railButtons[i] = btn;
            railStack.Children.Add(btn);
        }
        rail.Children.Add(new ScrollViewer { Content = railStack, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });

        var collapseBtn = new TouchIconButton
        {
            Glyph = Glyphs.ChevronLeft,
            IconSize = 16,
            MinWidth = 44,
            MinHeight = 44,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        ToolTipService.SetToolTip(collapseBtn, Loc.T("modules.geometry.workbench.toggleSidebar"));
        collapseBtn.Click += (_, _) => ToggleSidebar();
        Grid.SetRow(collapseBtn, 2);
        rail.Children.Add(collapseBtn);
        workspace.Children.Add(rail);

        // Col 1: Sidebar Content (Algebra + Tools + Properties + CAS)
        var sidebarGrid = new Grid { RowSpacing = 6, Padding = new Thickness(6, 4, 8, 6) };
        sidebarGrid.RowDefinitions.Add(new() { Height = GridLength.Auto }); // Compact SegmentedSelector
        sidebarGrid.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) }); // Active tab content
        sidebarGrid.RowDefinitions.Add(new() { Height = GridLength.Auto }); // GeoGebra '+' Formula Entry Card

        // Keep SegmentedSelector with Algebraic(0), Properties(1), CAS(2), Tools(3) or map rail cleanly!
        // Note: WorkbenchDiagnostics uses SegmentedSelector.First() with index 2 = CAS, index 0 = Algebra.
        _sidebarTabs = new SegmentedSelector(new[] { Loc.T("modules.geometry.workbench.viewAlgebra"), Loc.T("modules.geometry.workbench.viewProperties"), "CAS", Loc.T("modules.geometry.workbench.viewTools"), Loc.T("modules.geometry.workbench.viewTable"), Loc.T("modules.geometry.workbench.viewSteps"), Loc.T("modules.geometry.workbench.viewProbability"), Loc.T("modules.geometry.workbench.viewFunctionTable") }, columns: 4);
        AutomationProperties.SetName(_sidebarTabs, Loc.T("modules.geometry.workbench.viewSwitcher"));
        sidebarGrid.Children.Add(_sidebarTabs);

        var toolsPanel = BuildToolsPanel();
        var propertyScroll = new ScrollViewer { Content = _properties, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var casScroll = BuildCasPanel();
        for (int index = 0; index < _analysisSlots.Length; index++) _analysisSlots[index] = new Border();
        FrameworkElement[] sidebarViews = [_objects, propertyScroll, casScroll, toolsPanel, .._analysisSlots];
        foreach (var element in sidebarViews)
        {
            Grid.SetRow(element, 1);
            sidebarGrid.Children.Add(element);
        }

        // Map rail buttons (0=Algebra, 1=Tools->3, 2=Properties->1, 3=CAS->2)
        int[] railToTab = { 0, 3, 1, 2, 4, 5, 6, 7 };
        for (int r = 0; r < railButtons.Length; r++)
        {
            int mapped = railToTab[r];
            railButtons[r].Click += (_, _) => { if (_sidebarCollapsed) ToggleSidebar(); _sidebarTabs.SelectedIndex = mapped; };
        }
        _sidebarTabs.SelectionChanged += () =>
        {
            int idx = _sidebarTabs.SelectedIndex;
            _objects.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
            propertyScroll.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
            casScroll.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
            if (idx == 2) ScheduleCasRefresh();
            toolsPanel.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;
            UpdateAnalysisPanels();
            for (int r = 0; r < railButtons.Length; r++) railButtons[r].IsSelected = railToTab[r] == idx;
            if (idx == 0) DispatchObjectEvent("", "OnAlgebraPanelSelected");
            if (idx == 3) DispatchObjectEvent("", "OnToolsPanelSelected");
            if (idx == 7) DispatchObjectEvent("", "OnTablePanelSelected");
            DispatchObjectEvent("", "OnPerspectiveChange");
        };
        _sidebarTabs.SelectedIndex = 0;
        _properties.Children.Add(new TextBlock { Text = Loc.T("modules.geometry.workbench.selectObjectHint"), TextWrapping = TextWrapping.Wrap, Opacity = 0.72 });
        ShowEmptyCasWorksheet();

        var entryCard = BuildFormulaEntryCard();
        Grid.SetRow(entryCard, 2);
        sidebarGrid.Children.Add(entryCard);

        _sidebarContainer = new Border
        {
            Child = sidebarGrid,
            BorderThickness = new Thickness(1, 0, 1, 0),
            BorderBrush = new SolidColorBrush(Color.FromArgb(30, 128, 128, 128)),
        };
        workspace.Children.Add(_sidebarContainer);

        // Col 2: Full-Bleed GeoGebra Graphics Canvas + Floating Overlays
        var canvasHost = new Grid { Margin = new Thickness(6, 4, 10, 6) };
        BuildGraphicsHost(canvasHost);

        // Floating Bottom-Center Active Tool Banner (GeoGebra style)
        _toolBannerText = new TextBlock { FontSize = 13, MaxWidth = 440, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) };
        _finishTool = new Button { Content = Loc.T("modules.geometry.workbench.done"), MinHeight = 36 };
        _finishTool.Click += (_, _) => Guard(() => CompleteTool(DrawingTools[_activeToolIndex]));
        var cancelTool = new Button
        {
            Content = Loc.T("modules.geometry.workbench.exit"),
            MinHeight = 36,
            Padding = new Thickness(10, 2, 10, 2),
            Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
            Background = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255)),
        };
        cancelTool.Click += (_, _) => SelectTool(0);
        _toolBanner = new Border
        {
            Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 16),
            Padding = new Thickness(14, 6, 8, 6),
            CornerRadius = new CornerRadius(18),
            Background = new SolidColorBrush(Color.FromArgb(228, 30, 41, 59)),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _toolBannerText, _finishTool, cancelTool } },
        };
        canvasHost.Children.Add(_toolBanner);

        var floatingKeyboardBtn = new Button
        {
            Content = Loc.T("modules.geometry.workbench.formulaInput"),
            MinHeight = 44,
            Padding = new Thickness(12, 6, 12, 6),
            Style = Application.Current?.Resources.TryGetValue("IcModuleButtonStyle", out var inputButtonStyle) == true
                ? inputButtonStyle as Style : null,
            AllowFocusOnInteraction = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(14, 0, 0, 14),
        };
        AutomationProperties.SetName(floatingKeyboardBtn, Loc.T("modules.geometry.workbench.toggleFormulaInput"));
        floatingKeyboardBtn.Click += (_, _) => _keyboardDock.IsExpanded = !_keyboardDock.IsExpanded;
        canvasHost.Children.Add(floatingKeyboardBtn);

        // Floating Bottom-Right GeoGebra View Controls (+, -, Home, Settings)
        var viewControls = BuildFloatingViewControls();
        canvasHost.Children.Add(viewControls);

        var graphicsAndAnalysis = BuildAnalysisDock(canvasHost);
        workspace.Children.Add(graphicsAndAnalysis);
        BuildSidebarLayout(workspace, rail, collapseBtn, graphicsAndAnalysis);

        var inputPanel = new Grid { Padding = new Thickness(0, 4, 0, 0) };
        _inputMethod = new SegmentedSelector(new[] { Loc.T("modules.geometry.workbench.mathKeyboard"), Loc.T("modules.geometry.workbench.handwritingBoard") }) { Width = 248, HorizontalAlignment = HorizontalAlignment.Left };
        _inputMethod.SetOptionContent(0, new TextBlock { Text = Loc.T("modules.geometry.workbench.mathKeyboard"), FontSize = 14 }, 44);
        _inputMethod.SetOptionContent(1, new TextBlock { Text = Loc.T("modules.geometry.workbench.handwritingBoard"), FontSize = 14 }, 44);
        var handwritingScroll = new ScrollViewer
        {
            Content = Handwriting,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        inputPanel.Children.Add(Keyboard);
        inputPanel.Children.Add(handwritingScroll);
        _inputMethod.SelectionChanged += () =>
        {
            Keyboard.Visibility = _inputMethod.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            handwritingScroll.Visibility = _inputMethod.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        };
        _inputMethod.SelectedIndex = 0;

        _keyboardDock = new Expander
        {
            Header = _inputMethod,
            Content = inputPanel,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(10, 0, 10, 0),
        };
        AutomationProperties.SetName(_keyboardDock, Loc.T("modules.geometry.workbench.mathKeyboardAndHandwriting"));
        var keyboardHeaderBrush = new SolidColorBrush();
        _keyboardDock.Resources["ExpanderHeaderBackground"] = keyboardHeaderBrush;
        void ApplyInputDockTheme()
        {
            _keyboardDock.Background = ThemeBrushes.Resolve(_keyboardDock, "IcSurfaceBrush");
            _keyboardDock.BorderBrush = ThemeBrushes.Resolve(_keyboardDock, "IcStrokeBrush");
            if (ThemeBrushes.Resolve(_keyboardDock, "IcSurfaceAltBrush") is SolidColorBrush header)
            {
                floatingKeyboardBtn.Background = header;
                keyboardHeaderBrush.Color = header.Color;
            }
        }
        ApplyInputDockTheme();
        _keyboardDock.ActualThemeChanged += (_, _) => ApplyInputDockTheme();
        _inputMethod.SelectionChanged += () => _keyboardDock.IsExpanded = true;
        Grid.SetRow(_keyboardDock, 2);
        _root.Children.Add(_keyboardDock);

        Keyboard.KeyPressed += EnterKey;
        Handwriting.FormulaInserted += (expr, ml) => ApplyHandwritingFormula(expr, ml);

        // --- Row 3: Status Bar ---
        Grid.SetRow(_status, 3);
        _root.Children.Add(_status);

        DeferredLayout.Observe(_root, () =>
        {
            if (_closed) return;
            SyncSidebarLayout();
            inputPanel.MaxHeight = Math.Clamp(_root.ActualHeight * 0.48, 200, 390);
        });
    }

    private void ShowSidebarView(int index)
    {
        if (_sidebarCollapsed) ToggleSidebar();
        _sidebarTabs.SelectedIndex = index;
    }

    private FrameworkElement BuildFormulaEntryCard()
    {
        var cardStack = new StackPanel { Spacing = 6 };

        var entryHeader = new Grid { ColumnSpacing = 6 };
        entryHeader.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        entryHeader.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        entryHeader.Children.Add(new TextBlock
        {
            Text = Loc.T("modules.geometry.workbench.inputFormula"),
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Opacity = 0.78,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var openInkBtn = new Button
        {
            Content = Loc.T("modules.geometry.workbench.handwriting"),
            FontSize = 11,
            MinHeight = 28,
            Padding = new Thickness(8, 2, 8, 2),
        };
        ToolTipService.SetToolTip(openInkBtn, Loc.T("modules.geometry.workbench.openHandwritingBoard"));
        openInkBtn.Click += (_, _) => { _inputMethod.SelectedIndex = 1; _keyboardDock.IsExpanded = true; };
        Grid.SetColumn(openInkBtn, 1);
        entryHeader.Children.Add(openInkBtn);

        cardStack.Children.Add(entryHeader);

        _focused = _input;
        BindEditorEvents(_input, "");
        BindCommandCompletion();
        _input.Submitted += () =>
        {
            if (_sidebarTabs.SelectedIndex == 2 && !_sidebarCollapsed) _ = CalculateCasAsync();
            else ExecuteInput();
        };
        cardStack.Children.Add(_input);

        // Action buttons row
        var actions = new Grid { ColumnSpacing = 6 };
        actions.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var execute = new Button { Content = Loc.T("modules.geometry.workbench.createUpdate"), MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
        execute.Click += (_, _) => ExecuteInput();
        actions.Children.Add(execute);
        var cas = new Button { Content = Loc.T("modules.geometry.workbench.casCalculate"), MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
        cas.Click += async (_, _) => { _sidebarTabs.SelectedIndex = 2; await CalculateCasAsync(); };
        Grid.SetColumn(cas, 1);
        actions.Children.Add(cas);
        cardStack.Children.Add(actions);

        return new Border
        {
            Child = cardStack,
            Padding = new Thickness(10),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(44, 100, 116, 139)),
        };
    }

    private FrameworkElement BuildFloatingViewControls()
    {
        var stack = new StackPanel
        {
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 14, 14),
        };
        Button Pill(string glyph, string tip, Action click)
        {
            var btn = new TouchIconButton
            {
                Glyph = glyph,
                IconSize = 16,
                MinWidth = 40,
                MinHeight = 40,
                CornerRadius = new CornerRadius(20),
                Background = new SolidColorBrush(Color.FromArgb(236, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(64, 100, 116, 139)),
            };
            ToolTipService.SetToolTip(btn, tip);
            btn.Click += (_, _) => click();
            return btn;
        }

        stack.Children.Add(Pill(Glyphs.ZoomIn, Loc.T("modules.geometry.workbench.zoomInView"), () => _view.ZoomIn()));
        stack.Children.Add(Pill(Glyphs.ZoomOut, Loc.T("modules.geometry.workbench.zoomOutView"), () => _view.ZoomOut()));
        stack.Children.Add(Pill(Glyphs.FitPage, Loc.T("modules.geometry.workbench.resetView"), () => _view.ResetView()));

        var settingsBtn = new TouchIconButton
        {
            Glyph = Glyphs.Settings,
            IconSize = 16,
            MinWidth = 40,
            MinHeight = 40,
            CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(Color.FromArgb(236, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(64, 100, 116, 139)),
        };
        ToolTipService.SetToolTip(settingsBtn, Loc.T("modules.geometry.workbench.viewAndGridOptions"));
        AutomationProperties.SetName(settingsBtn, Loc.T("modules.geometry.workbench.viewAndGridOptions"));
        var viewMenu = new MenuFlyout();
        viewMenu.Opening += (_, _) => DispatchEvent("", "OnOpenMenu", "view");
        void ViewOption(string label, Func<ConstructionSnapshot, ConstructionSnapshot> update)
        {
            var item = new MenuFlyoutItem { Text = label };
            item.Click += (_, _) => SaveGraphics(update(ActiveGraphics));
            viewMenu.Items.Add(item);
        }
        ViewOption(Loc.T("modules.geometry.workbench.toggleGrid"), state => state with { Grid = !state.Grid });
        ViewOption(Loc.T("modules.geometry.workbench.toggleAxes"), state => state with { Axes = !state.Axes });
        ViewOption(Loc.T("modules.geometry.workbench.polarGrid"), state => state with { PolarGrid = !state.PolarGrid });
        var pointCapture = new MenuFlyoutSubItem { Text = Loc.T("modules.geometry.workbench.pointSnapping") };
        foreach (var (method, text) in new[] { (GeometryPointCapture.Automatic, Loc.T("modules.geometry.workbench.snapAuto")), (GeometryPointCapture.NearGrid, Loc.T("modules.geometry.workbench.snapNear")),
            (GeometryPointCapture.FixedToGrid, Loc.T("modules.geometry.workbench.snapGrid")), (GeometryPointCapture.Off, Loc.T("modules.geometry.workbench.snapOff")) })
        {
            var item = new RadioMenuFlyoutItem { Text = text, GroupName = "geometry-point-capture" };
            viewMenu.Opening += (_, _) => item.IsChecked = ActiveGraphics.PointCapture == method;
            item.Click += (_, _) => SaveGraphics(ActiveGraphics with { PointCapture = method });
            pointCapture.Items.Add(item);
        }
        viewMenu.Items.Add(pointCapture);
        var secondary = new ToggleMenuFlyoutItem { Text = Loc.T("modules.geometry.workbench.secondGraphicsView") };
        viewMenu.Opening += (_, _) => secondary.IsChecked = Document.State.SecondaryGraphics?.Open == true;
        secondary.Click += (_, _) => SetSecondaryGraphicsOpen(secondary.IsChecked);
        viewMenu.Items.Add(secondary);
        var spatial = new ToggleMenuFlyoutItem { Text = Loc.T("modules.geometry.workbench.standalone3DView") };
        viewMenu.Opening += (_, _) => spatial.IsChecked = Document.State.SpatialGraphics?.Bounds.Open == true;
        spatial.Click += (_, _) => SetSpatialGraphicsOpen(spatial.IsChecked);
        viewMenu.Items.Add(spatial);
        var layoutMenu = new MenuFlyoutSubItem { Text = Loc.T("modules.geometry.workbench.viewArrangement") };
        foreach (var (layout, text) in new[] { (GeometryGraphicsLayout.Automatic, Loc.T("modules.geometry.workbench.arrangementAuto")), (GeometryGraphicsLayout.SideBySide, Loc.T("modules.geometry.workbench.arrangementSideBySide")),
            (GeometryGraphicsLayout.Stacked, Loc.T("modules.geometry.workbench.arrangementStacked")) })
        {
            var item = new RadioMenuFlyoutItem { Text = text, GroupName = "geometry-graphics-layout" };
            viewMenu.Opening += (_, _) => item.IsChecked = Document.State.GraphicsLayout == layout;
            item.Click += (_, _) => SetGraphicsLayout(layout);
            layoutMenu.Items.Add(item);
        }
        viewMenu.Items.Add(layoutMenu);
        var sidebarRight = new ToggleMenuFlyoutItem { Text = Loc.T("modules.geometry.workbench.sidebarRight") };
        viewMenu.Opening += (_, _) => sidebarRight.IsChecked = Document.State.SidebarOnRight;
        sidebarRight.Click += (_, _) => SetSidebarLayout(sidebarRight.IsChecked, Document.State.SidebarWidth);
        viewMenu.Items.Add(sidebarRight);
        AddAnalysisDockMenu(viewMenu);
        viewMenu.Items.Add(new MenuFlyoutSeparator());
        var perspective = new MenuFlyoutItem { Text = Loc.T("modules.geometry.workbench.perspectiveOrOrthographic") };
        perspective.Click += (_, _) => UpdateSpatialGraphics(state => state with { Perspective = !state.Perspective, Oblique = false, Anaglyph = false });
        viewMenu.Items.Add(perspective);
        var oblique = new MenuFlyoutItem { Text = Loc.T("modules.geometry.workbench.obliqueProjection") };
        oblique.Click += (_, _) => UpdateSpatialGraphics(state => state with { Oblique = !state.Oblique, Perspective = false, Anaglyph = false });
        viewMenu.Items.Add(oblique);
        void StereoOption(string label, bool blue)
        {
            var stereo = new ToggleMenuFlyoutItem { Text = label };
            viewMenu.Opening += (_, _) =>
            {
                var state = Document.State;
                var view = state.SpatialGraphics is { Bounds.Open: true } viewport ? viewport.ApplyTo(state) : state;
                stereo.IsChecked = view.ThreeDimensional && view.Anaglyph && view.AnaglyphBlue == blue;
            };
            stereo.Click += (_, _) => UpdateSpatialGraphics(state => state with
                { Anaglyph = stereo.IsChecked, AnaglyphBlue = blue, Perspective = true, Oblique = false }, openLegacyView: true);
            viewMenu.Items.Add(stereo);
        }
        StereoOption(Loc.T("modules.geometry.workbench.redCyan"), false);
        StereoOption(Loc.T("modules.geometry.workbench.redBlue"), true);
        var spatialView = new MenuFlyoutSubItem { Text = Loc.T("modules.geometry.workbench.viewDirection3D") };
        void Direction(string name, double yaw, double pitch)
        {
            var item = new MenuFlyoutItem { Text = name };
            item.Click += (_, _) => UpdateSpatialGraphics(state => state with { Yaw = yaw, Pitch = pitch, Oblique = false }, openLegacyView: true);
            spatialView.Items.Add(item);
        }
        Direction(Loc.T("modules.geometry.workbench.obliqueView"), -.6, .65);
        Direction(Loc.T("modules.geometry.workbench.topView"), 0, Math.PI / 2);
        Direction(Loc.T("modules.geometry.workbench.frontView"), 0, 0);
        Direction(Loc.T("modules.geometry.workbench.sideView"), -Math.PI / 2, 0);
        viewMenu.Items.Add(spatialView);

        var workPlane = new MenuFlyoutSubItem { Text = Loc.T("modules.geometry.workbench.workPlane") };
        void Plane(string name, GeometryWorkPlane plane, double yaw, double pitch)
        {
            var item = new RadioMenuFlyoutItem { Text = name, GroupName = "geometry-work-plane" };
            viewMenu.Opening += (_, _) => item.IsChecked = ActiveGraphics.WorkPlane == plane;
            item.Click += (_, _) =>
            {
                var previous = ActiveGraphics;
                var state = previous with { WorkPlane = plane, WorkPlaneOffset = previous.WorkPlane == plane ? previous.WorkPlaneOffset : 0 };
                var projection = new GeometryProjection(state, Math.Max(1, _view.ActualWidth), Math.Max(1, _view.ActualHeight));
                var center = new Vector2((float)_view.ActualWidth / 2, (float)_view.ActualHeight / 2);
                var normal = ConstructionView.NormalTo(plane);
                if (!projection.TryUnprojectOnPlane(center, normal * state.WorkPlaneOffset, normal, out _))
                    state = state with { Yaw = yaw, Pitch = pitch, Oblique = false };
                SaveGraphics(state);
                RefreshToolBanner();
            };
            workPlane.Items.Add(item);
        }
        Plane(Loc.T("modules.geometry.workbench.planeXY"), GeometryWorkPlane.XY, 0, Math.PI / 2);
        Plane(Loc.T("modules.geometry.workbench.planeXZ"), GeometryWorkPlane.XZ, 0, 0);
        Plane(Loc.T("modules.geometry.workbench.planeYZ"), GeometryWorkPlane.YZ, -Math.PI / 2, 0);
        var offset = new MenuFlyoutItem { Text = Loc.T("modules.geometry.workbench.setWorkPlaneOffset") };
        offset.Click += async (_, _) => await SetWorkPlaneOffsetAsync();
        workPlane.Items.Add(offset);
        viewMenu.Items.Add(workPlane);
        var dragZ = new ToggleMenuFlyoutItem { Text = Loc.T("modules.geometry.workbench.dragPointAlongNormal") };
        dragZ.Click += (_, _) => _view.MoveAlongZAxis = dragZ.IsChecked;
        viewMenu.Opening += (_, _) =>
        {
            workPlane.IsEnabled = dragZ.IsEnabled = ActiveGraphics.ThreeDimensional;
            dragZ.IsChecked = _view.MoveAlongZAxis;
        };
        viewMenu.Items.Add(dragZ);
        viewMenu.Items.Add(new MenuFlyoutSeparator());
        var pluginSettings = new MenuFlyoutItem { Text = Loc.T("modules.geometry.workbench.pluginSettings") };
        pluginSettings.Click += (_, _) => _host.OpenSettingsPage(GeometryDisplaySettings.Page);
        viewMenu.Items.Add(pluginSettings);
        settingsBtn.Flyout = viewMenu;
        stack.Children.Add(settingsBtn);

        return stack;
    }

    private async Task SetWorkPlaneOffsetAsync()
    {
        var graphics = _view;
        var box = new NumberBox { Header = Loc.T("modules.geometry.workbench.offset"), Value = ActiveGraphics.WorkPlaneOffset, Minimum = -1e6, Maximum = 1e6,
            MinWidth = 240, ValidationMode = NumberBoxValidationMode.Disabled };
        var dialog = new ContentDialog { XamlRoot = _root.XamlRoot, Title = Loc.T("modules.geometry.workbench.setWorkPlaneOffsetTitle"), Content = box,
            PrimaryButtonText = Loc.T("modules.geometry.workbench.apply"), CloseButtonText = Loc.T("modules.geometry.workbench.cancel"), DefaultButton = ContentDialogButton.Primary };
        dialog.PrimaryButtonClick += (_, args) => args.Cancel = !double.IsFinite(box.Value) || Math.Abs(box.Value) > 1e6;
        LocalizedTypography.Apply(dialog);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && !_closed && ReferenceEquals(graphics, _view))
        {
            SaveGraphics(ActiveGraphics with { WorkPlaneOffset = box.Value });
            RefreshToolBanner();
        }
    }

    private static TouchIconButton HeaderIconButton(string glyph, string tooltip, Action action)
    {
        var button = new TouchIconButton
        {
            Glyph = glyph,
            IconSize = 17,
            MinWidth = 38,
            MinHeight = 36,
            Padding = new Thickness(6),
        };
        ToolTipService.SetToolTip(button, tooltip);
        AutomationProperties.SetName(button, tooltip);
        button.Click += (_, _) => action();
        return button;
    }

    private void ToggleSidebar()
    {
        _sidebarCollapsed = !_sidebarCollapsed;
        if (!_sidebarCollapsed && _sidebarTabs.SelectedIndex == 2) ScheduleCasRefresh();
        UpdateAnalysisPanels();
        _sidebarContainer.Visibility = _sidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
        SyncSidebarLayout();
        DispatchObjectEvent("", _sidebarCollapsed ? "OnSidePanelClosed" : "OnSidePanelOpened");
    }

    private void ApplyHandwritingFormula(string expression, string mathMl)
    {
        var box = _focused ?? _input;
        Guard(() => box.SetExpression(expression, mathMl));
    }

    private void ExecuteInput()
    {
        Guard(() =>
        {
            string label = Execute(_input.Text);
            if (label.Length > 0) _view.SelectedLabel = label;
            _input.Text = "";
        });
    }

    public string Execute(string input)
    {
        if (!MathSyntax.Call(input, out string command, out _) || !command.Equals("SetEvent", StringComparison.OrdinalIgnoreCase))
            return ExecuteInGraphics(input);
        Document.RunScript(input);
        return "";
    }

    private void HandleControlChange(string label, string definition)
    {
        Guard(() =>
        {
            if (MathSyntax.Call(definition, out string command, out var arguments)
                && command.Equals("SetControlPosition", StringComparison.OrdinalIgnoreCase) && arguments.Length == 2)
            {
                double x = ComputerAlgebra.Real(arguments[0]), y = ComputerAlgebra.Real(arguments[1]);
                Document.Update(label, item => item with { ControlPositionSet = true, ControlX = x, ControlY = y });
                return;
            }
            Document.Update(label, item => item with { Definition = definition });
        });
    }

    private void QueueCalculation()
    {
        if (_closed) return;
        SyncGraphicsLayout();
        SyncGraphicsTools();
        _insert.IsEnabled = false;
        if (Document.IsGestureActive)
        {
            _gestureEvaluationPending = true;
            _interactiveCalculationQueued = true;
            if (_calculation is null && !_debounce.IsRunning) _debounce.Start();
            return;
        }
        _interactiveCalculationQueued = false;
        _calculation?.Cancel();
        _debounce.Stop(); _debounce.Start();
    }

    private bool _viewCalculationPending;
    private bool _viewChangedDuringGesture;
    private bool _gestureEvaluationPending;
    private bool _interactiveCalculationQueued;
    private ConstructionEvaluation _settledEvaluation;
    private int _settledRevision = -1;
    private string _selectedObjectLabel;
    private void ObjectsChanged()
    {
        if (_closed || Evaluation is null || _renderedRevision != Document.EvaluationRevision) return;
        RefreshObjects();
        RenderView();
        _insert.IsEnabled = CanInsert();
        PreviewCanvas();
    }

    private void ViewChanged()
    {
        if (_closed) return;
        SyncGraphicsLayout();
        SyncGraphicsTools();
        if (Document.IsGestureActive) _viewChangedDuringGesture = true;
        else DispatchClientViewChanged();
        if (Evaluation is null) return;
        RenderView();
        if (HasViewDependentObjects())
        {
            if (Document.IsGestureActive)
            {
                _viewCalculationPending = true;
                _insert.IsEnabled = false;
                _target?.Controller.ClearExtensionPreview(_previewOwner);
            }
            else QueueCalculation();
        }
        else PreviewCanvas();
    }

    private bool HasViewDependentObjects()
    {
        if (_viewDependencyRevision != Document.EvaluationRevision)
        {
            _hasViewDependentObjects = ConstructionKernel.HasViewDependentObjects(Document.State);
            _viewDependencyRevision = Document.EvaluationRevision;
        }
        return _hasViewDependentObjects;
    }

    private void EndViewGesture()
    {
        Document.EndGesture();
        if (_viewChangedDuringGesture)
        {
            _viewChangedDuringGesture = false;
            DispatchClientViewChanged();
        }
        DrainEventScripts();
        if (!_viewCalculationPending && !_gestureEvaluationPending) return;
        _viewCalculationPending = false;
        _gestureEvaluationPending = false;
        QueueCalculation();
    }

    public async Task CalculateAsync()
    {
        _debounce.Stop();
        _pending = CalculateCoreAsync();
        while (!_closed)
        {
            var pending = _pending;
            await pending;
            if (_debounce.IsRunning) { _debounce.Stop(); _pending = CalculateCoreAsync(); continue; }
            if (ReferenceEquals(pending, _pending)) return;
        }
    }

    private Task _worker = Task.CompletedTask;
    private async Task CalculateCoreAsync()
    {
        if (_closed) return;
        _debounce.Stop();
        _calculation?.Cancel();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        cancellation.CancelAfter(TimeSpan.FromSeconds(8));
        _calculation = cancellation;
        int revision = Document.EvaluationRevision;
        bool interactive = Document.IsGestureActive;
        _interactiveCalculationQueued = false;
        var snapshot = SamplingGraphics(Document.State);
        var previous = _worker;
        try
        {
            var operation = Task.Run(async () =>
            {
                try { await previous; } catch (Exception) { }
                cancellation.Token.ThrowIfCancellationRequested();
                return _kernel.Evaluate(snapshot, cancellation.Token, interactive);
            }, cancellation.Token);
            _worker = operation;
            var result = await operation;
            if (_closed || cancellation.IsCancellationRequested) return;
            var state = Document.State;
            var sampling = SamplingGraphics(state);
            bool sameRange = snapshot.XMin == sampling.XMin && snapshot.XMax == sampling.XMax
                && snapshot.YMin == sampling.YMin && snapshot.YMax == sampling.YMax;
            bool current = revision == Document.EvaluationRevision && (sameRange || !HasViewDependentObjects());
            if (!current && !(interactive && Document.IsGestureActive && _interactiveCalculationQueued
                && state.Objects.Count == result.Values.Count
                && state.Objects.All(item => result.Values.ContainsKey(item.Label)))) return;
            Evaluation = result; _renderedRevision = current ? revision : -1;
            RefreshObjects(); RenderView();
            _insert.IsEnabled = CanInsert();
            if (current) PreviewCanvas();
            int errors = result.Values.Count(pair => !pair.Value.Defined);
            SetStatus(Loc.T("modules.geometry.workbench.statusSummary", snapshot.Objects.Count, result.EvaluatedObjects, result.Elapsed.TotalMilliseconds.ToString("F0", CultureInfo.CurrentCulture)) + (errors > 0 ? Loc.T("modules.geometry.workbench.statusErrors", errors) : ""));
            if (!interactive)
            {
                ScheduleCasRefresh();
                var previousEvaluation = _settledEvaluation;
                bool runScripts = previousEvaluation is not null && revision != _settledRevision && revision != _suppressScriptsRevision;
                _settledEvaluation = result;
                _settledRevision = revision;
                if (runScripts)
                {
                    var scripts = new List<ScriptInvocation>();
                    foreach (var item in state.Objects)
                    {
                        if (!previousEvaluation.Values.TryGetValue(item.Label, out var before)
                            || !result.Values.TryGetValue(item.Label, out var after) || ReferenceEquals(before, after)) continue;
                        AddEventScripts(scripts, state, "OnUpdate", item.Label, item.OnUpdate);
                        if (before.Kind != after.Kind || before.Defined != after.Defined || before.Display != after.Display
                            || before.Origin != after.Origin || before.Number != after.Number)
                            AddEventScripts(scripts, state, "OnChange", item.Label, item.OnChange);
                    }
                    RunEventScripts(scripts);
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (!_closed && revision == Document.EvaluationRevision) SetStatus(Loc.T("modules.geometry.workbench.calculationCancelled"));
        }
        catch (Exception ex) { if (!_closed && revision == Document.EvaluationRevision) SetStatus(ex.GetBaseException().Message); }
        finally
        {
            if (ReferenceEquals(_calculation, cancellation))
            {
                _calculation = null;
                if (!_closed && Document.IsGestureActive && _interactiveCalculationQueued && !_debounce.IsRunning)
                    _debounce.Start();
            }
            cancellation.Dispose();
        }
    }

    private void RenderView()
    {
        if (Evaluation is null) return;
        var state = Document.State;
        _primaryView.SetConstruction(state, Evaluation, _protocolStep);
        if (state.SecondaryGraphics is { Open: true } second && _secondaryView is not null)
        {
            _secondaryView.SetConstruction(second.ApplyTo(state), Evaluation, _protocolStep);
        }
        if (state.SpatialGraphics is { Bounds.Open: true } spatial && _spatialView is not null)
            _spatialView.SetConstruction(spatial.ApplyTo(state), Evaluation, _protocolStep);
    }

    private void RefreshObjects()
    {
        RefreshAnalysisData();
        _updatingRows = true;
        bool themeChanged = _rowsTheme != _root.ActualTheme;
        _rowsTheme = _root.ActualTheme;
        try
        {
            if (!ReferenceEquals(_algebraSnapshot, Document.State.Objects))
            {
                _algebraSnapshot = Document.State.Objects;
                _algebraObjects = _algebraSnapshot.ToDictionary(item => item.Label, StringComparer.Ordinal);
                if (!_algebraLabels.SequenceEqual(_algebraObjects.Keys, StringComparer.Ordinal))
                {
                    _algebraLabels = _algebraSnapshot.Select(item => item.Label).ToArray();
                    _objects.ItemsSource = _algebraLabels;
                }
            }

            foreach (var entry in _rows)
                if (_algebraObjects.TryGetValue(entry.Key, out var item) && Evaluation.Values.TryGetValue(entry.Key, out var value))
                    RefreshAlgebraRow(entry.Value, item, value, themeChanged);

            if (_view.SelectedLabel is string selected && _algebraObjects.ContainsKey(selected))
                _objects.SelectedItem = selected;
        }
        finally { _updatingRows = false; }
        if (_selectedObjectLabel is not null && !_algebraObjects.ContainsKey(_selectedObjectLabel))
            SelectObject(null);
        else if (_objects.SelectedItem is string selected && selected != _selectedObjectLabel)
            SelectObject(selected);
    }

    private void SelectAlgebraItem(string label)
    {
        if (label is not null && !_algebraObjects.ContainsKey(label)) return;
        if (!Equals(_objects.SelectedItem, label)) _objects.SelectedItem = label;
        else if (_selectedObjectLabel != label) SelectObject(label);
    }

    private void AlgebraContainerChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.ItemContainer is not ListViewItem container) return;
        if (container.Tag is string previous && _rows.TryGetValue(previous, out var existing) && existing.Item == container)
            _rows.Remove(previous);
        container.Tag = null;
        if (container.ContentTemplateRoot is not ContentControl content) return;
        content.Content = null;
        if (args.InRecycleQueue || args.Item is not string label || !_algebraObjects.TryGetValue(label, out var item)
            || Evaluation is null || !Evaluation.Values.TryGetValue(label, out var value)) return;
        var row = CreateAlgebraRow(label, container, content);
        _rows[label] = row;
        RefreshAlgebraRow(row, item, value, true);
        args.Handled = true;
    }

    private void RefreshAlgebraRow(AlgebraRow row, ConstructionObject item, GeometryValue evaluated, bool themeChanged)
    {
        bool definitionChanged = row.Definition != item.Definition;
        bool valueChanged = !ReferenceEquals(row.Value, evaluated);
        bool visible = Evaluation.IsVisible(item);
        if (themeChanged || row.Color != item.Color || row.Visible != visible)
        {
            var brush = new SolidColorBrush(Color.FromArgb(255, (byte)(item.Color >> 16), (byte)(item.Color >> 8), (byte)item.Color));
            row.VisibilityDot.Stroke = brush;
            row.VisibilityDot.Fill = visible ? brush : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            row.Color = item.Color;
            row.Visible = visible;
        }

        bool deferPointFormula = _view.IsDraggingPoint && evaluated.Kind == GeometryKind.Point;
        if (themeChanged || definitionChanged || valueChanged || row.FormulaDeferred != deferPointFormula)
        {
            row.FormulaDeferred = deferPointFormula;
            if (deferPointFormula)
            {
                row.FormulaView.Visibility = Visibility.Collapsed;
                row.FallbackTitle.Visibility = Visibility.Visible;
                row.FallbackTitle.Text = item.Label + " = " + item.Definition;
            }
            else
            {
                string expressionForMath = item.Label + "=" + item.Definition;
                bool hasMath = evaluated.Defined && row.FormulaView.SetExpression(expressionForMath);
                row.FormulaView.Visibility = hasMath ? Visibility.Visible : Visibility.Collapsed;
                row.FallbackTitle.Visibility = hasMath ? Visibility.Collapsed : Visibility.Visible;
                row.FallbackTitle.Text = item.Label + " = " + item.Definition;
            }

            row.ValueText.Text = evaluated.Defined
                ? (string.Equals(evaluated.Display, item.Definition, StringComparison.Ordinal) ? "" : "→ " + evaluated.Display)
                : evaluated.Error;
            row.ValueText.Visibility = string.IsNullOrEmpty(row.ValueText.Text) ? Visibility.Collapsed : Visibility.Visible;
            row.ValueText.Foreground = new SolidColorBrush(evaluated.Defined
                ? _root.ActualTheme == ElementTheme.Dark ? Color.FromArgb(210, 214, 222, 234) : Color.FromArgb(210, 71, 85, 105)
                : Microsoft.UI.Colors.Firebrick);
            row.Definition = item.Definition;
            row.Value = evaluated;
        }

        // GeoGebra inline slider for free scalar parameters!
        bool isFreeScalar = evaluated.Defined && evaluated.Kind == GeometryKind.Scalar
            && double.TryParse(item.Definition, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
        row.SliderPanel.Visibility = isFreeScalar ? Visibility.Visible : Visibility.Collapsed;
        if (isFreeScalar && (valueChanged || row.SliderMin != item.SliderMin
            || row.SliderMax != item.SliderMax || row.SliderStep != item.SliderStep))
        {
            row.SyncingSlider = true;
            try
            {
                row.Slider.Minimum = item.SliderMin;
                row.Slider.Maximum = item.SliderMax;
                row.Slider.StepFrequency = item.SliderStep;
                if (!row.Slider.IsAdjusting) row.Slider.Value = Math.Clamp(evaluated.Number, item.SliderMin, item.SliderMax);
                row.SliderRange.Text = $"{item.SliderMin:G3} .. {item.SliderMax:G3}";
            }
            finally { row.SyncingSlider = false; }
            row.SliderMin = item.SliderMin;
            row.SliderMax = item.SliderMax;
            row.SliderStep = item.SliderStep;
        }
        if (isFreeScalar) row.PlayButton.Glyph = _playing && item.Animate ? Glyphs.Pause : Glyphs.Play;

        if (definitionChanged) ToolTipService.SetToolTip(row.Item, item.Label + " = " + item.Definition);
    }

    private AlgebraRow CreateAlgebraRow(string label, ListViewItem listItem, ContentControl content)
    {
        var dot = new Ellipse { Width = 18, Height = 18, StrokeThickness = 2.2 };
        var visBtn = new Button
        {
            Content = dot,
            MinWidth = 36,
            MinHeight = 36,
            Padding = new Thickness(4),
            CornerRadius = new CornerRadius(18),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetName(visBtn, label + Loc.T("modules.geometry.workbench.visibleSuffix"));
        visBtn.Click += (_, _) =>
        {
            if (!_updatingRows) Document.Update(label, current => current with { Visible = !current.Visible });
        };

        var formulaView = new MathFormulaView(compact: true);
        var fallbackTitle = new TextBlock { FontFamily = new FontFamily("Cambria Math"), FontSize = 16, TextWrapping = TextWrapping.Wrap };
        var valueText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 0) };

        // Inline GeoGebra Slider row
        var playBtn = new TouchIconButton
        {
            Glyph = Glyphs.Play,
            IconSize = 14,
            MinWidth = 34,
            MinHeight = 34,
            Padding = new Thickness(4),
            CornerRadius = new CornerRadius(17),
        };
        var slider = new PointerSlider { Minimum = -5, Maximum = 5, StepFrequency = 0.1, Height = 36, VerticalAlignment = VerticalAlignment.Center };
        var sliderRange = new TextBlock { FontSize = 11, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center };
        var sliderPanel = new Grid { ColumnSpacing = 6, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 0) };
        sliderPanel.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        sliderPanel.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        sliderPanel.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        sliderPanel.Children.Add(playBtn);
        Grid.SetColumn(slider, 1); sliderPanel.Children.Add(slider);
        Grid.SetColumn(sliderRange, 2); sliderPanel.Children.Add(sliderRange);

        // Overflow menu button ("⋯")
        var moreBtn = new Button
        {
            Content = "⋯",
            MinWidth = 32,
            MinHeight = 32,
            Padding = new Thickness(4, 0, 4, 0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Top,
        };
        moreBtn.Click += (_, _) => ShowObjectMenu(moreBtn, label);

        var contentStack = new StackPanel { Spacing = 2 };
        contentStack.Children.Add(formulaView);
        contentStack.Children.Add(fallbackTitle);
        contentStack.Children.Add(valueText);
        contentStack.Children.Add(sliderPanel);

        var cardGrid = new Grid { ColumnSpacing = 6, Padding = new Thickness(4, 6, 4, 6) };
        cardGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        cardGrid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        cardGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        cardGrid.Children.Add(visBtn);
        Grid.SetColumn(contentStack, 1); cardGrid.Children.Add(contentStack);
        Grid.SetColumn(moreBtn, 2); cardGrid.Children.Add(moreBtn);

        var card = new Border
        {
            Child = cardGrid,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(24, 128, 128, 128)),
        };
        card.RightTapped += (_, args) =>
        {
            var point = args.GetPosition(card);
            ShowObjectMenu(card, label, new((float)point.X, (float)point.Y));
            args.Handled = true;
        };
        content.Content = card;
        listItem.Tag = label;
        listItem.Padding = new Thickness(2);
        listItem.HorizontalContentAlignment = HorizontalAlignment.Stretch;

        var row = new AlgebraRow
        {
            Item = listItem,
            VisibilityDot = dot,
            FormulaView = formulaView,
            FallbackTitle = fallbackTitle,
            ValueText = valueText,
            SliderPanel = sliderPanel,
            Slider = slider,
            SliderRange = sliderRange,
            PlayButton = playBtn,
        };

        slider.ValueChanged += (_, _) =>
        {
            if (row.SyncingSlider || _updatingRows) return;
            Document.Update(label, current => current with { Definition = ComputerAlgebra.Number(slider.Value) });
        };
        slider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => Document.BeginGesture()), true);
        slider.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => EndViewGesture()), true);
        slider.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => EndViewGesture()), true);
        playBtn.Click += (_, _) =>
        {
            Document.Update(label, current => current with { Animate = true });
            ToggleAnimation();
        };

        return row;
    }

    private void SelectObject(string label)
    {
        if (_selectedObjectLabel != label)
        {
            if (_selectedObjectLabel is not null) DispatchObjectEvent(_selectedObjectLabel, "OnDeselect");
            _selectedObjectLabel = label;
            if (label is not null) DispatchObjectEvent(label, "OnSelect");
        }
        _primaryView.SelectedLabel = label; _primaryView.InvalidateOverlay();
        if (_secondaryView is not null)
        {
            _secondaryView.SelectedLabel = label;
            _secondaryView.InvalidateOverlay();
        }
        if (_spatialView is not null)
        {
            _spatialView.SelectedLabel = label;
            _spatialView.InvalidateOverlay();
        }
        _focused = _input;
        _properties.Children.Clear();
        var item = Document.State.Objects.FirstOrDefault(item => item.Label == label);
        if (item is null) return;
        _properties.Children.Add(new TextBlock { Text = label, FontSize = 22, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var definition = new MathFormulaEditor(Loc.T("modules.geometry.workbench.objectDefinition"), Loc.T("modules.geometry.workbench.objectDefinition")) { Text = item.Definition };
        BindEditorEvents(definition, label);
        _properties.Children.Add(definition);
        var apply = new Button { Content = Loc.T("modules.geometry.workbench.applyDefinition"), MinHeight = 40 };
        definition.Submitted += () => Guard(() => Document.Update(label, current => current with { Definition = definition.Text }));
        apply.Click += (_, _) => Guard(() => Document.Update(label, current => current with { Definition = definition.Text }));
        _properties.Children.Add(apply);

        void Check(string title, bool value, Func<ConstructionObject, bool, ConstructionObject> update)
        {
            var check = new CheckBox { Content = title, IsChecked = value, MinHeight = 38 };
            check.Checked += (_, _) => Document.Update(label, current => update(current, true));
            check.Unchecked += (_, _) => Document.Update(label, current => update(current, false));
            _properties.Children.Add(check);
        }
        Check(Loc.T("modules.geometry.workbench.pinObject"), item.Fixed, (current, value) => current with { Fixed = value });
        Check(Loc.T("modules.geometry.workbench.showLabel"), item.ShowLabel, (current, value) => current with { ShowLabel = value });
        Check(Loc.T("modules.geometry.workbench.tracePoint"), item.Trace, (current, value) => current with { Trace = value });
        Check(Loc.T("modules.geometry.workbench.showInGraphics1"), !item.HideInPrimaryGraphics, (current, value) => current with { HideInPrimaryGraphics = !value });
        Check(Loc.T("modules.geometry.workbench.showInGraphics2"), item.ShowInSecondaryGraphics, (current, value) => current with { ShowInSecondaryGraphics = value });

        if (!item.Fixed && Evaluation?.Values.TryGetValue(label, out var selectedValue) == true
            && selectedValue.Kind == GeometryKind.Point)
        {
            string attachedPath = ConstructionDocument.AttachedPath(item, selectedValue);
            if (attachedPath is not null)
            {
                var detach = new Button { Content = Loc.T("modules.geometry.workbench.detachConstraint"), MinHeight = 40 };
                detach.Click += async (_, _) =>
                {
                    await CalculateAsync();
                    if (!_closed && Evaluation is not null && _renderedRevision == Document.EvaluationRevision)
                        Guard(() => Document.DetachPoint(Evaluation, label));
                };
                _properties.Children.Add(detach);
            }
            else if (ConstructionDocument.IsFreePoint(item))
            {
                var pathName = new TextBox { Header = Loc.T("modules.geometry.workbench.attachObject"), PlaceholderText = Loc.T("modules.geometry.workbench.enterObjectLabel") };
                var attach = new Button { Content = Loc.T("modules.geometry.workbench.attachToPath"), MinHeight = 40 };
                var attachInside = new Button { Content = Loc.T("modules.geometry.workbench.attachToRegion"), MinHeight = 40 };
                async Task AttachAsync(bool inside)
                {
                    string target = pathName.Text.Trim();
                    await CalculateAsync();
                    if (!_closed && Evaluation is not null && _renderedRevision == Document.EvaluationRevision)
                        Guard(() => Document.AttachPoint(Evaluation, label, target, inside));
                }
                attach.Click += async (_, _) => await AttachAsync(false);
                attachInside.Click += async (_, _) => await AttachAsync(true);
                _properties.Children.Add(pathName);
                _properties.Children.Add(attach);
                _properties.Children.Add(attachInside);
            }
        }

        var colors = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (uint color in new uint[] { 0xFF2269DE, 0xFFBA3847, 0xFF15936F, 0xFF8E4CBD, 0xFFCE7918, 0xFF333333 })
        {
            uint packed = color;
            var button = new Button
            {
                Width = 36,
                Height = 36,
                CornerRadius = new CornerRadius(18),
                Background = new SolidColorBrush(Color.FromArgb(255, (byte)(color >> 16), (byte)(color >> 8), (byte)color)),
            };
            AutomationProperties.SetName(button, Loc.T("modules.geometry.workbench.objectColor") + color.ToString("X8"));
            button.Click += (_, _) => Document.Update(label, current => current with { Color = packed });
            colors.Children.Add(button);
        }
        _properties.Children.Add(colors);
        AddPropertySlider(Loc.T("modules.geometry.plotWindow.lineWidth"), .5, 8, .5, item.LineWidth, value => Document.Update(label, current => current with { LineWidth = value }));
        AddPropertySlider(Loc.T("modules.geometry.workbench.fillOpacity"), 0, 1, .05, item.Opacity, value => Document.Update(label, current => current with { Opacity = value }));
        AddObjectStyleProperties(item);

        if (Evaluation?.Values.TryGetValue(label, out var evaluated) == true && evaluated.Kind == GeometryKind.Scalar
            && double.TryParse(item.Definition, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            AddPropertySlider(Loc.T("modules.geometry.workbench.parameterValue"), item.SliderMin, item.SliderMax, item.SliderStep, evaluated.Number,
                value => Document.Update(label, current => current with { Definition = ComputerAlgebra.Number(value) }));
            Check(Loc.T("modules.geometry.workbench.driveDuringPlayback"), item.Animate, (current, value) => current with { Animate = value });
            Check(Loc.T("modules.geometry.workbench.showSlider"), item.ShowSlider, (current, value) => current with { ShowSlider = value });
            var range = new StackPanel { Spacing = 6 };
            foreach (var option in new[] { (Loc.T("modules.geometry.workbench.min"), item.SliderMin), (Loc.T("modules.geometry.workbench.max"), item.SliderMax), (Loc.T("modules.geometry.workbench.step"), item.SliderStep) })
            {
                string name = option.Item1;
                var number = new NumberBox { Header = name, Value = option.Item2, MinHeight = 40 };
                number.ValueChanged += (_, _) =>
                {
                    if (!double.IsFinite(number.Value)) return;
                    Document.Update(label, current =>
                    {
                        if (name == Loc.T("modules.geometry.workbench.min"))
                            return current with { SliderMin = Math.Min(number.Value, current.SliderMax - .001) };
                        if (name == Loc.T("modules.geometry.workbench.max"))
                            return current with { SliderMax = Math.Max(number.Value, current.SliderMin + .001) };
                        return current with { SliderStep = Math.Clamp(number.Value, .0001, 1e6) };
                    });
                };
                range.Children.Add(number);
            }
            _properties.Children.Add(new Expander { Header = Loc.T("modules.geometry.workbench.sliderRange"), Content = range, HorizontalAlignment = HorizontalAlignment.Stretch });
        }
        if (Evaluation?.Values.TryGetValue(label, out var boolean) == true && boolean.ControlKind == "checkbox")
            Check(Loc.T("modules.geometry.workbench.checkboxValue"), boolean.Number != 0, (current, value) => current with { Definition = "Checkbox(" + (value ? "1" : "0") + ")" });

        var scriptsPanel = new StackPanel { Spacing = 8 };
        foreach (var script in new[]
        {
            (Loc.T("modules.geometry.workbench.onClick"), item.OnClick, "OnClick"), (Loc.T("modules.geometry.workbench.onUpdate"), item.OnUpdate, "OnUpdate"),
            (Loc.T("modules.geometry.workbench.onValueChange"), item.OnChange, "OnChange"), (Loc.T("modules.geometry.workbench.onPointerEnter"), item.OnMouseOver, "OnMouseOver"),
            (Loc.T("modules.geometry.workbench.onPointerLeave"), item.OnMouseOut, "OnMouseOut"), (Loc.T("modules.geometry.workbench.onSelect"), item.OnSelect, "OnSelect"),
            (Loc.T("modules.geometry.workbench.onDeselect"), item.OnDeselect, "OnDeselect"), (Loc.T("modules.geometry.workbench.onDragStart"), item.OnDragStart, "OnDragStart"),
            (Loc.T("modules.geometry.workbench.onDragEnd"), item.OnDragEnd, "OnDragEnd")
        })
        {
            string eventName = script.Item3;
            var box = new TextBox
            {
                Header = script.Item1,
                Text = script.Item2,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 80,
                MaxLength = 4096,
                PlaceholderText = Loc.T("modules.geometry.workbench.eventScriptPlaceholder"),
            };
            box.LostFocus += (_, _) => { if (box.Text != script.Item2) Guard(() => Document.RegisterEvent(label, eventName, box.Text)); };
            scriptsPanel.Children.Add(box);
        }
        var run = new Button { Content = Loc.T("modules.geometry.workbench.runClickEvent"), MinHeight = 40 };
        run.Click += (_, _) => DispatchObjectEvent(label, "OnClick");
        scriptsPanel.Children.Add(run);
        _properties.Children.Add(new Expander { Header = Loc.T("modules.geometry.workbench.eventScript"), Content = scriptsPanel, HorizontalAlignment = HorizontalAlignment.Stretch });
        var remove = new Button { Content = Loc.T("modules.geometry.workbench.deleteObject"), MinHeight = 40 };
        remove.Click += (_, _) => DeleteObject(label);
        _properties.Children.Add(remove);
    }

    private void DispatchObjectEvent(string label, string eventName) => DispatchEvent(label, eventName);

    private void DispatchEvent(string label, string eventName, string argument = null, IReadOnlyDictionary<string, double> fields = null)
    {
        var state = Document.State;
        if (_committingEventScript || (state.EventScripts.Count == 0 && state.AppletListeners.Count == 0 && string.IsNullOrEmpty(label))) return;
        var item = state.Objects.FirstOrDefault(candidate => candidate.Label == label);
        string script = eventName switch
        {
            "OnClick" => item?.OnClick,
            "OnUpdate" => item?.OnUpdate,
            "OnChange" => item?.OnChange,
            "OnMouseOver" => item?.OnMouseOver,
            "OnMouseOut" => item?.OnMouseOut,
            "OnSelect" => item?.OnSelect,
            "OnDeselect" => item?.OnDeselect,
            "OnDragStart" => item?.OnDragStart,
            "OnDragEnd" => item?.OnDragEnd,
            _ => "",
        };
        var scripts = new List<ScriptInvocation>();
        AddEventScripts(scripts, state, eventName, label ?? "", script, argument: argument, fields: fields);
        RunEventScripts(scripts);
    }

    private ConstructionSnapshot _observedConstruction;

    private void DispatchConstructionChanges()
    {
        var previous = _observedConstruction;
        var current = Document.State;
        _observedConstruction = current;
        if (!ReferenceEquals(previous?.CasRows, current.CasRows)
            || !ReferenceEquals(previous?.Objects, current.Objects) && current.CasRows.Any(row => row.SharedObjectId.HasValue))
            ScheduleCasRefresh();
        _primaryView.TrackClientPointer = current.AppletListeners.Any(listener => listener.EventName == "OnClient")
            || current.EventScripts.ContainsKey("onclient") || current.EventScripts.ContainsKey("onmousedown");
        if (_secondaryView is not null) _secondaryView.TrackClientPointer = _primaryView.TrackClientPointer;
        if (_spatialView is not null) _spatialView.TrackClientPointer = _primaryView.TrackClientPointer;
        if (previous is null || _committingEventScript
            || previous.EventScripts.Count + current.EventScripts.Count + previous.AppletListeners.Count + current.AppletListeners.Count == 0)
            return;
        var scripts = new List<ScriptInvocation>();
        if (!ReferenceEquals(previous.Tools, current.Tools) && !previous.Tools.SequenceEqual(current.Tools))
        {
            var oldNames = previous.Tools.Select(tool => tool.Name).ToHashSet(StringComparer.Ordinal);
            var newNames = current.Tools.Select(tool => tool.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var tool in current.Tools)
                if (!oldNames.Contains(tool.Name)) AddEventScripts(scripts, current, "OnAddMacro", "", argument: tool.Name);
            foreach (var tool in previous.Tools)
                if (!newNames.Contains(tool.Name)) AddEventScripts(scripts, current, "OnRemoveMacro", "", argument: tool.Name);
        }
        if (previous.ThreeDimensional != current.ThreeDimensional
            || (previous.SecondaryGraphics?.Open == true) != (current.SecondaryGraphics?.Open == true)
            || (previous.SpatialGraphics?.Bounds.Open == true) != (current.SpatialGraphics?.Bounds.Open == true))
            AddEventScripts(scripts, current, "OnPerspectiveChange", "");
        if (ReferenceEquals(previous.Objects, current.Objects)) { RunEventScripts(scripts); return; }
        if (current.Objects.Count == 0 && previous.Objects.Count > 0)
            AddEventScripts(scripts, previous, "OnClear", "");
        else
        {
            var oldObjects = previous.Objects.ToDictionary(item => item.Label, StringComparer.Ordinal);
            var currentLabels = current.Objects.Select(item => item.Label).ToHashSet(StringComparer.Ordinal);
            var currentIds = current.Objects.Select(item => item.Id).ToHashSet();
            var removed = previous.Objects.Where(item => !currentLabels.Contains(item.Label))
                .GroupBy(item => item.Id).ToDictionary(group => group.Key, group => group.First().Label);
            var deletedLabels = removed.Where(item => !currentIds.Contains(item.Key)).Select(item => item.Value).ToArray();
            if (deletedLabels.Length > 1)
                AddEventScripts(scripts, current, "OnDeleteGeos", "", argument: System.Text.Json.JsonSerializer.Serialize(deletedLabels));
            bool renamed = false;
            foreach (var item in previous.Objects)
                if (!currentLabels.Contains(item.Label) && !currentIds.Contains(item.Id))
                    AddEventScripts(scripts, previous, "OnRemove", item.Label);
            foreach (var item in current.Objects)
            {
                if (oldObjects.TryGetValue(item.Label, out var oldObject))
                {
                    if (item.Color != oldObject.Color || item.LineWidth != oldObject.LineWidth || item.Opacity != oldObject.Opacity
                        || item.Visible != oldObject.Visible || item.ShowLabel != oldObject.ShowLabel
                        || item.LineStyle != oldObject.LineStyle || item.PointStyle != oldObject.PointStyle || item.PointSize != oldObject.PointSize
                        || item.LabelMode != oldObject.LabelMode || item.Caption != oldObject.Caption
                        || item.Fixed != oldObject.Fixed || item.Trace != oldObject.Trace
                        || item.HideInPrimaryGraphics != oldObject.HideInPrimaryGraphics || item.ShowInSecondaryGraphics != oldObject.ShowInSecondaryGraphics
                        || item.HideInSpatialGraphics != oldObject.HideInSpatialGraphics)
                        AddEventScripts(scripts, current, "OnUpdateStyle", item.Label);
                    continue;
                }
                if (removed.TryGetValue(item.Id, out string oldLabel))
                {
                    renamed = true;
                    AddEventScripts(scripts, current, "OnRename", item.Label, previousTarget: oldLabel);
                }
                else AddEventScripts(scripts, current, "OnAdd", item.Label);
            }
            if (renamed) AddEventScripts(scripts, current, "OnRenameComplete", "");
        }
        RunEventScripts(scripts);
    }

    private void DispatchUndoPointStored() => DispatchObjectEvent("", "OnStoreUndo");

    private void BindEditorEvents(MathFormulaEditor editor, string label)
    {
        editor.GotFocus += (_, _) => { _focused = editor; DispatchEvent(label, "OnEditorStart"); };
        editor.LostFocus += (_, _) => DispatchEvent(label, "OnEditorStop");
        editor.CharacterReceived += (_, _) => DispatchEvent(label, "OnEditorKeyTyped");
    }
    private void DispatchHistoryRestored(string eventName)
    {
        ClearToolSelection();
        DispatchObjectEvent("", eventName);
    }
    private void DispatchClientViewChanged()
    {
        var state = ActiveGraphics;
        if (!state.AppletListeners.Any(listener => listener.EventName == "OnClient"))
        {
            DispatchObjectEvent("", "OnViewChanged");
            return;
        }

        var projection = new GeometryProjection(state, Math.Max(1, _view.ActualWidth), Math.Max(1, _view.ActualHeight));
        var origin = projection.Project(default);
        var fields = new Dictionary<string, double>
        {
            ["xZero"] = origin.X,
            ["yZero"] = origin.Y,
            ["yscale"] = projection.Scale,
            ["viewNo"] = _secondaryActive ? 2 : state.ThreeDimensional ? 512 : 1,
        };
        if (state.ThreeDimensional)
        {
            fields["scale"] = projection.Scale;
            fields["zscale"] = projection.Scale;
            fields["zZero"] = 0;
            fields["xAngle"] = state.Pitch * 180 / Math.PI;
            fields["zAngle"] = state.Yaw * 180 / Math.PI;
        }
        else fields["xscale"] = projection.Scale;
        DispatchEvent("", "OnViewChanged", fields: fields);
    }

    private void DispatchExportStarted(string format)
        => DispatchEvent("", "OnExport", System.Text.Json.JsonSerializer.Serialize(new[] { format.ToLowerInvariant() }));

    private sealed record ScriptInvocation(string Code, string EventName, string Target, string PreviousTarget,
        string Argument = null, IReadOnlyDictionary<string, double> Fields = null);

    private static void AddEventScripts(List<ScriptInvocation> scripts, ConstructionSnapshot state,
        string eventName, string target, string objectScript = null, string previousTarget = "", string argument = null,
        IReadOnlyDictionary<string, double> fields = null)
    {
        if (!string.IsNullOrWhiteSpace(objectScript)) scripts.Add(new(objectScript, eventName, target, previousTarget, argument));
        if (state.AppletListeners.Any(listener => listener.EventName == eventName || listener.EventName == "OnClient"))
            scripts.Add(new(null, eventName, target, previousTarget, argument, fields));
        if (state.EventScripts.Count == 0) return;
        if (state.EventScripts.TryGetValue(eventName.ToLowerInvariant(), out string globalScript))
            scripts.Add(new(globalScript, eventName, target, previousTarget, argument));
        if (state.EventScripts.TryGetValue("onclient", out string clientScript))
            scripts.Add(new(clientScript, eventName, target, previousTarget, argument));
    }

    private void AddPropertySlider(string title, double min, double max, double step, double value, Action<double> changed)
    {
        var slider = new PointerSlider { Header = title, Minimum = min, Maximum = max, StepFrequency = step, Value = Math.Clamp(value, min, max), MinHeight = 44 };
        slider.ValueChanged += (_, _) => changed(slider.Value);
        slider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => Document.BeginGesture()), true);
        slider.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => EndViewGesture()), true);
        slider.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => EndViewGesture()), true);
        _properties.Children.Add(slider);
    }

    private void ToggleAnimation()
    {
        if (_playing) { StopAnimation(); RefreshObjects(); return; }
        if (!Document.State.Objects.Any(item => item.Animate))
        {
            SetStatus(Loc.T("modules.geometry.workbench.playbackHint")); return;
        }
        Document.BeginGesture(); _playing = true; _animationTime = DateTime.UtcNow; _animation.Start();
        RefreshObjects();
    }

    private void Animate()
    {
        if (!_playing || _renderedRevision != Document.EvaluationRevision) return;
        double elapsed = Math.Clamp((DateTime.UtcNow - _animationTime).TotalSeconds, 0, .3);
        _animationTime = DateTime.UtcNow;
        foreach (var item in Document.State.Objects.Where(item => item.Animate).ToArray())
        {
            if (!double.TryParse(item.Definition, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)) continue;
            double span = item.SliderMax - item.SliderMin;
            double next = item.SliderMin + (value - item.SliderMin + span * elapsed / 8) % span;
            Document.Update(item.Label, current => current with { Definition = ComputerAlgebra.Number(next) });
        }
    }

    private void StopAnimation()
    {
        _animation.Stop();
        if (!_playing) return;
        Document.EndGesture();
        _playing = false;
        DrainEventScripts();
        if (!_gestureEvaluationPending) return;
        _gestureEvaluationPending = false;
        QueueCalculation();
    }
    private readonly Queue<IReadOnlyList<ScriptInvocation>> _scriptQueue = new();
    private bool _scriptsBusy;
    private bool _committingEventScript;
    private void RunEventScripts(IReadOnlyList<ScriptInvocation> scripts)
    {
        if (_closed || scripts.Count == 0) return;
        _scriptQueue.Enqueue(scripts);
        DrainEventScripts();
    }

    private async void DrainEventScripts()
    {
        if (_scriptsBusy || _closed || Document.IsGestureActive) return;
        _scriptsBusy = true;
        try
        {
            while (!_closed && !Document.IsGestureActive && _scriptQueue.TryPeek(out var scripts))
            {
                var snapshot = Document.State;
                try
                {
                    var updated = await Task.Run(() =>
                    {
                        var transaction = new ConstructionDocument();
                        transaction.Load(snapshot);
                        foreach (var script in scripts)
                        {
                            _lifetime.Token.ThrowIfCancellationRequested();
                            if (script.Code is null) transaction.RunAppletEvent(script.EventName, script.Target, script.PreviousTarget, script.Argument, script.Fields);
                            else transaction.RunScript(script.Code, script.EventName, script.Target, script.PreviousTarget, script.Argument);
                        }
                        return transaction.State;
                    }, _lifetime.Token);
                    if (_closed) return;
                    if (!_scriptQueue.TryPeek(out var pending) || !ReferenceEquals(pending, scripts)) continue;
                    if (Document.IsGestureActive) break;
                    if (!ReferenceEquals(snapshot, Document.State)) continue;
                    _scriptQueue.Dequeue();
                    if (!ReferenceEquals(snapshot, updated))
                    {
                        _committingEventScript = true;
                        try { Document.ApplyEventResult(updated); }
                        finally { _committingEventScript = false; }
                        _suppressScriptsRevision = Document.EvaluationRevision;
                    }
                }
                catch (Exception ex) when (!_lifetime.IsCancellationRequested)
                {
                    if (!_scriptQueue.TryPeek(out var pending) || !ReferenceEquals(pending, scripts)) continue;
                    _scriptQueue.Dequeue();
                    SetStatus(ex.GetBaseException().Message);
                }
            }
        }
        catch (OperationCanceledException) { }
        finally { _scriptsBusy = false; }
    }
    private static string Coordinates(GeoVector p) => "(" + ComputerAlgebra.Number(p.X) + "," + ComputerAlgebra.Number(p.Y) + (p.Z == 0 ? ")" : "," + ComputerAlgebra.Number(p.Z) + ")");
    private void Guard(Action action) { try { action(); } catch (Exception ex) { SetStatus(ex.GetBaseException().Message); } }
    private void SetStatus(string text) { if (!_closed) _status.Text = text; }

    private void EnterKey(string key) => Guard(() => (_focused ?? _input).EnterKey(key));

    private void DisposeWorkbench()
    {
        if (_closed) return;
        _closed = true; StopAnimation(); _lifetime.Cancel(); _calculation?.Cancel(); _debounce.Stop();
        _toolDialog?.Hide();
        _renameDialog?.Hide();
        _geometryContextMenu?.Hide();
        CloseCompletion();
        _protocol?.Stop();
        _probability?.Dispose();
        _functionTable?.Stop();
        _casRefresh.Stop();
        _casCalculation?.Cancel();
        _scriptQueue.Clear();
        Document.EvaluationChanged -= QueueCalculation;
        Document.ObjectsChanged -= ObjectsChanged;
        Document.ViewChanged -= ViewChanged;
        Document.Changed -= DispatchConstructionChanges;
        Document.UndoPointStored -= DispatchUndoPointStored;
        Document.HistoryRestored -= DispatchHistoryRestored;
        _host.TargetChanged -= TargetChanged;
        _display.Changed -= ApplyDisplaySettings;
        _target?.Controller.ClearExtensionPreview(_previewOwner);
        _primaryView.Dispose(); _secondaryView?.Dispose(); _spatialView?.Dispose(); Handwriting.Dispose();
    }
}

