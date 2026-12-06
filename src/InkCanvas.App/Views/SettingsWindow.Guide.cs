using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.App.Views;

public sealed partial class SettingsWindow
{
    private static string[] GuidePages => new[] { Loc.T("settings.about.guide.title"), Loc.T("settings.guide.writing.title") };

    private void AddGuidePages()
    {
        _workspace.AddSubPage(Loc.T("settings.nav.about"), Loc.T("settings.about.guide.title"), Glyphs.Help, () => BuildPage(Loc.T("settings.about.guide.title")));
        _workspace.AddSubPage(Loc.T("settings.about.guide.title"), Loc.T("settings.guide.writing.title"), Glyphs.Pen, () => BuildPage(Loc.T("settings.guide.writing.title")));
    }

    private void BuildGuide()
    {
        _content.Children.Add(ButtonRow(Loc.T("settings.guide.shortcuts.title"), Loc.T("settings.guide.shortcuts.note"), () => _workspace.SelectPage(Loc.T("settings.nav.shortcuts"))));
        _content.Children.Add(ButtonRow(Loc.T("settings.guide.writing.title"), Loc.T("settings.guide.writing.note"), () => _workspace.SelectPage(Loc.T("settings.guide.writing.title"))));
    }

    private void BuildWritingGuide()
    {
        _content.Children.Add(Searchable(Card(InfoRow(Loc.T("settings.guide.card.pen.text"))), Loc.T("settings.guide.card.pen")));
        _content.Children.Add(Searchable(Card(InfoRow(Loc.T("settings.guide.card.selection.text"))), Loc.T("settings.guide.card.selection")));
        _content.Children.Add(Searchable(Card(InfoRow(Loc.T("settings.guide.card.clone.text"))), Loc.T("settings.guide.card.clone")));
        _content.Children.Add(Searchable(Card(InfoRow(Loc.T("settings.guide.card.gesture.text"))), Loc.T("settings.guide.card.gesture")));
    }
}
