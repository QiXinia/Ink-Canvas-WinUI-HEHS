using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.Modules.Pdf;

public sealed partial class PdfWindow
{
    private readonly Grid _windowBody = new();
    private readonly WindowFrame _frame;
    private Grid _operationSurface;
    private ProgressBar _operationProgress;
    private TextBlock _operationLabel;
    private Action _cancelOperation;
    private bool _renderingSuspendedForOperation;
    private bool? _operationTopmost;
    private bool _restoreHidden, _restoreMinimized;

    internal async Task BeginOperationAsync(string title, CancellationTokenSource cancellation)
    {
        var cancel = new Button
        {
            Content = Loc.T("modules.pdf.operation.cancel"), MinHeight = 44, MinWidth = 104,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        _cancelOperation = () =>
        {
            if (cancellation.IsCancellationRequested) return;
            cancel.IsEnabled = false;
            cancellation.Cancel();
        };
        cancel.Click += (_, _) => _cancelOperation?.Invoke();
        _operationLabel = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, FontSize = 16 };
        _operationProgress = new ProgressBar { IsIndeterminate = true };
        AutomationProperties.SetName(_operationProgress, Loc.T("modules.pdf.operation.progress"));
        AutomationProperties.SetLiveSetting(_operationLabel, AutomationLiveSetting.Polite);
        var card = new Border
        {
            MaxWidth = 440, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(24), Padding = new Thickness(20), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Child = new StackPanel { Spacing = 16, Children = { _operationLabel, _operationProgress, cancel } },
        };
        var surface = _operationSurface = new Grid
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Children = { card },
        };
        surface.ActualThemeChanged += (_, _) => ApplyColors();
        var escape = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, args) => { args.Handled = true; _cancelOperation?.Invoke(); };
        surface.KeyboardAccelerators.Add(escape);
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        surface.Loaded += (_, _) => { ApplyColors(); cancel.Focus(FocusState.Programmatic); loaded.TrySetResult(); };

        if (Controller is not null)
        {
            _restoreHidden = !AppWindow.IsVisible;
            _restoreMinimized = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
            _renderingSuspendedForOperation = true;
            _searchCancellation?.Cancel();
            _root.Visibility = Visibility.Collapsed;
            ReleaseInactiveRendering();
            if (_frame.Header.RightHeader is Control tool) tool.IsEnabled = false;
        }
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            _operationTopmost = presenter.IsAlwaysOnTop;
            presenter.IsAlwaysOnTop = true;
            if (_restoreMinimized) presenter.Restore();
        }
        _windowBody.Children.Add(surface);
        Activate();
        await loaded.Task.WaitAsync(cancellation.Token);

        void ApplyColors()
        {
            card.Background = ThemeBrushes.Resolve(surface, "IcModuleCardBackgroundBrush");
            card.BorderBrush = ThemeBrushes.Resolve(surface, "IcModuleBorderBrush");
        }
    }

    internal XamlRoot DialogRoot => _windowBody.XamlRoot;

    internal void SetOperationProgress(string text, int completed, int total)
    {
        if (_closed || _operationProgress is null) return;
        _operationLabel.Text = text;
        _operationProgress.IsIndeterminate = false;
        _operationProgress.Maximum = total;
        _operationProgress.Value = completed;
    }

    internal void EndOperation(bool restoreDocument = true)
    {
        _cancelOperation = null;
        if (!_closed && _operationSurface is not null) _windowBody.Children.Remove(_operationSurface);
        _operationSurface = null; _operationProgress = null; _operationLabel = null;
        if (!_closed && _operationTopmost is { } topmost && AppWindow.Presenter is OverlappedPresenter presenter)
            presenter.IsAlwaysOnTop = topmost;
        _operationTopmost = null;
        if (_closed || !restoreDocument || !_renderingSuspendedForOperation) return;
        _renderingSuspendedForOperation = false;
        _root.Visibility = Visibility.Visible;
        if (_frame.Header.RightHeader is Control tool) tool.IsEnabled = true;
        if (_restoreHidden) AppWindow.Hide();
        else if (_restoreMinimized && AppWindow.Presenter is OverlappedPresenter previousPresenter) previousPresenter.Minimize();
        _restoreHidden = _restoreMinimized = false;
        if (_idleResources.IsActive) RestoreRendering();
    }
}
