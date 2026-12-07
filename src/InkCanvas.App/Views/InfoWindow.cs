using InkCanvas.App.Services;
using InkCanvas.Controls.Animation;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Features.Update;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.App.Views;

/// <summary>Release notes with left navigation and a shared WinUI title bar.</summary>
public sealed class InfoWindow : Window
{
    private bool _entranceShown;
    private MinSizeHook _minSize;

    /// <summary>Release notes displayed in a scrollable workspace.</summary>
    public InfoWindow(string title, string markdown, int theme)
    {
        Title = title;

        var body = new MarkdownView(0) { Padding = new Thickness(24) };
        string version = typeof(InfoWindow).Assembly.GetName().Version?.ToString(3) ?? "3.7.3";
        body.SetMarkdown(markdown, new Uri($"https://github.com/{UpdateService.DefaultRepository}/blob/v{version}/"));

        var workspace = new WindowWorkspace { IsTitleBarAutoPaddingEnabled = false };
        workspace.Resources["NavigationViewContentBackground"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        workspace.AddPage(Loc.T("dialogs.info.page"), "", () => body);
        workspace.SelectPage(Loc.T("dialogs.info.page"));
        FinishChrome(workspace, theme, 980, 680);
        LocalizedTypography.ApplyToWindow(this);
    }

    private void FinishChrome(FrameworkElement content, int theme, int widthDip, int heightDip)
    {
        var root = new Grid();
        root.Children.Add(content);
        Content = root;
        WindowChrome.MakeStandard(this, widthDip, heightDip);
        WindowFrame.Attach(this, root).UseMica();
        _minSize = new MinSizeHook(this, 540, 360);
        WindowChrome.ApplyTheme(this, theme);
        root.Loaded += (_, _) =>
        {
            if (_entranceShown) return;
            _entranceShown = true;
            Motion.PlayEntrance(content, 10f);
        };
        Closed += (_, _) => { _minSize?.Dispose(); _minSize = null; };
    }

    public static InfoWindow OpenChangeLog(int theme)
    {
        string text;
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "CHANGELOG.md");
            text = File.Exists(path) ? File.ReadAllText(path) : Loc.T("dialogs.info.missingChangelog");
        }
        catch
        {
            text = Loc.T("dialogs.info.readFailed");
        }
        return new InfoWindow(Loc.T("dialogs.info.changelogTitle"), text, theme);
    }
}
