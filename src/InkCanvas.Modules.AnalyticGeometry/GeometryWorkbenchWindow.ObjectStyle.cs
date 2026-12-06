using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Core.Localization;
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
            var points = new[] { Loc.T("modules.geometry.objectStyle.solidCircle"), Loc.T("modules.geometry.objectStyle.cross"), Loc.T("modules.geometry.objectStyle.hollowCircle"), Loc.T("modules.geometry.objectStyle.plus"), Loc.T("modules.geometry.objectStyle.solidDiamond"), Loc.T("modules.geometry.objectStyle.hollowDiamond"), Loc.T("modules.geometry.objectStyle.triangleUp"),
                Loc.T("modules.geometry.objectStyle.triangleDown"), Loc.T("modules.geometry.objectStyle.triangleRight"), Loc.T("modules.geometry.objectStyle.triangleLeft"), Loc.T("modules.geometry.objectStyle.solidCircleNoStroke") };
            AddOptions(Loc.T("modules.geometry.objectStyle.pointShape"), (int)item.PointStyle, points,
                (current, index) => current with { PointStyle = (GeometryPointStyle)index });
            var size = new NumberBox { Header = Loc.T("modules.geometry.objectStyle.pointRadius"), Minimum = 1, Maximum = 24, SmallChange = 1,
                Value = GeometryObjectStyle.Radius(item), MinHeight = 40, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
            size.ValueChanged += (_, _) =>
            {
                if (double.IsFinite(size.Value))
                    Guard(() => Document.Update(item.Label, current => current with { PointSize = Math.Clamp(size.Value, 1, 24) }));
            };
            panel.Children.Add(size);
        }
        if (value?.Kind is not (GeometryKind.Point or GeometryKind.Scalar or GeometryKind.Image or GeometryKind.Text or GeometryKind.Boolean))
            AddOptions(Loc.T("modules.geometry.objectStyle.lineStyle"), (int)item.LineStyle, [Loc.T("modules.geometry.objectStyle.solid"), Loc.T("modules.geometry.objectStyle.longDash"), Loc.T("modules.geometry.objectStyle.shortDash"), Loc.T("modules.geometry.objectStyle.dotted"), Loc.T("modules.geometry.objectStyle.dashDot")],
                (current, index) => current with { LineStyle = (GeometryLineStyle)index });
        AddOptions(Loc.T("modules.geometry.objectStyle.labelContent"), item.LabelMode == GeometryLabelMode.CaptionAndValue ? 4 : (int)item.LabelMode,
            [Loc.T("modules.geometry.objectStyle.name"), Loc.T("modules.geometry.objectStyle.nameAndValue"), Loc.T("modules.geometry.objectStyle.value"), Loc.T("modules.geometry.objectStyle.caption"), Loc.T("modules.geometry.objectStyle.captionAndValue")],
            (current, index) => current with { LabelMode = index == 4 ? GeometryLabelMode.CaptionAndValue : (GeometryLabelMode)index });
        var caption = new TextBox { Header = Loc.T("modules.geometry.objectStyle.caption"), Text = item.Caption ?? "", MaxLength = 1024, MinHeight = 40 };
        caption.LostFocus += (_, _) => Guard(() => Document.Update(item.Label, current => current with
        {
            Caption = caption.Text.Length == 0 ? null : caption.Text,
        }));
        panel.Children.Add(caption);
        _properties.Children.Add(new Expander { Header = Loc.T("modules.geometry.objectStyle.linePointLabel"), Content = panel, HorizontalAlignment = HorizontalAlignment.Stretch });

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
