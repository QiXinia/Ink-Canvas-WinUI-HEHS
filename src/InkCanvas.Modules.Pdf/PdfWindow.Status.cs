using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.Pdf;

public sealed partial class PdfWindow
{
    private readonly Border _saveBadge = new() { Padding = new Thickness(8, 3, 8, 3), CornerRadius = new CornerRadius(5), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
    private readonly TextBlock _saveState = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 11 };
    private readonly TextBlock _documentName = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center };
    private readonly ProgressRing _statusProgress = new() { Width = 14, Height = 14, MinWidth = 0, MinHeight = 0, Opacity = 0 };
    private readonly InfoBar _statusNotice = new() { IsOpen = false, IsClosable = true, MaxWidth = 560,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12) };
    private string _statusMessage;
    private bool _searching, _statusIsInputHint;
    internal string StatusText => _status.Text;

    private void ConfigureDocumentStatus(WindowFrame frame)
    {
        frame.Header.Resources["TitleBarContentHorizontalAlignment"] = HorizontalAlignment.Left;
        var badge = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        badge.Children.Add(_statusProgress); badge.Children.Add(_saveState);
        _saveBadge.Child = badge;
        var title = new Grid { MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
        title.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        title.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        title.Children.Add(_documentName);
        Grid.SetColumn(_saveBadge, 1); title.Children.Add(_saveBadge);
        frame.Header.Content = title;
        _statusNotice.Content = _status;
        _statusNotice.Closed += (_, args) =>
        {
            if (args.Reason == InfoBarCloseReason.CloseButton) SetStatus(null);
        };
        Grid.SetRow(_statusNotice, 1); _root.Children.Add(_statusNotice);
        AutomationProperties.SetName(_status, Loc.T("modules.pdf.status.infoName"));
        AutomationProperties.SetName(_saveState, Loc.T("modules.pdf.status.saveStatusName"));
        AutomationProperties.SetName(_documentName, Loc.T("modules.pdf.status.documentNameName"));
        AutomationProperties.SetName(_statusNotice, Loc.T("modules.pdf.status.notificationName"));
    }

    private void UpdateDocumentTitle()
    {
        Title = Path.GetFileName(_targetPath) + " — Ink Canvas PDF";
        _documentName.Text = Path.GetFileName(_targetPath);
        ToolTipService.SetToolTip(_documentName, _targetPath);
        if (Content is WindowFrame frame) frame.Header.Title = "";
    }

    private void SetStatus(string text, bool inputHint = false)
    {
        if (_closed) return;
        _statusMessage = text;
        _statusIsInputHint = inputHint;
        _statusNotice.IsClosable = _statusNotice.IsHitTestVisible = !inputHint;
        UpdateDocumentStatus();
    }

    private void UpdateDocumentStatus()
    {
        if (_closed || Controller is null) return;
        if (_statusProgress.IsActive != _saving)
        {
            _statusProgress.IsActive = _saving;
            _statusProgress.Opacity = _saving ? 1 : 0;
            UpdateOrganizerCommands();
        }
        string saveState = _saving ? Loc.T("modules.pdf.status.saving") : !CanEdit || (_file.ReadOnly && !_file.IsProtected) ? Loc.T("modules.pdf.status.readOnly") : IsDirty ? Loc.T("modules.pdf.status.unsaved") : Loc.T("modules.pdf.status.saved");
        if (_saveState.Text != saveState) _saveState.Text = saveState;
        _saveButton.IsEnabled = !_saving && CanEdit;
        string hint = !CanEdit || (_file.ReadOnly && !_file.IsProtected) ? Loc.T("modules.pdf.status.viewOnlyNotice") : _file.HasSignatures ? Loc.T("modules.pdf.status.signedNotice") : Loc.T("modules.pdf.status.vectorInkNotice");
        string status = _statusMessage ?? hint;
        if (_status.Text != status)
        {
            _status.Text = status;
            ToolTipService.SetToolTip(_saveBadge, status);
        }
        _statusNotice.Severity = _statusMessage?.Contains(Loc.T("modules.pdf.status.failed"), StringComparison.OrdinalIgnoreCase) == true ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
        _statusNotice.IsOpen = _statusMessage is not null && !_statusMessage.StartsWith(Loc.T("modules.pdf.status.savingNow"), StringComparison.Ordinal)
            && !_statusMessage.StartsWith(Loc.T("modules.pdf.status.savedNow"), StringComparison.Ordinal) && !_statusMessage.StartsWith(Loc.T("modules.pdf.status.found"), StringComparison.Ordinal);
    }
}
