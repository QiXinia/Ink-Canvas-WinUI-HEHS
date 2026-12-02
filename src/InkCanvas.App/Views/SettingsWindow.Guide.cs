using InkCanvas.Controls.Controls;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.App.Views;

public sealed partial class SettingsWindow
{
    private static readonly string[] GuidePages = { "操作指南", "书写与选择" };

    private void AddGuidePages()
    {
        _workspace.AddSubPage("关于与更新", "操作指南", Glyphs.Help, () => BuildPage("操作指南"));
        _workspace.AddSubPage("操作指南", "书写与选择", Glyphs.Pen, () => BuildPage("书写与选择"));
    }

    private void BuildGuide()
    {
        _content.Children.Add(ButtonRow("快捷键", "查看和自定义书写、工具切换与课件放映快捷键", () => _workspace.SelectPage("快捷键")));
        _content.Children.Add(ButtonRow("书写与选择", "画笔、选择、克隆与触控手势", () => _workspace.SelectPage("书写与选择")));
    }

    private void BuildWritingGuide()
    {
        _content.Children.Add(Searchable(Card(InfoRow("选择画笔或荧光笔即可书写，再次点击工具可调整颜色、粗细、笔尖与笔锋。")), "画笔与荧光笔"));
        _content.Children.Add(Searchable(Card(InfoRow("使用选择工具拖出选框。选中后可拖动移动，使用边角控制柄缩放，拖动顶部旋转柄旋转。")), "选择与变换"));
        _content.Children.Add(Searchable(Card(InfoRow("选择菜单提供克隆、样式、变换与删除。开启克隆模式后，每次拖动会保留原对象并产生副本。")), "选择菜单与克隆"));
        _content.Children.Add(Searchable(Card(InfoRow("双指可平移和缩放画布。手势选项可控制双指操作与手掌防误触。")), "触控手势"));
    }
}
