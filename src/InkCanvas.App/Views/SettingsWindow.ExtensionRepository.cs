using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Update;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;

namespace InkCanvas.App.Views;

public sealed partial class SettingsWindow
{
    private readonly List<Action> _repositoryRefreshers = new();
    private IReadOnlyList<ExtensionRelease> _displayedCatalog;
    private int _displayedPending;
    private TextBlock _repositoryStatus;

    private void RefreshRepositoryUpdates()
    {
        if (_closed) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_closed) return;
            var updates = _services.ExtensionUpdates;
            RefreshRepositoryStatus();
            foreach (var refresh in _repositoryRefreshers) refresh();
            RefreshUpdateControls();
            // Catalog is filtered for developer mode and materialized on every read.
            // Changing progress must leave the focused card and scroll position intact.
            if (_workspace?.SelectedPage == Loc.T("settings.nav.modules") &&
                (_displayedCatalog is null || !_displayedCatalog.SequenceEqual(updates.Catalog)
                    || _displayedPending != updates.Pending.Count))
                QueueRebuild();
        });
    }

    private void RefreshRepositoryStatus()
    {
        string status = _services.ExtensionUpdates.Status;
        if (_repositoryStatus is not null && _repositoryStatus.Text != status) _repositoryStatus.Text = status;
    }

    private void BuildRepositoryExtensions()
    {
        var updates = _services.ExtensionUpdates;
        if (!_indexingSearch)
        { _repositoryRefreshers.Clear(); _displayedCatalog = updates.Catalog; _displayedPending = updates.Pending.Count; }
        AddSection(Loc.T("settings.extensions.section.repository"));
        _content.Children.Add(InfoRow(Loc.T("settings.extensions.repository.info")));
        var controls = new WrapPanel();
        var check = new Button { Content = Loc.T("settings.extensions.check"), MinHeight = 40 };
        var all = new Button { Content = Loc.T("settings.extensions.updateAll"), MinHeight = 40 };
        var restart = new Button { Content = Loc.T("settings.extensions.restartApply"), MinHeight = 40 };
        Accessible(check, Loc.T("settings.extensions.check.accessible")); Accessible(all, Loc.T("settings.extensions.updateAll.accessible")); Accessible(restart, Loc.T("settings.extensions.restartApply.accessible"));
        check.Click += async (_, _) => await updates.CheckAsync();
        all.Click += async (_, _) => await updates.UpdateAllAsync();
        restart.Click += (_, _) => RestartApp();
        controls.Children.Add(check); controls.Children.Add(all); controls.Children.Add(restart);
        _content.Children.Add(Card(controls));
        void RefreshButtons()
        {
            check.IsEnabled = !updates.IsBusy;
            all.IsEnabled = !updates.IsBusy && updates.Catalog.Any(item => updates.HasUpdate(item) && updates.CanInstall(item));
            restart.Visibility = updates.HasReadyInstall ? Visibility.Visible : Visibility.Collapsed;
            restart.IsEnabled = !updates.IsBusy;
        }
        RefreshButtons(); if (!_indexingSearch) _repositoryRefreshers.Add(RefreshButtons);
        var status = new TextBlock { Text = updates.Status, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 6, 4, 8) };
        _content.Children.Add(status); if (!_indexingSearch) _repositoryStatus = status;
        foreach (var result in _services.ExtensionInstalls.Results.Where(result => !result.Success))
            _content.Children.Add(InfoRow(Loc.T("settings.extensions.installFailed", result.Message)));
        if (!_indexingSearch && !updates.HasChecked && !updates.IsBusy) DispatcherQueue.TryEnqueue(async () =>
        { if (!_closed) await updates.CheckAsync(); });
    }
}
