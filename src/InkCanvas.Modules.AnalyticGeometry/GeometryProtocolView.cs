using System.Collections.ObjectModel;
using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using VirtualKey = Windows.System.VirtualKey;

namespace InkCanvas.Modules.AnalyticGeometry;

internal sealed class GeometryProtocolView : UserControl
{
    private sealed record Step(int Number, string Label, string Definition, string Value)
    {
        public override string ToString() => $"{Number}  {Label} = {Definition}" + (Value.Length > 0 ? $"   ·   {Value}" : "");
    }

    private readonly ListView _rows = new()
    {
        SelectionMode = ListViewSelectionMode.Single, CanDragItems = true, CanReorderItems = true, AllowDrop = true,
    };
    private readonly TextBlock _position = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherQueueTimer _playback;
    private readonly Action<int> _changed;
    private readonly ConstructionDocument _document;
    private readonly TouchIconButton _play;
    private bool _syncing;
    private int _step;
    private Step[] _steps = [];
    private ObservableCollection<Step> _reorderable = [];
    private bool _dragging;
    private int[] _breakpoints = [];
    private bool _breakpointsOnly;
    private List<ConstructionObject> _source;
    private ConstructionEvaluation _evaluation;

    public GeometryProtocolView(DispatcherQueue queue, ConstructionDocument document, Action<string> properties,
        Action<int> changed, Action<Action> guard, Action export)
    {
        _changed = changed;
        _document = document;
        AutomationProperties.SetName(_rows, Loc.T("modules.geometry.protocolView.stepsList"));
        _playback = queue.CreateTimer();
        _playback.Interval = TimeSpan.FromSeconds(1);
        _playback.Tick += (_, _) =>
        {
            SetStep(NextStep());
            if (_step == _steps.Length) Stop();
        };
        var body = new Grid { RowSpacing = 6 };
        body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        body.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        var bar = new WrapPanel { Spacing = 3 };
        Button(Glyphs.ChevronLeft, Loc.T("modules.geometry.protocolView.firstStep"), () => Jump(0));
        Button(Glyphs.ChevronUp, Loc.T("modules.geometry.protocolView.previousStep"), () => Jump(_breakpointsOnly
            ? _breakpoints.LastOrDefault(step => step < _step) : _step - 1));
        _play = Button(Glyphs.Play, Loc.T("modules.geometry.protocolView.play"), () =>
        {
            if (_playback.IsRunning) { Stop(); return; }
            if (_steps.Length == 0) return;
            if (_step >= _steps.Length) SetStep(0);
            _play.Glyph = Glyphs.Pause;
            _playback.Start();
        });
        Button(Glyphs.ChevronDown, Loc.T("modules.geometry.protocolView.nextStep"), () => Jump(NextStep()));
        Button(Glyphs.ChevronRight, Loc.T("modules.geometry.protocolView.showAll"), () => Jump(_steps.Length));
        bar.Children.Add(_position);
        body.Children.Add(bar);
        var operations = new MenuFlyout();
        var breakpoint = new ToggleMenuFlyoutItem { Text = Loc.T("modules.geometry.protocolView.breakpoint") };
        breakpoint.Click += (_, _) => WithStep(step => _document.Update(step.Label,
            item => item with { ProtocolBreakpoint = breakpoint.IsChecked }));
        var grouped = new ToggleMenuFlyoutItem { Text = Loc.T("modules.geometry.protocolView.playToBreakpoint") };
        grouped.Click += (_, _) => _breakpointsOnly = grouped.IsChecked;
        operations.Items.Add(breakpoint);
        operations.Items.Add(grouped);
        Entry(Loc.T("modules.geometry.protocolView.moveStepUp"), () => Move(-1));
        Entry(Loc.T("modules.geometry.protocolView.moveStepDown"), () => Move(1));
        Entry(Loc.T("modules.geometry.protocolView.editObject"), () => WithStep(step => properties(step.Label)));
        Entry(Loc.T("modules.geometry.protocolView.deleteStep"), () => WithStep(step => _document.DeleteWithDependents(step.Label)));
        operations.Items.Add(new MenuFlyoutSeparator());
        Entry(Loc.T("modules.geometry.protocolView.exportHtml"), export);
        operations.Opening += (_, _) =>
        {
            var selected = _rows.SelectedItem as Step;
            breakpoint.IsEnabled = selected is not null;
            breakpoint.IsChecked = selected is not null && _document.State.Objects.Any(item => item.Label == selected.Label && item.ProtocolBreakpoint);
        };
        bar.Children.Add(new Button { Content = Loc.T("modules.geometry.protocolView.stepActions"), Flyout = operations, MinHeight = 40 });
        _rows.SelectionChanged += (_, _) =>
        {
            if (!_syncing && !_dragging && _rows.SelectedItem is Step step) Jump(step.Number, scroll: false);
        };
        _rows.DragItemsStarting += (_, args) =>
        {
            if (args.Items.Count != 1) { args.Cancel = true; return; }
            Stop();
            _dragging = true;
            args.Data.RequestedOperation = DataPackageOperation.Move;
        };
        _rows.DragItemsCompleted += (_, args) =>
        {
            _dragging = false;
            bool moved = false;
            if (args.DropResult == DataPackageOperation.Move && args.Items.FirstOrDefault() is Step step)
            {
                int destination = _reorderable.IndexOf(step);
                if (destination >= 0 && destination != step.Number - 1 && ReferenceEquals(_source, document.State.Objects))
                    guard(() =>
                    {
                        _document.MoveConstructionStep(step.Label, destination);
                        moved = true;
                        Jump(destination + 1);
                    });
            }
            if (!moved) SetItems();
        };
        _rows.DoubleTapped += (_, _) => { if (_rows.SelectedItem is Step step) properties(step.Label); };
        _rows.KeyDown += (_, args) =>
        {
            if (args.Key is not (VirtualKey.Home or VirtualKey.End)) return;
            args.Handled = true;
            Jump(args.Key == VirtualKey.Home ? 0 : _steps.Length);
        };
        Grid.SetRow(_rows, 1);
        body.Children.Add(_rows);
        Content = body;
        ShowPosition();

        void Entry(string text, Action action)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (_, _) => guard(action);
            operations.Items.Add(item);
        }
        void WithStep(Action<Step> action)
        {
            if (_rows.SelectedItem is Step step) action(step);
        }
        void Move(int delta) => WithStep(step =>
        {
            int destination = step.Number - 1 + delta;
            if (destination < 0 || destination >= _steps.Length) return;
            _document.MoveConstructionStep(step.Label, destination);
            Jump(destination + 1);
        });

