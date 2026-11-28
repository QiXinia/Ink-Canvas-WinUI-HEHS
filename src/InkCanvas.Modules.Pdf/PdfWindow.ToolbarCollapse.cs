using InkCanvas.Controls.Controls;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.Modules.Pdf;

public sealed partial class PdfWindow
{
    private readonly HashSet<FlyoutBase> _openToolbarFlyouts = new();
    private DispatcherQueueTimer _toolbarCollapseTimer;
    private TouchIconButton _toolbarToggle;
    private bool _mouseOverToolbar, _mouseOverToolbarToggle, _revealedByHover;
    private uint? _toolbarPress;

    private void ConfigureToolbarCollapse(WindowFrame frame)
    {
        // Keep the document viewport stable across reveals and during native touch scrolling.
        _root.RowDefinitions[0].Height = new GridLength(0);
        Grid.SetRow(_commandHost, 1);
        Canvas.SetZIndex(_commandHost, 20);
        _commandHost.VerticalAlignment = VerticalAlignment.Top;
        SetToolbarOverlayMargins(expanded: true);

        _toolbarToggle = Command("折叠 PDF 工具栏", "\uE70E", ToggleToolbar);
        frame.Header.RightHeader = _toolbarToggle;
        _toolbarCollapseTimer = DispatcherQueue.CreateTimer();
        _toolbarCollapseTimer.IsRepeating = false;
        _toolbarCollapseTimer.Interval = TimeSpan.FromMilliseconds(750);
        _toolbarCollapseTimer.Tick += (_, _) =>
        {
            if (!_mouseOverToolbar && !_mouseOverToolbarToggle && _toolbarPress is null && _openToolbarFlyouts.Count == 0 && !ToolbarHasKeyboardFocus())
                SetToolbarExpanded(false);
        };

        var enterToolbarToggle = new PointerEventHandler((_, args) =>
        {
            if (args.Pointer.PointerDeviceType != PointerDeviceType.Mouse || _mouseOverToolbarToggle) return;
            _mouseOverToolbarToggle = true;
            _toolbarCollapseTimer.Stop();
            if (IsToolbarExpanded) return;
            _revealedByHover = true;
            SetToolbarExpanded(true);
        });
        _toolbarToggle.PointerEntered += enterToolbarToggle;
        _toolbarToggle.AddHandler(UIElement.PointerMovedEvent, enterToolbarToggle, handledEventsToo: true);
        _toolbarToggle.PointerExited += (_, args) =>
        {
            if (args.Pointer.PointerDeviceType != PointerDeviceType.Mouse) return;
            _mouseOverToolbarToggle = _revealedByHover = false;
            QueueToolbarCollapse();
        };
        _commandHost.PointerEntered += (_, args) =>
        {
            if (args.Pointer.PointerDeviceType != PointerDeviceType.Mouse) return;
            _mouseOverToolbar = true;
            _toolbarCollapseTimer.Stop();
        };
        _commandHost.PointerExited += (_, args) =>
        {
            if (args.Pointer.PointerDeviceType != PointerDeviceType.Mouse) return;
            _mouseOverToolbar = false;
            QueueToolbarCollapse();
        };
        _commandHost.LostFocus += (_, _) => QueueToolbarCollapse();
        _root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, args) =>
        {
            if (args.OriginalSource is DependencyObject source && IsWithinToolbar(source))
            {
                _toolbarPress = args.Pointer.PointerId;
                _toolbarCollapseTimer.Stop();
                return;
            }
            _mouseOverToolbar = _mouseOverToolbarToggle = _revealedByHover = false;
            QueueToolbarCollapse();
        }), handledEventsToo: true);
        var endToolbarPress = new PointerEventHandler((_, args) =>
        {
            if (_toolbarPress != args.Pointer.PointerId) return;
            _toolbarPress = null;
            QueueToolbarCollapse();
        });
        _root.AddHandler(UIElement.PointerReleasedEvent, endToolbarPress, handledEventsToo: true);
        _root.AddHandler(UIElement.PointerCanceledEvent, endToolbarPress, handledEventsToo: true);
        _root.AddHandler(UIElement.PointerCaptureLostEvent, endToolbarPress, handledEventsToo: true);

        foreach (var control in _fileCommands.Children.Concat(_readingCommands.Children).Concat(_documentCommands.Children))
        {
            var flyout = control switch
            {
                SplitButton split => split.Flyout,
                DropDownButton dropdown => dropdown.Flyout,
                Button button => button.Flyout,
                _ => null,
            };
            if (flyout is null) continue;
            flyout.Opening += (_, _) =>
            {
                _openToolbarFlyouts.Add(flyout);
                _toolbarPress = null;
                _toolbarCollapseTimer.Stop();
            };
            flyout.Closed += (_, _) => { _openToolbarFlyouts.Remove(flyout); QueueToolbarCollapse(); };
        }
        Closed += (_, _) => _toolbarCollapseTimer.Stop();
    }

    private bool IsToolbarExpanded => _commandHost.Visibility == Visibility.Visible;

    private void ToggleToolbar()
    {
        // A click that follows mouse hover confirms the reveal. A second click can fold it.
        bool expanded = _revealedByHover || !IsToolbarExpanded;
        _revealedByHover = false;
        SetToolbarExpanded(expanded);
    }

    private void QueueToolbarCollapse()
    {
        if (_closed || !IsToolbarExpanded || _mouseOverToolbar || _mouseOverToolbarToggle || _toolbarPress is not null || _openToolbarFlyouts.Count > 0
            || _toolbarCollapseTimer.IsRunning) return;
        _toolbarCollapseTimer.Start();
    }

    private bool ToolbarHasKeyboardFocus()
        => _root.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is Control control
            && (control.FocusState == FocusState.Keyboard || control == _pageNumber) && IsWithinToolbar(control);

    private bool IsWithinToolbar(DependencyObject element)
    {
        for (var current = element; current is not null; current = VisualTreeHelper.GetParent(current))
            if (current == _commandHost) return true;
        return false;
    }

    private void SetToolbarExpanded(bool expanded)
    {
        if (_closed || IsToolbarExpanded == expanded) return;
        _toolbarCollapseTimer.Stop();
        _commandHost.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        if (!expanded) { _mouseOverToolbar = false; _toolbarPress = null; }
        SetToolbarOverlayMargins(expanded);
        string label = expanded ? "折叠 PDF 工具栏" : "展开 PDF 工具栏";
        _toolbarToggle.IsSelected = !expanded;
        _toolbarToggle.Glyph = expanded ? "\uE70E" : "\uE70D";
        AutomationProperties.SetName(_toolbarToggle, label);
        ToolTipService.SetToolTip(_toolbarToggle, label);
    }

    private void SetToolbarOverlayMargins(bool expanded)
        => _statusNotice.Margin = _floatingSearch.Margin = new Thickness(12, expanded ? 12 + _commandHost.Height : 12, 12, 12);
}
