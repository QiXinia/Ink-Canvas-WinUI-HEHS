using InkCanvas.Features.Tools;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Settings;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.App.Views;

public sealed partial class SettingsWindow
{
    private readonly string _rosterDirectory;
    private ClassroomRosterEditor _rosterEditor;
    private Border _rosterCard;
    private bool _allowRosterClose, _confirmingRosterClose;
    private bool _revealRoster;

    private void BuildLotterySettings()
    {
        _content.Children.Add(SliderRow(Loc.T("settings.lottery.peopleCount.title"), () => S.Rand.PeopleCount, 1, 9999,
            value => S.Rand.PeopleCount = (int)value));
        _content.Children.Add(ComboRow(Loc.T("settings.lottery.samplingMode.title"), new[] { Loc.T("settings.lottery.samplingMode.soft"), Loc.T("settings.lottery.samplingMode.uniform"), Loc.T("settings.lottery.samplingMode.unique") },
            () => (int)S.Rand.SamplingMode, value => S.Rand.SamplingMode = (LotterySamplingMode)value));
        _content.Children.Add(CooldownNumberRow(Loc.T("settings.lottery.cooldownHalfLife.title"), () => S.Rand.CooldownHalfLifeDays,
            value => S.Rand.CooldownHalfLifeDays = value, .25, 3650, 1,
            Loc.T("settings.lottery.cooldownHalfLife.note")));
        _content.Children.Add(CooldownNumberRow(Loc.T("settings.lottery.penaltyStrength.title"), () => S.Rand.CooldownPenaltyStrength,
            value => S.Rand.CooldownPenaltyStrength = value, .1, 10, .1,
            Loc.T("settings.lottery.penaltyStrength.note")));
        _content.Children.Add(ButtonRow(Loc.T("settings.lottery.clearCooldown.title"), Loc.T("settings.lottery.clearCooldown.note"), async () =>
        {
            var dialog = new ContentDialog { Title = Loc.T("dialogs.lottery.clearCooldown.title"), Content = Loc.T("dialogs.lottery.clearCooldown.message"),
                PrimaryButtonText = Loc.T("dialogs.lottery.clearCooldown.confirm"), CloseButtonText = Loc.T("dialogs.common.cancel"), XamlRoot = ((FrameworkElement)Content).XamlRoot };
            LocalizedTypography.Apply(dialog);
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                try
                {
                    if (File.Exists(Path.Combine(_rosterDirectory, "Names.txt")))
                        _services.Lottery.LoadNames(ClassroomRoster.Load(_rosterDirectory));
                    _services.Lottery.ClearCurrentCooldownMemory();
                    ShowNotification(Loc.T("settings.lottery.cooldownCleared"));
                }
                catch (Exception exception) { ShowNotification(Loc.T("settings.lottery.rosterLoadFailed", exception.Message), InfoBarSeverity.Error); }
            }
        }, Loc.T("settings.lottery.clearCooldown.action")));
        if (_indexingSearch)
        {
            _content.Children.Add(Searchable(Card(new TextBlock { Text = Loc.T("settings.lottery.rosterSection") }), Loc.T("settings.lottery.rosterSection"), Loc.T("settings.lottery.rosterKeywords")));
            return;
        }
        if (_rosterEditor is null)
        {
            _rosterEditor = new ClassroomRosterEditor(this, _rosterDirectory);
            _rosterEditor.Saved += names =>
            {
                _services.Lottery.LoadNames(names);
                ShowNotification(Loc.T("settings.lottery.rosterSaved", names.Count));
            };
        }
        if (_rosterCard is not null) _rosterCard.Child = null;
        var card = _rosterCard = Card(_rosterEditor);
        card.Margin = new Thickness(0, 12, 0, 0);
        _content.Children.Add(new TextBlock { Text = Loc.T("settings.lottery.rosterSection"), FontSize = 20,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 0) });
        _content.Children.Add(Searchable(card, Loc.T("settings.lottery.rosterSection"), Loc.T("settings.lottery.rosterKeywords")));
        if (_revealRoster) QueueRosterReveal();
    }

    internal void RevealRosterEditor()
    {
        _revealRoster = true;
        _workspace.RevealContent();
        QueueRosterReveal();
    }

    private void QueueRosterReveal()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_closed || !_revealRoster || _rosterCard is null || _workspace.SelectedPage != Loc.T("settings.nav.lottery")) return;
            _workspace.ScrollToElement(_rosterCard);
            _revealRoster = false;
        });
    }

    private UIElement CooldownNumberRow(string title, Func<double> get, Action<double> set,
        double minimum, double maximum, double step, string description)
    {
        var number = new NumberBox { Value = get(), Minimum = minimum, Maximum = maximum, SmallChange = step,
            LargeChange = step * 5, MinHeight = 40, MinWidth = 0,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        Accessible(number, title, description);
        number.ValueChanged += (_, args) =>
        {
            if (_building || _synchronizingControls || !number.IsEnabled || !double.IsFinite(args.NewValue) || args.NewValue == get()) return;
            set(args.NewValue); QueueNumericCommit();
        };
        _refreshControls.Add(() =>
        {
            number.Value = get(); number.IsEnabled = S.Rand.SamplingMode == LotterySamplingMode.SoftCooldown;
            ToolTipService.SetToolTip(number, number.IsEnabled ? description : Loc.T("settings.lottery.cooldownDisabled"));
        });
        number.IsEnabled = S.Rand.SamplingMode == LotterySamplingMode.SoftCooldown;
        return Searchable(Card(Row(title, number, description, 180)), title, description);
    }

    private async void OnRosterSettingsClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowRosterClose || _rosterEditor is null || !_rosterEditor.HasChanges && !_rosterEditor.IsBusy) return;
        args.Cancel = true;
        if (_confirmingRosterClose || _rosterEditor.IsBusy) return;
        _confirmingRosterClose = true;
        try
        {
            _workspace.SelectPage(Loc.T("settings.nav.lottery"));
            if (await _rosterEditor.ConfirmCloseAsync()) { _allowRosterClose = true; Close(); }
        }
        finally { _confirmingRosterClose = false; }
    }
}

