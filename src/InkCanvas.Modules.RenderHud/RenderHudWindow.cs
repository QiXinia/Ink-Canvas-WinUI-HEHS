using System.Runtime.InteropServices;
using InkCanvas.Core.Localization;
using InkCanvas.Platform.Interop;
using InkCanvas.Platform.System;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Windows.UI.ViewManagement;

namespace InkCanvas.Modules.RenderHud;

internal sealed class RenderHudWindow : Window
{
    private const double CornerRadiusDip = 12;
    private const byte TranslucentAlpha = 235;
    private readonly AccessibilitySettings _accessibility = new();
    private readonly UISettings _uiSettings = new();
    private readonly TextBlock _status, _fps, _average, _peak;
    private readonly nint _handle;
    private byte _opacity;
    private bool _closed, _idle;

    public RenderHudWindow()
    {
        Title = Loc.T("modules.other.renderHud.window.title");
        var surface = (Border)XamlReader.Load("""
            <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    Background="{ThemeResource IcModuleWindowBackgroundBrush}"
                    BorderBrush="{ThemeResource IcModuleBorderBrush}"
                    BorderThickness="1" Padding="14,10" IsHitTestVisible="False">
                <StackPanel Spacing="8">
                    <Grid ColumnSpacing="8">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*" />
                            <ColumnDefinition Width="Auto" />
                        </Grid.ColumnDefinitions>
                        <TextBlock x:Name="PerfTitle" Text="Render performance" FontWeight="SemiBold"
                                   Foreground="{ThemeResource IcModuleTextPrimaryBrush}" />
                        <TextBlock x:Name="Status" Grid.Column="1" VerticalAlignment="Center" FontSize="12"
                                   Foreground="{ThemeResource IcModuleTextSecondaryBrush}" />
                    </Grid>
                    <Grid ColumnSpacing="8">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*" />
                            <ColumnDefinition Width="*" />
                            <ColumnDefinition Width="*" />
                        </Grid.ColumnDefinitions>
                        <StackPanel>
                            <TextBlock x:Name="FpsLabel" Text="Frame rate · FPS" FontSize="12"
                                       Foreground="{ThemeResource IcModuleTextSecondaryBrush}" />
                            <TextBlock x:Name="Fps" FontFamily="Consolas" FontSize="20" FontWeight="SemiBold"
                                       Foreground="{ThemeResource IcModuleTextPrimaryBrush}" />
                        </StackPanel>
                        <StackPanel Grid.Column="1">
                            <TextBlock x:Name="AverageLabel" Text="Average · ms" FontSize="12"
                                       Foreground="{ThemeResource IcModuleTextSecondaryBrush}" />
                            <TextBlock x:Name="Average" FontFamily="Consolas" FontSize="20"
                                       Foreground="{ThemeResource IcModuleTextPrimaryBrush}" />
                        </StackPanel>
                        <StackPanel Grid.Column="2">
                            <TextBlock x:Name="PeakLabel" Text="Peak · ms" FontSize="12"
                                       Foreground="{ThemeResource IcModuleTextSecondaryBrush}" />
                            <TextBlock x:Name="Peak" FontFamily="Consolas" FontSize="20"
                                       Foreground="{ThemeResource IcModuleTextPrimaryBrush}" />
                        </StackPanel>
                    </Grid>
                </StackPanel>
            </Border>
            """);
        surface.CornerRadius = new(CornerRadiusDip);
        Content = surface;
        LocalizedTypography.ApplyToWindow(this);
        _status = (TextBlock)surface.FindName("Status");
        _fps = (TextBlock)surface.FindName("Fps");
        _average = (TextBlock)surface.FindName("Average");
        _peak = (TextBlock)surface.FindName("Peak");
        ((TextBlock)surface.FindName("PerfTitle")).Text = Loc.T("modules.other.renderHud.window.performance");
        ((TextBlock)surface.FindName("FpsLabel")).Text = Loc.T("modules.other.renderHud.window.frameRate");
        ((TextBlock)surface.FindName("AverageLabel")).Text = Loc.T("modules.other.renderHud.window.average");
        ((TextBlock)surface.FindName("PeakLabel")).Text = Loc.T("modules.other.renderHud.window.peak");

        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = false;
        presenter.IsAlwaysOnTop = true;
        var appWindow = AppWindow;
        appWindow.SetPresenter(presenter);
        appWindow.IsShownInSwitchers = false;
        _handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        // Layered + transparent keeps input flowing to windows from other processes as well.
        NativeMethods.AddExStyle(_handle, NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT
            | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);
        ShowIdle();
        Closed += (_, _) =>
        {
            _closed = true;
            appWindow.Changed -= ApplyCornerRegion;
        };
    }

    public void ShowInCorner()
    {
        var screen = ScreenService.AtCursor();
        int width = (int)Math.Ceiling(284 * screen.DpiScale);
        int height = (int)Math.Ceiling(96 * screen.DpiScale);
        int margin = (int)Math.Round(16 * screen.DpiScale);
        AppWindow.MoveAndResize(new(screen.WorkArea.X + screen.WorkArea.Width - width - margin,
            screen.WorkArea.Y + margin, width, height));
        ApplyCornerRegion(AppWindow, null);
        AppWindow.Changed += ApplyCornerRegion;
        AppWindow.Show(activateWindow: false);
    }

    public void ApplyTheme(int theme)
    {
        var requested = theme switch
        {
            1 => ElementTheme.Light,
            2 => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        var surface = (FrameworkElement)Content;
        if (surface.RequestedTheme != requested) surface.RequestedTheme = requested;
    }

    public void ShowIdle()
    {
        ApplyOpacity();
        if (_idle) return;
        _idle = true;
        _status.Text = Loc.T("modules.other.renderHud.window.idle");
        _fps.Text = _average.Text = _peak.Text = "—";
    }

    public void ShowSample(double fps, double average, double peak)
    {
        ApplyOpacity();
        if (_idle) _status.Text = Loc.T("modules.other.renderHud.window.drawing");
        _idle = false;
        _fps.Text = $"{fps:F1}";
        _average.Text = $"{average:F2}";
        _peak.Text = $"{peak:F2}";
    }

    private void ApplyOpacity()
    {
        byte alpha = _accessibility.HighContrast || !_uiSettings.AdvancedEffectsEnabled ? byte.MaxValue : TranslucentAlpha;
        if (alpha != _opacity && SetLayeredWindowAttributes(_handle, 0, alpha, 2 /* LWA_ALPHA */)) _opacity = alpha;
    }

    private void ApplyCornerRegion(AppWindow window, AppWindowChangedEventArgs args)
    {
        if (_closed || (args is not null && !args.DidSizeChange)) return;
        // DWM does not round layered HWNDs. Clip the native window to the same radius as the XAML card.
        int diameter = (int)Math.Round(CornerRadiusDip * 2 * ScreenService.FromWindow(_handle).DpiScale);
        var size = window.Size;
        nint region = CreateRoundRectRgn(0, 0, size.Width, size.Height, diameter, diameter);
        if (region != 0 && SetWindowRgn(_handle, region, true) == 0) NativeMethods.DeleteObject(region);
    }

    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint handle, uint color, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint handle, nint region, bool redraw);
    [DllImport("gdi32.dll")] private static extern nint CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
}
