using InkCanvas.App.Services;
using InkCanvas.Controls.Controls;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace InkCanvas.App.Views;

internal static class MessageDialogLayout
{
    public static void Attach(Window window, string message, int theme, Button dismiss, Button primary = null, Button alternate = null)
    {
        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 16, IsTextSelectionEnabled = true };
        var body = new Grid { Padding = new Thickness(24, 16, 24, 20), RowSpacing = 20 };
        body.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        body.Children.Add(new ScrollViewer
        {
            Content = text,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        var buttons = new StackPanel
        {
            Orientation = alternate is null ? Orientation.Horizontal : Orientation.Vertical,
            HorizontalAlignment = alternate is null ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
            Spacing = 8,
        };
        if (primary is not null)
        {
            primary.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            buttons.Children.Add(primary);
        }
        if (alternate is not null)
        {
            buttons.Children.Add(alternate);
            foreach (var action in new[] { primary, alternate, dismiss })
                if (action is not null) action.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        buttons.Children.Add(dismiss);
        Grid.SetRow(buttons, 1);
        body.Children.Add(buttons);
        var escape = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, args) => { args.Handled = true; window.Close(); };
        body.KeyboardAccelerators.Add(escape);

        window.Content = body;
        WindowChrome.MakeStandard(window, 520, alternate is null ? 280 : 400, resizable: false);
        if (window.AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsMinimizable = false;
        WindowFrame.Attach(window, body).UseMica();
        WindowChrome.ApplyTheme(window, theme);
        body.Loaded += (_, _) => dismiss.Focus(FocusState.Programmatic);
    }

    public static Button Button(string label) => new() { Content = label, MinWidth = 104, MinHeight = 44 };
}
