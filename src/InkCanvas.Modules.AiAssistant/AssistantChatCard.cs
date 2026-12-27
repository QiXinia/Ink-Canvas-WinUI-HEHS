using System.ComponentModel;
using System.Runtime.InteropServices.WindowsRuntime;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;

namespace InkCanvas.Modules.AiAssistant;

internal sealed class AssistantChatCard : UserControl
{
    private readonly TextBlock _question = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, FontSize = 14 };
    private readonly Border _questionHost;
    private readonly StackPanel _files = new() { Spacing = 4 };
    private readonly MarkdownView _answer;
    private readonly TextBlock _status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _fallback = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    private readonly TextBlock _error = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    private readonly Expander _tools = new() { Header = Loc.T("modules.ai.chatCard.toolRecord"), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _toolRows = new() { Spacing = 8 };
    private readonly Button _copy = AssistantWindow.IconButton(Loc.T("modules.ai.chatCard.copyAnswer"), Symbol.Copy);
    private readonly Button _retry = AssistantWindow.IconButton(Loc.T("modules.ai.chatCard.retryTurn"), Symbol.Refresh);
    private AssistantChatTurn _turn;
    private string _rendered;
    private int _attachmentCount;
    private int _toolCount;
    public event Action<Guid> RetryRequested;

    public AssistantChatCard(Func<string, FrameworkElement> renderMermaid)
    {
        _answer = new MarkdownView(0, renderMath: true, renderMermaid) { Spacing = 8 };
        var body = new StackPanel { Spacing = 12, Padding = new Thickness(2, 4, 2, 4) };
        var question = new StackPanel { Spacing = 8, Children = { _question, _files } };
        _questionHost = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(12), Margin = new Thickness(24, 0, 0, 0), Child = question };
        body.Children.Add(_questionHost); body.Children.Add(_status); body.Children.Add(_tools);
        body.Children.Add(_answer); body.Children.Add(_fallback); body.Children.Add(_error);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Children = { _copy, _retry } }; body.Children.Add(actions);
        _tools.Content = _toolRows;
        _tools.Expanding += (_, _) =>
        {
            if (_turn is not null) _turn.ToolHistoryExpanded = true;
            AppendToolRows();
        };
        _tools.Collapsed += (_, _) =>
        {
            if (_turn is not null && !_tools.IsExpanded) _turn.ToolHistoryExpanded = false;
            _toolRows.Children.Clear();
        };
        _copy.Click += (_, _) =>
        {
            if (string.IsNullOrEmpty(_turn?.Answer)) return;
            var data = new DataPackage(); data.SetText(_turn.Answer); Clipboard.SetContent(data);
        };
        _retry.Click += (_, _) => { if (_turn is not null) RetryRequested?.Invoke(_turn.Id); };
        Content = body;
        Loaded += (_, _) => { if (_turn is not null) { _turn.PropertyChanged -= OnChanged; _turn.PropertyChanged += OnChanged; } Refresh(); ApplyTheme(); };
        Unloaded += (_, _) => { if (_turn is not null) _turn.PropertyChanged -= OnChanged; };
        ActualThemeChanged += (_, _) => ApplyTheme();
    }

    public void Bind(AssistantChatTurn turn)
    {
        if (ReferenceEquals(_turn, turn)) return;
        if (_turn is not null) _turn.PropertyChanged -= OnChanged;
        _turn = null; _rendered = null; _answer.SetMarkdown(""); _files.Children.Clear();
        _attachmentCount = _toolCount = 0;
        _tools.IsExpanded = turn?.ToolHistoryExpanded == true;
        _toolRows.Children.Clear();
        _turn = turn;
        if (turn is null) return;
        turn.PropertyChanged += OnChanged;
        _question.Text = turn.Question;
        _question.Visibility = string.IsNullOrWhiteSpace(turn.Question) ? Visibility.Collapsed : Visibility.Visible;
        Refresh();
    }
    private void AppendAttachments()
    {
        var turn = _turn;
        while (_attachmentCount < turn.Attachments.Count)
        {
            var attachment = turn.Attachments[_attachmentCount++];
            if (attachment.IsVisualReference)
            {
                _files.Children.Add(new TextBlock { Text = Loc.T("modules.ai.chatCard.materialReference") + attachment.Name, FontSize = 12, TextWrapping = TextWrapping.Wrap });
                continue;
            }
            var button = new Button { Content = attachment.Name, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left, MinHeight = 40 };
            AssistantWindow.SetToolTip(button, attachment.IsImage ? attachment.Name : attachment.Path);
            if (attachment.IsImage)
            {
                var image = new Image { MaxHeight = 320, MaxWidth = 300, Stretch = Stretch.Uniform };
                var flyout = new Flyout { Content = image };
                button.Flyout = flyout;
                flyout.Opened += async (_, _) =>
                {
                    try
                    {
                        var bitmap = new BitmapImage();
                        using var stream = new InMemoryRandomAccessStream();
                        byte[] bytes = Convert.FromBase64String(attachment.Image[(attachment.Image.IndexOf(',') + 1)..]);
                        await stream.WriteAsync(bytes.AsBuffer()); stream.Seek(0);
                        await bitmap.SetSourceAsync(stream); image.Source = bitmap;
                    }
                    catch (Exception) { image.Source = null; }
                };
                flyout.Closed += (_, _) => image.Source = null;
            }
            _files.Children.Add(button);
        }
        _questionHost.Visibility = string.IsNullOrWhiteSpace(turn.Question) && turn.Attachments.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
    private void AppendToolRows()
    {
        if (_turn is null) return;
        while (_toolRows.Children.Count < _turn.Tools.Count)
        {
            var tool = _turn.Tools[_toolRows.Children.Count];
            string heading = (tool.IsError ? Loc.T("modules.ai.chatCard.failed") : Loc.T("modules.ai.chatCard.completed")) + (string.IsNullOrWhiteSpace(tool.Label) ? tool.Tool : tool.Label);
            string preview = AssistantContext.Clip(tool.Result, 700);
            var row = new StackPanel { Spacing = 4 };
            row.Children.Add(new TextBlock { Text = heading, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            row.Children.Add(new TextBlock { Text = preview, FontSize = 12, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
            if (preview.Length < (tool.Result?.Length ?? 0))
            {
                var copy = new Button { Content = Loc.T("modules.ai.chatCard.copyFullResult"), MinHeight = 40 };
                copy.Click += (_, _) =>
                {
                    var data = new DataPackage(); data.SetText(tool.Result); Clipboard.SetContent(data);
                };
                row.Children.Add(copy);
            }
            _toolRows.Children.Add(row);
        }
    }
    private void OnChanged(object sender, PropertyChangedEventArgs args) => Refresh();
    private void Refresh()
    {
        if (_turn is null) return;
        _status.Text = _turn.State == "running" ? string.IsNullOrEmpty(_turn.Activity) ? Loc.T("modules.ai.chatCard.processing") : _turn.Activity
            : _turn.State == "stopped" ? Loc.T("modules.ai.chatCard.stopped") : "";
        _status.Visibility = _status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _fallback.Text = _turn.Fallback; _fallback.Visibility = string.IsNullOrEmpty(_turn.Fallback) ? Visibility.Collapsed : Visibility.Visible;
        _error.Text = _turn.Error; _error.Visibility = string.IsNullOrEmpty(_turn.Error) ? Visibility.Collapsed : Visibility.Visible;
        _copy.IsEnabled = !string.IsNullOrWhiteSpace(_turn.Answer);
        _retry.Visibility = _turn.State is "error" or "stopped" && _turn.Tools.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        AppendAttachments();
        _tools.Visibility = _turn.Tools.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_toolCount != _turn.Tools.Count)
        {
            _toolCount = _turn.Tools.Count;
            int failed = _turn.Tools.Count(tool => tool.IsError);
            _tools.Header = failed == 0 ? Loc.T("modules.ai.chatCard.toolRecordCompleted", _toolCount)
                : Loc.T("modules.ai.chatCard.toolRecordCompletedWithFailures", _toolCount - failed, failed);
        }
        if (_tools.IsExpanded) AppendToolRows();
        if (_rendered == _turn.Answer) return;
        _rendered = _turn.Answer;
        _answer.UpdateMarkdown(_rendered);
    }
    private void ApplyTheme()
    {
        _questionHost.Background = ThemeBrushes.Resolve(this, "IcAccentSoftBrush");
        _status.Foreground = _fallback.Foreground = ThemeBrushes.Resolve(this, "IcModuleTextSecondaryBrush");
        _error.Foreground = ThemeBrushes.Resolve(this, "IcModuleErrorBrush");
    }
}
