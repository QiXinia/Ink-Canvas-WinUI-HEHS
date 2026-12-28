using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace InkCanvas.Modules.InkCast;

internal static class PresentationFullScreen
{
    internal static void Attach(Window window, WindowFrame frame, Button command, Action<bool> changed = null)
    {
        var appWindow = window.AppWindow;
        OverlappedPresenter normal = appWindow.Presenter as OverlappedPresenter;
        command.Click += (_, _) => Toggle();
        var toggle = new KeyboardAccelerator { Key = VirtualKey.F11 };
        toggle.Invoked += (_, args) => { Toggle(); args.Handled = true; };
        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += (_, args) =>
        {
            if (appWindow.Presenter.Kind != AppWindowPresenterKind.FullScreen) return;
            Toggle();
            args.Handled = true;
        };
        frame.KeyboardAccelerators.Add(toggle);
        frame.KeyboardAccelerators.Add(escape);
        appWindow.Changed += OnWindowChanged;
        window.Closed += (_, _) => appWindow.Changed -= OnWindowChanged;
        Update();

        void Toggle()
        {
            if (appWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
            {
                if (normal is not null) appWindow.SetPresenter(normal);
                else appWindow.SetPresenter(AppWindowPresenterKind.Default);
            }
            else
            {
                normal = appWindow.Presenter as OverlappedPresenter;
                appWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
            }
            Update();
        }

        void OnWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
        {
            if (args.DidPresenterChange) Update();
        }

        void Update()
        {
            bool active = appWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;
            frame.ShowTitleBar(!active);
            command.Content = Loc.T(active ? "modules.other.visualizer.toolbar.exitFullscreen" : "modules.other.visualizer.toolbar.fullscreen");
            changed?.Invoke(active);
        }
    }
}
