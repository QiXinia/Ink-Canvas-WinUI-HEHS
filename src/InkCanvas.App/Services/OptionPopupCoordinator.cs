using InkCanvas.Controls.Controls;
using InkCanvas.Controls.Lifecycle;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace InkCanvas.App.Services;

/// <summary>Opening an option pane dismisses other unpinned panes, including other tool families.</summary>
internal static class OptionPopupCoordinator
{
    private sealed class Pane(Window window, PopupHeader header, Action dismiss)
    {
        public Window Window { get; } = window;
        public PopupHeader Header { get; } = header;
        public Action Dismiss { get; } = dismiss;
        public bool Visible, Closed;
    }

    // All registrations and window events run on the application's UI thread.
    private static readonly List<Pane> Panes = new();

    public static void DismissUnpinned()
    {
        foreach (var pane in Panes.ToArray())
            if (!pane.Closed && !pane.Header.IsPinned && pane.Window.AppWindow.IsVisible)
                pane.Dismiss();
    }

    public static Action Attach(Window window, PopupHeader header, Func<bool> reuse = null,
        Action beforeHide = null, Action afterHide = null)
    {
        var appWindow = window.AppWindow;
        bool closed = false;
        void Dismiss()
        {
            if (closed || !appWindow.IsVisible) return;
            if (header.IsPinned || reuse?.Invoke() != true)
            {
                window.Close();
                return;
            }
            beforeHide?.Invoke();
            appWindow.Hide();
            afterHide?.Invoke();
        }

        var pane = new Pane(window, header, Dismiss);
        Panes.Add(pane);
        if (reuse is not null)
            _ = new WindowIdleResources(window, window.Close, static () => { }, TimeSpan.FromSeconds(45));

        void CollapseOthers()
        {
            foreach (var other in Panes.ToArray())
                if (other != pane && !other.Closed && !other.Header.IsPinned && other.Window.AppWindow.IsVisible)
                    other.Dismiss();
        }

        void Changed(AppWindow sender, AppWindowChangedEventArgs args)
        {
            if (pane.Closed || !args.DidVisibilityChange) return;
            bool visible = sender.IsVisible;
            bool opened = visible && !pane.Visible;
            pane.Visible = visible;
            if (opened) CollapseOthers();
        }

        void PinChanged()
        {
            if (!pane.Closed && pane.Visible && !header.IsPinned) CollapseOthers();
        }

        appWindow.Changed += Changed;
        header.PinChanged += PinChanged;
        window.Closed += (_, _) =>
        {
            pane.Closed = closed = true;
            appWindow.Changed -= Changed;
            header.PinChanged -= PinChanged;
            Panes.Remove(pane);
            // Unregister first so resetting a closed pane cannot dismiss another open pane.
            header.IsPinned = false;
        };
        return Dismiss;
    }
}
