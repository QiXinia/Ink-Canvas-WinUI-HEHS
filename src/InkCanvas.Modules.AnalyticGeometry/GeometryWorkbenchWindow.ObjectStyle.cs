using InkCanvas.AnalyticGeometry.Construction;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.AnalyticGeometry;

public sealed partial class GeometryWorkbenchWindow
{
    private void AddObjectStyleProperties(ConstructionObject item)
    {
        var panel = new StackPanel { Spacing = 8 };
        var value = Evaluation?.Values.GetValueOrDefault(item.Label);
        if (value?.Kind is GeometryKind.Point or GeometryKind.List)
        {
            var points = new[] { "实心圆点", "叉号", "空心圆", "加号", "实心菱形", "空心菱形", "向上三角",
                "向下三角", "向右三角", "向左三角", "无描边实心圆点" };
            AddOptions("点形状", (int)item.PointStyle, points,
                (current, index) => current with { PointStyle = (GeometryPointStyle)index });
            var size = new NumberBox { Header = "点半径", Minimum = 1, Maximum = 24, SmallChange = 1,
                Value = GeometryObjectStyle.Radius(item), MinHeight = 40, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
            size.ValueChanged += (_, _) =>
            {
                if (double.IsFinite(size.Value))
                    Guard(() => Document.Update(item.Label, current => current with { PointSize = Math.Clamp(size.Value, 1, 24) }));
            };
            panel.Children.Add(size);
        }
        if (value?.Kind is not (GeometryKind.Point or GeometryKind.Scalar or GeometryKind.Image or GeometryKind.Text or GeometryKind.Boolean))
            AddOptions("线型", (int)item.LineStyle, ["实线", "长虚线", "短虚线", "点线", "点划线"],
                (current, index) => current with { LineStyle = (GeometryLineStyle)index });
        AddOptions("标签内容", item.LabelMode == GeometryLabelMode.CaptionAndValue ? 4 : (int)item.LabelMode,
            ["名称", "名称和值", "值", "标题", "标题和值"],
            (current, index) => current with { LabelMode = index == 4 ? GeometryLabelMode.CaptionAndValue : (GeometryLabelMode)index });
        var caption = new TextBox { Header = "标题", Text = item.Caption ?? "", MaxLength = 1024, MinHeight = 40 };
        caption.LostFocus += (_, _) => Guard(() => Document.Update(item.Label, current => current with
        {
            Caption = caption.Text.Length == 0 ? null : caption.Text,
        }));
        panel.Children.Add(caption);
        _properties.Children.Add(new Expander { Header = "线型、点和标签", Content = panel, HorizontalAlignment = HorizontalAlignment.Stretch });

        void AddOptions(string title, int selected, string[] options, Func<ConstructionObject, int, ConstructionObject> change)
        {
            var combo = new ComboBox { Header = title, ItemsSource = options, SelectedIndex = selected, MinHeight = 42,
                HorizontalAlignment = HorizontalAlignment.Stretch };
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedIndex >= 0) Guard(() => Document.Update(item.Label, current => change(current, combo.SelectedIndex)));
            };
            panel.Children.Add(combo);
        }
    }
}
