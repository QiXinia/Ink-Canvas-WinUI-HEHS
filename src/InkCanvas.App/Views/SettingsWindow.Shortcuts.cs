using InkCanvas.App.Services;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Settings;
using InkCanvas.Platform.Input;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace InkCanvas.App.Views;

public sealed partial class SettingsWindow
{
    private void BuildShortcutSettings()
    {
        _content.Children.Add(ButtonRow(Loc.T("settings.shortcuts.reset.title"), null, () =>
        {
            S.Shortcuts.Reset();
            Commit();
        }, Loc.T("settings.shortcuts.reset.action")));
        foreach (var command in ShortcutSettings.Commands)
        {
            if (command.Action is ShortcutAction.Undo or ShortcutAction.Annotate or ShortcutAction.NextSlide)
                AddSection(command.Action switch
                {
                    ShortcutAction.Undo => Loc.T("settings.shortcuts.section.edit"),
                    ShortcutAction.Annotate => Loc.T("settings.shortcuts.section.window"),
                    _ => Loc.T("settings.shortcuts.section.ppt"),
                });
            var button = new Button { MinHeight = 36, MinWidth = 116, HorizontalContentAlignment = HorizontalAlignment.Center };
            var row = new Grid { MinHeight = 44, ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = command.Label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(button, 1);
            row.Children.Add(button);
            button.Click += async (_, _) => await EditShortcutAsync(command, button.XamlRoot);
            void Refresh()
            {
                string chord = S.Shortcuts.Get(command.Action).ToString();
                button.Content = chord;
                AutomationProperties.SetName(button, Loc.T("settings.shortcuts.accessible", command.Label, chord));
            }
            Refresh();
            _refreshControls.Add(Refresh);
            _content.Children.Add(Searchable(Card(row), Loc.T("settings.shortcuts.dialog.title", command.Label), command.Default.ToString()));
        }
    }

    private async Task EditShortcutAsync(ShortcutDefinition command, XamlRoot root)
    {
        var current = S.Shortcuts.Get(command.Action);
        var candidate = current;
        var input = new ShortcutCaptureBox { Header = Loc.T("settings.shortcuts.dialog.newChord"), Text = current.ToString() };
        AutomationProperties.SetName(input, Loc.T("settings.shortcuts.dialog.accessible"));
        var feedback = new InfoBar { IsClosable = false, Severity = InfoBarSeverity.Warning };
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = Loc.T("settings.shortcuts.dialog.title", command.Label),
            PrimaryButtonText = Loc.T("settings.shortcuts.dialog.save"),
            SecondaryButtonText = Loc.T("settings.shortcuts.dialog.restoreDefault"),
            CloseButtonText = Loc.T("settings.shortcuts.dialog.cancel"),
            IsPrimaryButtonEnabled = false,
            IsSecondaryButtonEnabled = current != command.Default,
            Content = new StackPanel
            {
                Spacing = 12,
                Children = { input, feedback },
            },
        };
        var registration = (_shell as ShellController)?.ShortcutRegistration;
        dialog.Opened += (_, _) => input.Focus(FocusState.Programmatic);
        input.Recorded += chord =>
        {
            candidate = chord;
            dialog.IsPrimaryButtonEnabled = Validate(chord, probeSystem: false) && chord != current;
        };
        dialog.PrimaryButtonClick += (_, args) => args.Cancel = !Validate(candidate, probeSystem: true);
        dialog.SecondaryButtonClick += (_, args) => args.Cancel = !Validate(command.Default, probeSystem: true);
        bool wasSuspended = registration?.IsSuspended == true;
        if (registration is not null) registration.IsSuspended = true;
        try
        {
            LocalizedTypography.Apply(dialog);
            var result = await dialog.ShowAsync();
            if (_closed || result == ContentDialogResult.None) return;
            if (S.Shortcuts.TrySet(command.Action, result == ContentDialogResult.Secondary ? command.Default : candidate)) Commit();
        }
        finally
        {
            if (registration is not null) registration.IsSuspended = wasSuspended;
        }

        bool Validate(ShortcutChord chord, bool probeSystem)
        {
            string error = S.Shortcuts.ValidationError(command.Action, chord);
            if (error is null && probeSystem && registration?.CanRegister((HotkeyModifiers)chord.Modifiers, chord.Key) == false)
                error = Loc.T("settings.shortcuts.dialog.occupied");
            feedback.Message = error ?? "";
            feedback.IsOpen = error is not null;
            return error is null;
        }
    }
}

internal sealed class ShortcutCaptureBox : TextBox
{
    public event Action<ShortcutChord> Recorded;

    public ShortcutCaptureBox()
    {
        IsReadOnly = true;
        IsSpellCheckEnabled = false;
        PreviewKeyDown += CaptureKey;
    }

    private void CaptureKey(object sender, KeyRoutedEventArgs args)
    {
        var chord = KeyboardShortcutScope.ReadChord(args.Key);
        if (args.Key == VirtualKey.Tab || args.Key == VirtualKey.Escape && chord.Modifiers == ShortcutModifiers.None) return;
        args.Handled = true;
        if (args.KeyStatus.WasKeyDown || chord.Key is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or >= 0xA0 and <= 0xA5) return;
        Record(chord);
    }

    internal void Record(ShortcutChord chord)
    {
        Text = chord.ToString();
        Recorded?.Invoke(chord);
    }
}

