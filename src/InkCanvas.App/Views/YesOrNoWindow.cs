using InkCanvas.App.Services;
using InkCanvas.Controls.Lifecycle;
using InkCanvas.Core.Localization;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace InkCanvas.App.Views;

public sealed class YesOrNoWindow : Window
{
    public YesOrNoWindow(string text, Action yesAction = null, Action noAction = null, int theme = 0)
        : this(Loc.T("dialogs.confirm.title"), text, yesAction, noAction, theme) { }

    private YesOrNoWindow(string title, string text, Action yesAction, Action noAction, int theme)
    {
        Title = title;
        var yes = MessageDialogLayout.Button(Loc.T("dialogs.confirm.yes"));
        var no = MessageDialogLayout.Button(Loc.T("dialogs.confirm.no"));
        yes.Click += (_, _) => { yesAction?.Invoke(); Close(); };
        no.Click += (_, _) => { noAction?.Invoke(); Close(); };
        MessageDialogLayout.Attach(this, text, theme, no, yes);
        LocalizedTypography.ApplyToWindow(this);

        // PPT can prompt even when the toolbar is folded and the ink overlay is topmost.
        var keepAbove = DispatcherQueue.CreateTimer();
        keepAbove.Interval = TimeSpan.FromMilliseconds(900);
        keepAbove.Tick += (_, _) => WindowChrome.EnsureAbove(this);
        keepAbove.Start();
        Closed += (_, _) => keepAbove.Stop();
    }

    public static Task<bool> AskAsync(Window owner, string text) => AskAsync(owner, text, null);

    public static Task<bool> AskAsync(Window owner, string text, string title)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        DispatcherQueue queue = owner?.DispatcherQueue ?? DispatcherQueue.GetForCurrentThread();
        if (queue?.TryEnqueue(() =>
        {
            try
            {
                int theme = (owner?.Content as FrameworkElement)?.ActualTheme == ElementTheme.Dark ? 2 : 1;
                var window = new YesOrNoWindow(string.IsNullOrWhiteSpace(title) ? Loc.T("dialogs.confirm.title") : title,
                    text, () => completion.TrySetResult(true), null, theme);
                window.Closed += (_, _) => completion.TrySetResult(false);
                if (owner?.AppWindow.IsVisible == true) WindowChrome.CenterOnOwner(window, owner);
                WindowActivation.Show(window);
                WindowChrome.EnsureAbove(window);
            }
            catch (Exception error) { completion.TrySetException(error); }
        }) != true) completion.TrySetResult(false);
        return completion.Task;
    }
}
