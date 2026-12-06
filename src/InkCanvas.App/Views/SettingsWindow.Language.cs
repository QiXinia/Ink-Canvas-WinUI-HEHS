using System.Diagnostics;
using InkCanvas.App.Services;
using InkCanvas.Controls.Theming;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace InkCanvas.App.Views;

/// <summary>
/// Appearance → interface language: picker, pack import and the restart prompt.
/// <para>
/// The picker lists <c>auto</c>, the built-in en-US table and every discovered pack. The
/// selection is committed like any other setting, but the effective table is built at startup,
/// so a restart is required (and offered inline).
/// </para>
/// </summary>
public sealed partial class SettingsWindow
{
    private UIElement LanguageRow()
    {
        var combo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 0,
            MinHeight = 40,
        };

        void AddOption(string tag, UIElement content)
        {
            var item = new ComboBoxItem { Content = content, Tag = tag };
            AutomationProperties.SetName(item, tag);
            combo.Items.Add(item);
        }

        AddOption("auto", new TextBlock { Text = Loc.T("settings.appearance.language.auto") });
        AddOption("en-US", LanguageOption("English (United States)", builtIn: true));
        foreach (var pack in _services.LanguagePacks.Discover()
                     .OrderBy(LanguageName, StringComparer.CurrentCultureIgnoreCase))
        {
            AddOption(pack.Locale, LanguageOption(LanguageName(pack), builtIn: false));
        }

        combo.SelectedIndex = LanguageIndex(combo, S.Appearance.Language);
        Accessible(combo, Loc.T("settings.appearance.language.title"));
        combo.SelectionChanged += (_, _) =>
        {
            if (_building || _synchronizingControls) return;
            if (combo.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
            if (string.Equals(S.Appearance.Language, tag, StringComparison.OrdinalIgnoreCase)) return;
            S.Appearance.Language = tag;
            Commit();
            _ = ShowRestartPrompt();
        };

        var import = new Button
        {
            Content = Loc.T("settings.appearance.language.import"),
            MinWidth = 0,
            MinHeight = 40,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        Accessible(import, Loc.T("settings.appearance.language.import"));
        import.Click += async (_, _) => await ImportLanguagePack();

        var openFolder = new Button
        {
            Content = Loc.T("settings.appearance.language.openFolder"),
            MinWidth = 0,
            MinHeight = 40,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        Accessible(openFolder, Loc.T("settings.appearance.language.openFolder"));
        openFolder.Click += (_, _) => OpenLanguagePackFolder();

        var editor = new StackPanel { Spacing = 8 };
        editor.Children.Add(combo);
        editor.Children.Add(import);
        editor.Children.Add(openFolder);

        string header = Loc.T("settings.appearance.language.title");
        return Searchable(Card(Row(header, editor, Loc.T("settings.appearance.language.note"), editorWidth: 320)), header);
    }

    private string LanguageName(LanguagePack pack)
    {
        BuiltinLocale locale = _services.AvailableLanguages.FirstOrDefault(candidate =>
            string.Equals(candidate.Tag, pack.Locale, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(locale?.NativeName)) return locale.NativeName;
        return string.IsNullOrWhiteSpace(pack.Name) ? pack.Locale : pack.Name;
    }

    private static UIElement LanguageOption(string name, bool builtIn)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        if (builtIn)
        {
            panel.Children.Add(new TextBlock
            {
                Text = Loc.T("settings.appearance.language.builtIn"),
                FontSize = 12,
                Opacity = 0.7,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        return panel;
    }

    private static int LanguageIndex(ComboBox combo, string tag)
    {
        for (int index = 0; index < combo.Items.Count; index++)
        {
            if (combo.Items[index] is ComboBoxItem { Tag: string candidate }
                && string.Equals(candidate, tag, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }
        return 0;
    }

    private async Task ImportLanguagePack()
    {
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add(".iclang");
            picker.FileTypeFilter.Add(".zip");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowChrome.GetHwnd(this));
            var file = await picker.PickSingleFileAsync();
            if (file is null || _closed) return;

            string error = _services.LanguagePacks.Import(file.Path);
            if (error is null)
            {
                ShowNotification(Loc.T("settings.appearance.language.importSuccess"));
                QueueRebuild();
            }
            else
            {
                ShowNotification(Loc.T("settings.appearance.language.importFailed", error), InfoBarSeverity.Error);
            }
        }
        catch (Exception exception)
        {
            ShowNotification(Loc.T("settings.appearance.language.importFailed", exception.Message), InfoBarSeverity.Error);
        }
    }

    private void OpenLanguagePackFolder()
    {
        try
        {
            string directory = Path.Combine(_services.Store.Directory, "LanguagePacks");
            Directory.CreateDirectory(directory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{directory}\"") { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            ShowNotification(Loc.T("settings.storage.openFailed", exception.Message), InfoBarSeverity.Error);
        }
    }

    private async Task ShowRestartPrompt()
    {
        if (_closed || Content is not FrameworkElement root || root.XamlRoot is null) return;
        var dialog = new ContentDialog
        {
            Title = Loc.T("settings.appearance.language.restartTitle"),
            Content = Loc.T("settings.appearance.language.restartMessage"),
            PrimaryButtonText = Loc.T("settings.appearance.language.restartNow"),
            CloseButtonText = Loc.T("settings.appearance.language.later"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root.XamlRoot,
        };
        LocalizedTypography.Apply(dialog);
        ContentDialogResult result;
        try { result = await dialog.ShowAsync(); }
        catch (InvalidOperationException) { return; }
        if (result != ContentDialogResult.Primary) return;

        try
        {
            if (Environment.ProcessPath is { } executable)
                Process.Start(new ProcessStartInfo(executable) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            ShowNotification(Loc.T("settings.notice.restartFailedDetail", exception.Message), InfoBarSeverity.Error);
            return;
        }
        Application.Current.Exit();
    }
}
