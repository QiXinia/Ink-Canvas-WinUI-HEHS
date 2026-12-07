using InkCanvas.Core.Localization;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Xaml;

namespace InkCanvas.App.Views;

internal sealed class NoticeWindow : Window
{
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public string Message { get; }
    public Task Completion => _completion.Task;

    public NoticeWindow(string title, string message, int theme)
    {
        Title = title;
        Message = message;
        var dismiss = MessageDialogLayout.Button(Loc.T("dialogs.notice.dismiss"));
        dismiss.Click += (_, _) => Close();
        MessageDialogLayout.Attach(this, message, theme, dismiss);
        LocalizedTypography.ApplyToWindow(this);
        Closed += (_, _) => _completion.TrySetResult();
    }
}
