using System.Runtime.InteropServices;
using System.Text.Json;
using InkCanvas.App.Services;
using InkCanvas.App.Views;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Settings;
using InkCanvas.Ink;
using InkCanvas.Platform.Input;
using InkCanvas.Platform.Interop;
using InkCanvas.Platform.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace InkCanvas.App.Diagnostics;

internal static class ShortcutRegression
{
    public static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new List<object>();
        using var services = new AppServices(Path.Combine(directory, "settings"));
        services.Settings.Startup.IsAutoUpdate = false;
        services.Settings.PowerPoint.PowerPointSupport = false;
        services.Settings.Automation.MinimumAutomationStrokeNumber = int.MaxValue;
        services.Settings.Automation.IsAutoClearWhenExitingWritingMode = false;
        using var shell = new ShellController(services);
        shell.Start(); shell.StartInClickThrough();
        using var probe = new LayeredInkWindow(0, 0, 1, 1);
        const int probeId = 700;
        const uint key = 0x86; // Ctrl+Shift+F23 isolates the OS registration check from other running copies.
        const HotkeyModifiers modifiers = HotkeyModifiers.Control | HotkeyModifiers.Shift;
        nint foreground = 0;
        bool realForegroundAvailable = NativeMethods.GetForegroundWindow() != 0;
        try
        {
            var bar = shell.OpenWindows.OfType<FloatingBarWindow>().Single();
            foreground = WindowChrome.GetHwnd(bar);
            NativeMethods.SetForegroundWindow(WindowChrome.GetHwnd(bar)); await Task.Delay(80);
            bool free = CanReserve();
            Check("native test key starts available", free);
            if (!free) throw new InvalidOperationException("The isolated test key is already registered.");
            shell.Overlay.Hotkeys.Register(modifiers, key, services.OverlayInk.Undo, () => shell.IsOverlayShortcutContext(foreground));
            Check("mouse mode does not register editing keys", Id() is null && CanReserve() && !shell.IsOverlayShortcutContext(foreground));
            Seed(services.OverlayInk);
            shell.ToggleClickThrough();
            NativeMethods.SetForegroundWindow(WindowChrome.GetHwnd(bar)); await Task.Delay(80);
            shell.Overlay.Hotkeys.Refresh();
            var first = Id();
            Check("writing mode registers the native editing key", first.HasValue && !CanReserve() && shell.IsOverlayShortcutContext(foreground));
            if (first is not { } firstId) throw new InvalidOperationException($"Writing shortcut inactive. Foreground={NativeMethods.GetForegroundWindow()}, bar={WindowChrome.GetHwnd(bar)}");
            shell.Overlay.Hotkeys.Dispatch(firstId);
            Check("writing undo acts once on screen ink", services.OverlayInk.Document.Count == 0 && services.OverlayInk.History.CanRedo);
            shell.ToggleClickThrough();
            Check("return to mouse releases the key to other applications", Id() is null && CanReserve());
            Check("queued shortcut from writing is rejected in mouse mode", !shell.Overlay.Hotkeys.Dispatch(firstId) && services.OverlayInk.History.CanRedo);
            shell.ToggleClickThrough(); await Task.Delay(50);
            Check("writing re-entry gets a fresh registration", Id() is { } next && next != firstId);
            services.OverlayInk.Tool = InkTool.Pan;
            await Task.Delay(50);
            Check("pan tool releases drawing shortcuts", Id() is null && CanReserve());
            services.OverlayInk.Tool = InkTool.Pen;
            shell.OpenSettings(); await Task.Delay(150);
            foreground = WindowChrome.GetHwnd(shell.OpenWindows.OfType<SettingsWindow>().Single()); shell.Overlay.Hotkeys.Refresh();
            Check("settings window suspends canvas shortcuts", !shell.IsCanvasShortcutContext(foreground) && Id() is null && CanReserve());
            shell.OpenWindows.OfType<SettingsWindow>().Single().Close();
            foreground = WindowChrome.GetHwnd(bar);
            NativeMethods.SetForegroundWindow(WindowChrome.GetHwnd(bar)); await Task.Delay(100);
            shell.Overlay.Hotkeys.Refresh();
            Check("return from settings restores writing shortcuts", shell.IsOverlayShortcutContext(foreground) && Id().HasValue);
            shell.ToggleClickThrough(); shell.ToggleBoard(); await Task.Delay(120);
            var board = shell.OpenWindows.OfType<BoardWindow>().Single();
            var c = board.CurrentController; Seed(c);
            Check("whiteboard uses local undo instead of a global registration", !shell.OverlayShortcutsEnabled
                && shell.Overlay.Hotkeys.GetRegisteredId(HotkeyModifiers.Control, 0x5A) is null);
            Check("whiteboard local undo works exactly once", board.TryHandleBoardShortcut(VirtualKey.Z, true, false, false, null)
                && c.Document.Count == 0 && c.History.CanRedo);
            Check("whiteboard local redo restores ink", board.TryHandleBoardShortcut(VirtualKey.Y, true, false, false, null) && c.Document.Count == 1);
            c.Tool = InkTool.Pan;
            foreach (var shortcut in new[] { VirtualKey.Z, VirtualKey.Y, VirtualKey.E, VirtualKey.A, VirtualKey.Delete })
                Check("whiteboard mouse/pan ignores " + shortcut, !board.TryHandleBoardShortcut(shortcut, shortcut != VirtualKey.Delete, false, false, null)
                    && c.Document.Count == 1 && !c.HasSelection);
            c.Tool = InkTool.Select;
            Check("text entry owns undo in the whiteboard", !board.TryHandleBoardShortcut(VirtualKey.Z, true, false, false, new TextBox()) && c.Document.Count == 1);
            Check("number editor owns undo", !board.TryHandleBoardShortcut(VirtualKey.Z, true, false, false, new NumberBox()) && c.Document.Count == 1);
            Check("other modifier combinations do not run canvas undo", !board.TryHandleBoardShortcut(VirtualKey.Z, true, true, false, null)
                && !board.TryHandleBoardShortcut(VirtualKey.Z, true, false, true, null) && c.Document.Count == 1);
            board.Close(); await Task.Delay(60);
            Check("leaving board returns to mouse without claiming edit keys", shell.Overlay.ClickThrough && Id() is null && CanReserve());

            shell.OpenSettings();
            await Task.Delay(180);
            var settings = shell.OpenWindows.OfType<SettingsWindow>().Single();
            var settingsHwnd = WindowChrome.GetHwnd(settings);
            var root = (FrameworkElement)settings.Content;
            double dpi = WindowChrome.GetDpiScale(settings);
            settings.AppWindow.ResizeClient(new((int)(1024 * dpi), (int)(670 * dpi)));
            settings.SelectCategory("快捷键");
            await Task.Delay(120);
            var navigation = Descendants(root).OfType<NavigationView>().Single();
            var item = (NavigationViewItem)navigation.SelectedItem;
            Check("settings use a wide navigation pane and taller rows at desktop width",
                navigation.DisplayMode == NavigationViewDisplayMode.Expanded && navigation.IsPaneOpen
                && navigation.OpenPaneLength == 272 && item.ActualHeight >= 44);
            settings.AppWindow.ResizeClient(new((int)(680 * dpi), (int)(530 * dpi)));
            await Task.Delay(120);
            Check("settings navigation adapts to compact width", navigation.DisplayMode == NavigationViewDisplayMode.Compact);
            var undo = Descendants(root).OfType<Button>().Single(button => AutomationProperties.GetName(button).StartsWith("修改撤销快捷键"));
            NativeMethods.SetForegroundWindow(settingsHwnd);
            Invoke(undo);
            await Task.Delay(150);
            var dialog = VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot)
                .SelectMany(popup => Descendants(popup.Child)).OfType<ContentDialog>().Single();
            var input = Descendants(dialog).OfType<ShortcutCaptureBox>().Single();
            bool nativeInput = NativeMethods.GetForegroundWindow() == settingsHwnd;
            Check("recording focuses the input and temporarily releases global shortcuts", input.FocusState != FocusState.Unfocused
                && shell.Overlay.Hotkeys.IsSuspended && shell.Overlay.Hotkeys.GetRegisteredId(HotkeyModifiers.Alt, 'B') is null);
            if (nativeInput) SendChord((byte)'Y', shift: false); else input.Record(new('Y', ShortcutModifiers.Control));
            await Task.Delay(80);
            Check("recording reports a duplicate without modifying settings", input.Text == "Ctrl + Y" && !dialog.IsPrimaryButtonEnabled
                && services.Settings.Shortcuts.Get(ShortcutAction.Undo) == new ShortcutChord('Z', ShortcutModifiers.Control));
            const byte customKey = 0x87; // Ctrl+Shift+F24.
            var custom = new ShortcutChord(customKey, ShortcutModifiers.Control | ShortcutModifiers.Shift);
            if (nativeInput) SendChord(customKey, shift: true); else input.Record(custom);
            await Task.Delay(80);
            checks.Add(new { check = "records the complete key chord", passed = input.Text == custom.ToString() && dialog.IsPrimaryButtonEnabled, nativeInput });
            var save = Descendants(dialog).OfType<Button>().Single(button => (button.Content as string) == "保存");
            bool occupied = NativeMethods.RegisterHotKey(probe.Handle, probeId, (uint)modifiers, customKey);
            if (!occupied) throw new InvalidOperationException("Could not reserve the test chord.");
            try
            {
                Invoke(save);
                await Task.Delay(80);
                Check("an occupied Windows chord is rejected without closing the editor", shell.Overlay.Hotkeys.IsSuspended
                    && Descendants(dialog).OfType<InfoBar>().Any(info => info.IsOpen && info.Message.Contains("占用")));
            }
            finally { NativeMethods.UnregisterHotKey(probe.Handle, probeId); }
            Invoke(save);
            await Task.Delay(120);
            Check("saving the recording updates the setting and persists it", !shell.Overlay.Hotkeys.IsSuspended
                && services.Store.Load().Shortcuts.Get(ShortcutAction.Undo) == custom && (undo.Content as string) == custom.ToString());
            settings.Close();
            Seed(services.OverlayInk);
            shell.ToggleClickThrough();
            NativeMethods.SetForegroundWindow(WindowChrome.GetHwnd(bar));
            await Task.Delay(120);
            shell.Overlay.Hotkeys.Refresh();
            int? registered = shell.Overlay.Hotkeys.GetRegisteredId(modifiers, customKey);
            Check("custom native undo replaces the default registration", registered.HasValue
                && shell.Overlay.Hotkeys.GetRegisteredId(HotkeyModifiers.Control, 'Z') is null);
            int remaining = services.OverlayInk.Document.Count;
            if (nativeInput) SendChord(customKey, shift: true);
            else if (registered is { } identifier) shell.Overlay.Hotkeys.Dispatch(identifier);
            await Task.Delay(100);
            Check("custom native undo edits the overlay", services.OverlayInk.Document.Count == remaining - 1);
            shell.ToggleClickThrough();
            shell.ToggleBoard();
            await Task.Delay(120);
            var reopenedBoard = shell.OpenWindows.OfType<BoardWindow>().Single();
            var ink = reopenedBoard.CurrentController;
            Seed(ink);
            remaining = ink.Document.Count;
            Check("board uses the new chord and releases the previous chord",
                !reopenedBoard.TryHandleBoardShortcut(VirtualKey.Z, true, false, false, null)
                && !reopenedBoard.TryHandleBoardShortcut((VirtualKey)custom.Key, true, true, false, new TextBox())
                && reopenedBoard.TryHandleBoardShortcut((VirtualKey)custom.Key, true, true, false, null)
                && ink.Document.Count == remaining - 1);
            services.Settings.Shortcuts.Reset();
            services.ApplySettings();
            Check("reset restores the default board shortcut", reopenedBoard.TryHandleBoardShortcut(VirtualKey.Z, true, false, false, null));
        }
        catch (Exception ex) { checks.Add(new { check = "shortcut regression exception", passed = false, error = ex.ToString() }); }
        finally
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "shortcuts.json"), JsonSerializer.Serialize(new { realForegroundAvailable,
                foregroundContextSuppliedByTest = true, checks }, new JsonSerializerOptions { WriteIndented = true }));
            shell.Dispose(); Application.Current.Exit();
        }
        void Check(string name, bool passed) => checks.Add(new { check = name, passed });
        int? Id() => shell.Overlay.Hotkeys.GetRegisteredId(modifiers, key);
        bool CanReserve()
        {
            bool registered = NativeMethods.RegisterHotKey(probe.Handle, probeId, (uint)(modifiers | HotkeyModifiers.NoRepeat), key);
            if (registered) NativeMethods.UnregisterHotKey(probe.Handle, probeId);
            return registered;
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        if (root is null) yield break;
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private static void Invoke(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();

    private static void SendChord(byte key, bool shift)
    {
        KeybdEvent(0x11, 0, 0, 0);
        if (shift) KeybdEvent(0x10, 0, 0, 0);
        KeybdEvent(key, 0, 0, 0);
        KeybdEvent(key, 0, 2, 0);
        if (shift) KeybdEvent(0x10, 0, 2, 0);
        KeybdEvent(0x11, 0, 2, 0);
    }

    [DllImport("user32.dll", EntryPoint = "keybd_event")]
    private static extern void KeybdEvent(byte key, byte scan, uint flags, nuint extra);

    private static void Seed(InkController controller)
    {
        controller.Tool = InkTool.Pen;
        var point = new OverlayPointer(994, 50, 50, .5f, 0, 0, OverlayPointerKind.Mouse, 0);
        controller.OnPointerDown(point); controller.OnPointerUp(point with { X = 100, Y = 100 });
    }
}
