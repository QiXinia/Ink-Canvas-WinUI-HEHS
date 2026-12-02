using InkCanvas.Platform.Interop;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace InkCanvas.Controls.Lifecycle;

public static class WindowActivation
{
    /// <summary>Show an interactive window in response to an explicit open or reopen command.</summary>
    public static void Show(Window window)
    {
        nint handle = WindowNative.GetWindowHandle(window);
        if (NativeMethods.HasExStyle(handle, NativeMethods.WS_EX_NOACTIVATE))
        {
            window.AppWindow.Show(activateWindow: false);
            return;
        }
        if (window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        window.Activate();
        if (NativeMethods.GetForegroundWindow() != handle) NativeMethods.SetForegroundWindow(handle);
    }
}