        TouchIconButton Button(string glyph, string name, Action action)
        {
            var button = new TouchIconButton { Glyph = glyph, MinWidth = 40, MinHeight = 40 };
            AutomationProperties.SetName(button, name);
            ToolTipService.SetToolTip(button, name);
            button.Click += (_, _) => action();
            bar.Children.Add(button);
            return button;
        }
    }

    public void Update(ConstructionSnapshot state, ConstructionEvaluation evaluation, int step)
    {
        if (_dragging) return;
        if (!ReferenceEquals(_source, state.Objects) || !ReferenceEquals(_evaluation, evaluation))
        {
            _source = state.Objects;
            _evaluation = evaluation;
            _breakpoints = state.Objects.Select((item, index) => item.ProtocolBreakpoint ? index + 1 : 0)
                .Where(position => position > 0).ToArray();
            _steps = state.Objects.Select((item, index) =>
            {
                GeometryValue value = null;
                evaluation?.Values.TryGetValue(item.Label, out value);
                string display = value is { Defined: true } && value.Display != item.Definition ? value.Display : "";
                return new Step(index + 1, item.Label, (item.ProtocolBreakpoint ? "● " : "") + item.Definition, display);
            }).ToArray();
            SetItems();
        }
        _step = Math.Clamp(step, 0, _steps.Length);
        ShowPosition();
    }

    private void SetItems()
    {
        _syncing = true;
        _reorderable = new(_steps);
        _rows.ItemsSource = _reorderable;
        _syncing = false;
        ShowPosition();
    }

    public void Stop()
    {
        _playback.Stop();
        _play.Glyph = Glyphs.Play;
    }

    private int NextStep() => _breakpointsOnly
        ? _breakpoints.FirstOrDefault(step => step > _step, _steps.Length) : _step + 1;

    private void Jump(int step, bool scroll = true)
    {
        Stop();
        SetStep(step, scroll);
    }

    private void SetStep(int step, bool scroll = true)
    {
        _step = Math.Clamp(step, 0, _steps.Length);
        ShowPosition();
        if (scroll && _rows.SelectedItem is { } item) _rows.ScrollIntoView(item);
        _changed(_step == _steps.Length ? int.MaxValue : _step);
    }

    private void ShowPosition()
    {
        _syncing = true;
        _rows.SelectedIndex = _step - 1;
        _position.Text = $"{_step} / {_steps.Length}";
        _syncing = false;
    }
}
