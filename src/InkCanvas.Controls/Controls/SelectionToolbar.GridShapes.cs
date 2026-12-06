using InkCanvas.Core.Localization;
using InkCanvas.Core.Shapes;
using InkCanvas.Ink;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.Controls.Controls;

public sealed partial class SelectionToolbar
{
    private Guid? _gridOptionsGroup;

    private void UpdateGridOptionsPanel()
    {
        var selected = Controller.SelectedGridShape;
        if (_gridOptionsGroup is { } group && selected?.Id != group) ClosePanels();
        if (selected is not { } grid || !Controller.TakeGridOptionsRequest(grid.Id)) return;
        if (_collapsed) ToggleCollapsed();
        ShowGridOptions();
    }

    private void ShowGridOptions()
    {
        var controller = Controller;
        if (controller.SelectedGridShape is not { } grid) return;
        string title = grid.Definition.Kind switch
        {
            ShapeKind.SquareGrid => Loc.T("controls.selectionToolbar.gridSettings"),
            ShapeKind.RuledLines => Loc.T("controls.selectionToolbar.ruledLineSettings"),
            ShapeKind.TableGrid => Loc.T("controls.selectionToolbar.tableSettings"),
            _ => Loc.T("controls.selectionToolbar.polarGridSettings"),
        };
        ToggleSection("grid", title, () => BuildGridOptions(controller, grid.Id, grid.Definition));
    }

    private UIElement BuildGridOptions(InkController controller, Guid id, ShapeDefinition definition)
    {
        _gridOptionsGroup = id;
        var options = (definition.GridOptions ?? GridShapeOptions.Default).Normalize();
        var panel = new StackPanel { MinWidth = 236, Spacing = 4, Padding = new Thickness(8, 4, 8, 8) };
        var sliders = new List<(PointerSlider Slider, Func<GridShapeOptions, int> Get)>();
        object gesture = null;
        GridShapeOptions? pending = null;
        bool refreshing = false;

        switch (definition.Kind)
        {
            case ShapeKind.TableGrid:
                AddSlider(Loc.T("controls.selectionToolbar.rows"), 1, GridShapeOptions.MaximumTableDivisions, value => value.Rows, (value, rows) => value with { Rows = rows });
                AddSlider(Loc.T("controls.selectionToolbar.columns"), 1, GridShapeOptions.MaximumTableDivisions, value => value.Columns, (value, columns) => value with { Columns = columns });
                break;
            case ShapeKind.PolarGrid:
                AddSlider(Loc.T("controls.selectionToolbar.rings"), 1, GridShapeOptions.MaximumRings, value => value.Rings, (value, rings) => value with { Rings = rings });
                AddSlider(Loc.T("controls.selectionToolbar.sectors"), 2, GridShapeOptions.MaximumSectors, value => value.Sectors, (value, sectors) => value with { Sectors = sectors });
                break;
            default:
                AddSlider(definition.Kind == ShapeKind.SquareGrid ? Loc.T("controls.selectionToolbar.gridWidth") : Loc.T("controls.selectionToolbar.lineSpacing"),
                    GridShapeOptions.MinimumSpacing, GridShapeOptions.MaximumSpacing,
                    value => value.Spacing, (value, spacing) => value with { Spacing = spacing }, " DIP");
                break;
        }

        _refreshProperties = () =>
        {
            if (pending.HasValue || gesture is not null || controller.SelectedGridShape is not { } selected || selected.Id != id) return;
            options = (selected.Definition.GridOptions ?? GridShapeOptions.Default).Normalize();
            refreshing = true;
            foreach (var (slider, get) in sliders) slider.Value = get(options);
            refreshing = false;
        };
        panel.Unloaded += (_, _) => { CancelFrame(); EndGesture(); };
        return panel;

        void AddSlider(string name, int minimum, int maximum, Func<GridShapeOptions, int> get,
            Func<GridShapeOptions, int, GridShapeOptions> update, string unit = "")
        {
            var label = new TextBlock { Text = name };
            var value = new TextBlock { HorizontalAlignment = HorizontalAlignment.Right };
            var caption = new Grid { Children = { label, value } };
            var slider = new PointerSlider
            {
                Minimum = minimum, Maximum = maximum, StepFrequency = 1, SmallChange = 1, LargeChange = 4,
                Value = get(options), Margin = new Thickness(0, -4, 0, 0),
            };
            value.Text = get(options) + unit;
            AutomationProperties.SetName(slider, name);
            sliders.Add((slider, get));
            slider.ValueChanged += (_, args) =>
            {
                int next = (int)Math.Round(args.NewValue);
                value.Text = next + unit;
                if (refreshing) return;
                options = update(options, next);
                if (!slider.IsAdjusting)
                {
                    controller.AdjustGridShape(id, options);
                    return;
                }
                gesture ??= new object();
                if (!pending.HasValue) CompositionTarget.Rendering += ApplyFrame;
                pending = options;
            };
            slider.AdjustmentCompleted += () =>
            {
                ApplyFrame(null, null);
                EndGesture();
            };
            panel.Children.Add(caption);
            panel.Children.Add(slider);
        }

        void ApplyFrame(object sender, object args)
        {
            var next = pending;
            CancelFrame();
            if (next.HasValue) controller.AdjustGridShape(id, next.Value, gesture);
        }

        void CancelFrame()
        {
            CompositionTarget.Rendering -= ApplyFrame;
            pending = null;
        }

        void EndGesture()
        {
            if (gesture is not null) controller.EndGridShapeAdjustment(gesture);
            gesture = null;
        }
    }
}
