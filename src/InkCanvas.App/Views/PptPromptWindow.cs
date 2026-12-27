using InkCanvas.Controls.Theming;
using InkCanvas.Features.Ppt;
using Microsoft.UI.Xaml;

namespace InkCanvas.App.Views;

internal enum PptAnswer { Dismiss, Accept, Alternate }

/// <summary>Independent of the toolbar's size, visibility and XamlRoot. Escape always cancels.</summary>
internal sealed class PptPromptWindow : Window
{
    private readonly TaskCompletionSource<PptAnswer> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private PptAnswer _answer;
    internal PptPresentationNotice Notice { get; }
    internal Task<PptAnswer> Completion => _completion.Task;

    internal PptPromptWindow(PptPresentationNotice notice, int theme, string title, string message,
        string accept, string dismiss, string backup = null)
    {
        Notice = notice;
        Title = title;
        var primary = MessageDialogLayout.Button(accept);
        var close = MessageDialogLayout.Button(dismiss);
        var alternate = backup is not null ? MessageDialogLayout.Button(backup) : null;
        primary.Click += (_, _) => { _answer = PptAnswer.Accept; Close(); };
        close.Click += (_, _) => Close();
        if (alternate is not null) alternate.Click += (_, _) => { _answer = PptAnswer.Alternate; Close(); };
        MessageDialogLayout.Attach(this, message, theme, close, primary, alternate);
        LocalizedTypography.ApplyToWindow(this);
        Closed += (_, _) => _completion.TrySetResult(_answer);
    }
}
