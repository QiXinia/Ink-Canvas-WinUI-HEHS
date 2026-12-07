using InkCanvas.Core.Settings;
using InkCanvas.Platform.Interop;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace InkCanvas.Controls.Controls;

public static class KeyboardShortcutScope
{
    public static ShortcutChord ReadChord(VirtualKey key)
    {
        var modifiers = ShortcutModifiers.None;
        if (NativeMethods.GetKeyState(0x11) < 0) modifiers |= ShortcutModifiers.Control;
        if (NativeMethods.GetKeyState(0x10) < 0) modifiers |= ShortcutModifiers.Shift;
        if (NativeMethods.GetKeyState(0x12) < 0) modifiers |= ShortcutModifiers.Alt;
        if (NativeMethods.GetKeyState(0x5B) < 0 || NativeMethods.GetKeyState(0x5C) < 0) modifiers |= ShortcutModifiers.Windows;
        return new((uint)key, modifiers);
    }

    public static bool IsTextInput(DependencyObject source)
    {
        for (var element = source; element is not null;
            element = (element as FrameworkElement)?.Parent ?? (element is UIElement ? VisualTreeHelper.GetParent(element) : null))
            if (element is TextBox or RichEditBox or PasswordBox or NumberBox or AutoSuggestBox or ComboBox or Slider or ContentDialog) return true;
        return false;
    }

    public static bool HasTextInputFocus(FrameworkElement root) => root?.XamlRoot is { } xamlRoot
        && IsTextInput(FocusManager.GetFocusedElement(xamlRoot) as DependencyObject);
}
