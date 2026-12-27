using System.Runtime.CompilerServices;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.Controls.Controls;

/// <summary>Shared WinUI title bar with native caption buttons and a replaceable content area.</summary>
public sealed class WindowFrame : Grid
{
    private readonly Window _window;
    private FrameworkElement _body;
    private SystemBackdrop _backdrop;
    private ImageIconSource _logo = new();
    private string _iconTheme;
    public TitleBar Header { get; } = new()
    {
        MinHeight = 48,
    };

    private WindowFrame(Window window)
    {
        _window = window;
        Header.IconSource = _logo;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Children.Add(Header);
        window.AppWindow.TitleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        window.AppWindow.TitleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        window.Closed += OnClosed;
        RefreshTitle();
    }

    public static WindowFrame Attach(Window window, FrameworkElement body) => Attach(window, body, showTitleBar: true);

    public static WindowFrame Attach(Window window, FrameworkElement body, bool showTitleBar)
    {
        var current = window.Content as WindowFrame;
        var frame = current ?? new WindowFrame(window);
        frame.SetBody(body);
        if (current is null)
        {
            window.Content = frame;
            if (showTitleBar) frame.ShowTitleBar(true);
            else frame.Header.Visibility = Visibility.Collapsed;
        }
        return frame;
    }

    private void SetBody(FrameworkElement body)
    {
        if (_body is not null)
        {
            _body.ActualThemeChanged -= OnThemeChanged;
            Children.Remove(_body);
        }
        // Detach before parenting a window's former root into this frame.
        if (ReferenceEquals(_window.Content, body)) _window.Content = null;
        _body = body;
        SetRow(body, 1);
        Children.Add(body);
        body.ActualThemeChanged += OnThemeChanged;
        OnThemeChanged(body, null);
    }

    public void ShowTitleBar(bool visible)
    {
        Header.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        _window.ExtendsContentIntoTitleBar = visible;
        _window.SetTitleBar(visible ? Header : null);
        if (visible) _window.AppWindow.TitleBar.PreferredHeightOption = Header.MinHeight >= 48 ? TitleBarHeightOption.Tall : TitleBarHeightOption.Standard;
    }

    public void RefreshTitle() => Header.Title = _window.Title;

    // Older independently installed modules reference this exact signature.
    public WindowFrame UseMica() => UseMica(MicaKind.Base);

    /// <summary>Use the native window material, including system theme and accessibility fallbacks.</summary>
    // Keep newly compiled modules calling the signature provided by 3.23 and 3.24 hosts.
    [OverloadResolutionPriority(1)]
    public WindowFrame UseMica(MicaKind kind = MicaKind.Base)
        => UseBackdrop(_backdrop is MicaBackdrop mica && mica.Kind == kind ? mica : new MicaBackdrop { Kind = kind });

    public WindowFrame UseAcrylic() => UseBackdrop(_backdrop as DesktopAcrylicBackdrop ?? new DesktopAcrylicBackdrop());

    private WindowFrame UseBackdrop(SystemBackdrop backdrop)
    {
        if (_body.RequestedTheme != ElementTheme.Default)
        {
            RequestedTheme = _body.RequestedTheme;
            _body.ClearValue(RequestedThemeProperty);
        }
        _backdrop = backdrop;
        if (!ReferenceEquals(_window.SystemBackdrop, backdrop)) _window.SystemBackdrop = backdrop;
        OnThemeChanged(_body, null);
        return this;
    }

    private void OnThemeChanged(FrameworkElement sender, object args)
    {
        bool dark = sender.ActualTheme == ElementTheme.Dark;
        string iconTheme = dark ? "Dark" : "Light";
        if (_iconTheme != iconTheme)
        {
            _iconTheme = iconTheme;
            bool usesApplicationLogo = ReferenceEquals(Header.IconSource, _logo);
            _logo = new ImageIconSource
            {
                ImageSource = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(
                    new Uri($"ms-appx:///Assets/InkCanvas.{iconTheme}.png")),
            };
            if (usesApplicationLogo) Header.IconSource = _logo;
            _window.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", $"InkCanvas.{iconTheme}.ico"));
        }
        Background = new SolidColorBrush(_backdrop is not null ? Microsoft.UI.Colors.Transparent
            : dark ? Windows.UI.Color.FromArgb(255, 31, 31, 31) : Windows.UI.Color.FromArgb(255, 240, 243, 249));
        if (_backdrop is not null) Header.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _window.AppWindow.TitleBar.ButtonForegroundColor = dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        _window.AppWindow.TitleBar.ButtonInactiveForegroundColor = dark
            ? Windows.UI.Color.FromArgb(255, 156, 156, 156) : Windows.UI.Color.FromArgb(255, 112, 112, 112);
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _window.Closed -= OnClosed;
        if (_backdrop is not null)
        {
            if (ReferenceEquals(_window.SystemBackdrop, _backdrop)) _window.SystemBackdrop = null;
            _backdrop = null;
        }
        if (_body is not null) _body.ActualThemeChanged -= OnThemeChanged;
    }
}
