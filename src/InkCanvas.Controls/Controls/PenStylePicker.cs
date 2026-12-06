using InkCanvas.Core.Localization;
using InkCanvas.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Controls.Controls;

/// <summary>Compact pen-style choices sharing the palette's live stroke preview.</summary>
public sealed class PenStylePicker : UserControl
{
    private readonly SegmentedSelector _selector = new(OriginalMenuCatalog.PenStyles, columns: 4);
    public event Action SelectionChanged;

    public PenStylePicker()
    {
        AutomationProperties.SetName(this, Loc.T("controls.penStylePicker.name"));
        string[] descriptions =
        {
            Loc.T("controls.penStylePicker.desc0"),
            Loc.T("controls.penStylePicker.desc1"),
            Loc.T("controls.penStylePicker.desc2"),
            Loc.T("controls.penStylePicker.desc3"),
            Loc.T("controls.penStylePicker.desc4"),
            Loc.T("controls.penStylePicker.desc5"),
            Loc.T("controls.penStylePicker.desc6"),
            Loc.T("controls.penStylePicker.desc7"),
        };
        for (int index = 0; index < OriginalMenuCatalog.PenStyles.Count; index++)
        {
            var icon = new PenStyleIcon(index) { Height = 18, HorizontalAlignment = HorizontalAlignment.Stretch };
            var label = new TextBlock { Text = OriginalMenuCatalog.PenStyles[index], FontSize = 9, Height = 12, LineHeight = 12,
                HorizontalAlignment = HorizontalAlignment.Center, IsTextScaleFactorEnabled = false };
            var content = new Grid { RowDefinitions = { new RowDefinition { Height = new GridLength(18) },
                new RowDefinition { Height = new GridLength(12) } }, Children = { icon, label } };
            Grid.SetRow(label, 1);
            _selector.SetOptionContent(index, content, minHeight: 32);
            _selector.SetOptionHelp(index, OriginalMenuCatalog.PenStyles[index] + "\n" + descriptions[index]);
        }
        _selector.SelectionChanged += () => SelectionChanged?.Invoke();
        Content = _selector;
        Update(1);
    }

    public int SelectedIndex { get => _selector.SelectedIndex; set => _selector.SelectedIndex = value; }

    public void Update(int theme)
    {
        RequestedTheme = theme switch { 1 => ElementTheme.Light, 2 => ElementTheme.Dark, _ => ElementTheme.Default };
    }
}
