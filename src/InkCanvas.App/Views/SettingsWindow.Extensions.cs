using InkCanvas.Extensions;
using InkCanvas.Extensibility;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Update;
using InkCanvas.Controls.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.App.Views;

public sealed partial class SettingsWindow
{
    private readonly Dictionary<string, (Border Card, Control Focus)> _extensionCards = new(StringComparer.Ordinal);

    private void RefreshExtensionsPage() => DispatcherQueue.TryEnqueue(() =>
    {
        _searchIndexed = false;
        if (!_closed && _workspace?.SelectedPage == Loc.T("settings.nav.modules")) QueueRebuild();
        else if (!_closed) RefreshControls();
    });

    private void BuildExtensionsCategory()
    {
        if (!_indexingSearch) _extensionCards.Clear();
        AddSection(Loc.T("settings.extensions.developer.title"));
        _content.Children.Add(ToggleRow(Loc.T("settings.extensions.developer.enabled"), () => S.Advanced.EnableDeveloperOptions,
            value =>
            {
                S.Advanced.EnableDeveloperOptions = value;
                RefreshExtensionsPage();
            },
            note: Loc.T("settings.extensions.developer.note")));
        BuildRepositoryExtensions();
        AddSection(Loc.T("settings.extensions.section.native"));
        _content.Children.Add(InfoRow(Loc.T("settings.extensions.native.info")));
        if (_services.Modules.Status.Count == 0) _content.Children.Add(InfoRow(Loc.T("settings.extensions.native.pending")));
        var commands = (_shell?.ExtensionCommands ?? _services.Plugins.Commands).ToArray();
        var displayed = new HashSet<(RepositoryExtensionKind Kind, string Id)>();
        var nativeModules = ExtensionGrid();
        foreach (var module in _services.Modules.Status.OrderBy(module => module.Name, StringComparer.CurrentCulture))
        {
            if (ExtensionFeed.IsDeveloperOnly(module.Id) && !S.Advanced.EnableDeveloperOptions) continue;
            nativeModules.Children.Add(ExtensionCard(module.Id, module.Name, RepositoryExtensionKind.Module, module, commands));
            displayed.Add((RepositoryExtensionKind.Module, module.Id));
        }
        AddSection(Loc.T("settings.extensions.section.external"));
        _content.Children.Add(ButtonRow(Loc.T("settings.extensions.openUserDir.title"), Loc.T("settings.extensions.openUserDir.note"), () =>
        {
            try
            {
                string path = Path.Combine(_services.Store.Directory, "Plugins"); Directory.CreateDirectory(path);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) { ShowNotification(ex.Message); }
        }));
        if (_services.Plugins.Status.Count == 0) _content.Children.Add(InfoRow(Loc.T("settings.extensions.none")));
        var externalPlugins = ExtensionGrid();
        foreach (var plugin in _services.Plugins.Status.OrderBy(plugin => plugin.Name, StringComparer.CurrentCulture))
        {
            externalPlugins.Children.Add(ExtensionCard(plugin.Id, plugin.Name, RepositoryExtensionKind.Plugin, plugin, commands));
            displayed.Add((RepositoryExtensionKind.Plugin, plugin.Id));
        }
        var available = _services.ExtensionUpdates.Catalog.Where(release => !displayed.Contains((release.Kind, release.Id))).ToArray();
        if (available.Length == 0) return;
        AddSection(Loc.T("settings.extensions.section.available"));
        var availablePlugins = ExtensionGrid();
        foreach (var release in available)
            availablePlugins.Children.Add(ExtensionCard(release.Id, release.Name, release.Kind, null, commands));
    }

    private Grid ExtensionGrid()
    {
        var grid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(0) });
        void ArrangeCards()
        {
            int columns = grid.ActualWidth >= 800 && grid.Children.Count > 1 ? 2 : 1;
            grid.ColumnDefinitions[1].Width = columns == 2 ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            int rows = (grid.Children.Count + columns - 1) / columns;
            if (grid.RowDefinitions.Count == rows) return;
            grid.RowDefinitions.Clear();
            for (int row = 0; row < rows; row++) grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            for (int index = 0; index < grid.Children.Count; index++)
            {
                var card = (FrameworkElement)grid.Children[index];
                Grid.SetColumn(card, index % columns);
                Grid.SetRow(card, index / columns);
            }
        }
        grid.Loading += (_, _) => ArrangeCards();
        grid.SizeChanged += (_, _) => ArrangeCards();
        _content.Children.Add(grid);
        return grid;
    }

    private void SetModuleEnabled(string id, bool enabled)
    {
        bool previous = !_services.ExtensionPreferences.DisabledModules.Contains(id);
        if (enabled) _services.ExtensionPreferences.DisabledModules.Remove(id);
        else _services.ExtensionPreferences.DisabledModules.Add(id);
        try { _services.ExtensionStore.Save(_services.ExtensionPreferences); }
        catch (Exception ex)
        {
            if (previous) _services.ExtensionPreferences.DisabledModules.Remove(id);
            else _services.ExtensionPreferences.DisabledModules.Add(id);
            ShowNotification(Loc.T("settings.extensions.saveFailed", ex.Message)); QueueRebuild();
            return;
        }
        if (id is "inkcanvas.inkcast" or "inkcanvas.easytier" or "inkcanvas.cloud-sync")
        {
            _services.Modules.ApplyEnabledPreference(id, _services.ExtensionPreferences.DisabledModules);
            QueueRebuild();
        }
        else ShowNotification(Loc.T("settings.extensions.restartPending"));
    }

    private Border ExtensionCard(string id, string name, RepositoryExtensionKind kind, ExtensionStatus status,
        IReadOnlyList<ExtensionCommand> commands)
    {
        var updates = _services.ExtensionUpdates;
        var release = updates.Catalog.FirstOrDefault(item => item.Id == id && item.Kind == kind);
        var actions = new WrapPanel();
        var update = ExtensionAction(Loc.T("settings.extensions.checkUpdate"), name + Loc.T("settings.extensions.cardUpdateSuffix"));
        actions.Children.Add(update);
        update.Click += async (_, _) =>
        {
            if (release is not null) await updates.InstallAsync(release);
            else await updates.CheckAsync();
        };
        if (release is not null) Accessible(update, release.Name + Loc.T("settings.extensions.cardUpdateSuffix"));

        if (kind == RepositoryExtensionKind.Module && _services.Modules.CanRetry(id)
            && !_services.ExtensionPreferences.DisabledModules.Contains(id))
        {
            var retry = ExtensionAction(Loc.T("settings.extensions.retryAfterRestart"), name + Loc.T("settings.extensions.cardRetrySuffix"));
            retry.Click += (_, _) =>
            {
                _services.Modules.RetryOnRestart(id);
                retry.IsEnabled = false;
                ShowNotification(Loc.T("settings.extensions.moduleRetry"));
            };
            actions.Children.Add(retry);
        }
        else if (kind == RepositoryExtensionKind.Plugin && _services.Plugins.CanRetry(id)
            && _services.ExtensionPreferences.EnabledPlugins.Contains(id))
        {
            var retry = ExtensionAction(Loc.T("settings.extensions.retry"), name + Loc.T("settings.extensions.cardRetry"));
            retry.Click += async (_, _) =>
            {
                retry.IsEnabled = false;
                await SetPluginEnabledAsync(id, true);
            };
            actions.Children.Add(retry);
        }

        FrameworkElement toggle = new Border { Visibility = Visibility.Collapsed };
        if (kind is RepositoryExtensionKind.Module or RepositoryExtensionKind.Plugin)
        {
            bool installed = status is not null && status.State != ExtensionState.NotInstalled;
            bool Enabled() => installed && (kind == RepositoryExtensionKind.Module
                ? !_services.ExtensionPreferences.DisabledModules.Contains(id)
                : _services.ExtensionPreferences.EnabledPlugins.Contains(id) && !_services.Plugins.RequiresApproval(id));
            var control = new ToggleSwitch { IsOn = Enabled(), OnContent = Loc.T("settings.extensions.toggle.on"), OffContent = Loc.T("settings.extensions.toggle.off"), MinWidth = 0, MinHeight = 40, IsEnabled = installed };
            Accessible(control, name + (kind == RepositoryExtensionKind.Module ? Loc.T("settings.extensions.moduleSuffix") : Loc.T("settings.extensions.pluginSuffix")),
                installed ? null : Loc.T("settings.extensions.installToEnable"));
            control.Toggled += async (_, _) =>
            {
                if (_building || _synchronizingControls || !control.IsEnabled || control.IsOn == Enabled()) return;
                if (kind == RepositoryExtensionKind.Module) SetModuleEnabled(id, control.IsOn);
                else
                {
                    control.IsEnabled = false;
                    try { await SetPluginEnabledAsync(id, control.IsOn); }
                    finally { if (!_closed) control.IsEnabled = installed; }
                }
                Commit();
            };
            _refreshControls.Add(() => control.IsOn = Enabled());
            toggle = control;
        }
        var row = Row(name, toggle);
        var panel = new StackPanel { Spacing = 12, Children = { row } };
        var dependencies = kind == RepositoryExtensionKind.Module ? _services.Modules.Dependencies(id) : _services.Plugins.Dependencies(id);
        foreach (var dependency in dependencies) panel.Children.Add(ExtensionDependencyRow(dependency));
        panel.Children.Add(actions);
        var card = Searchable(Card(panel), name, Loc.T("settings.extensions.searchKeywords") + " " + id + " " + release?.Name);
        AutomationProperties.SetAutomationId(card, "extension-card-" + id);
        if (!_indexingSearch) _extensionCards.TryAdd(id, (card, toggle is ToggleSwitch { IsEnabled: true } toggleControl ? toggleControl : update));
        foreach (var command in commands.Where(command => command.PluginId == id))
        {
            var button = ExtensionAction(kind == RepositoryExtensionKind.Module && command.CommandId == "open" ? Loc.T("settings.extensions.openWindow") : command.Title,
                command.Title, command.Description);
            button.IsEnabled = _shell is not null;
            if (_shell is null) ToolTipService.SetToolTip(button, Loc.T("settings.extensions.hostMissing"));
            button.Click += async (_, _) => { if (_shell is not null) await _shell.ExecuteExtensionCommandAsync(command); };
            actions.Children.Add(button);
            Searchable(card, command.Title, command.Description);
        }
        var pages = _moduleSettingsPages.Where(page => page.Id == id || page.Id.StartsWith(id + ".", StringComparison.Ordinal)).ToArray();
        foreach (var page in pages)
        {
            var button = ExtensionAction(pages.Length == 1 ? Loc.T("settings.extensions.settings") : page.Name, Loc.T("settings.extensions.settingsWithName", name, page.Name));
            button.Click += (_, _) => _workspace.SelectPage(page.Name);
            actions.Children.Add(button);
            Searchable(card, name + " " + Loc.T("settings.extensions.settings"), page.Name + " " + page.SearchTerms);
        }
        void Refresh()
        {
            var pending = updates.Pending.FirstOrDefault(item => item.Id == id);
            var details = new List<string>();
            string installed = status is null || status.State == ExtensionState.NotInstalled
                ? Loc.T("settings.extensions.notInstalled")
                : Loc.T("settings.extensions.installed", status.Version, StateText(status.State));
            details.Add(installed + (release is null ? "" : Loc.T("settings.extensions.repoVersion", release.Version)));
            string description = release?.Description ?? ExtensionFeed.Known.GetValueOrDefault(id).Description;
            if (!string.IsNullOrWhiteSpace(description)) details.Add(description);
            if (pending is not null) details.Add(pending.CanApplyOn(updates.HostVersion)
                ? Loc.T("settings.extensions.pendingRestart", pending.Version)
                : Loc.T("settings.extensions.pendingHost", pending.Version, pending.MinimumHostVersion));
            if (!string.IsNullOrWhiteSpace(status?.Error)) details.Add(status.Error);
            string reason = release is null ? null : updates.UnavailableReason(release);
            if (reason is not null) details.Add(reason);
            row.Description = string.Join("\n", details);
            if (release is null)
            {
                update.Content = updates.HasChecked ? Loc.T("settings.extensions.noRepoVersion") : Loc.T("settings.extensions.checkUpdate");
                update.IsEnabled = !updates.IsBusy && !updates.HasChecked;
                ToolTipService.SetToolTip(update, updates.HasChecked ? Loc.T("settings.extensions.noRepo.tooltip") : Loc.T("settings.extensions.getVersions.tooltip"));
            }
            else
            {
                update.Content = updates.ActiveId == id ? Loc.T("settings.extensions.preparing") : updates.FailedInstall(id) ? Loc.T("settings.extensions.redownload")
                    : pending is not null ? (pending.CanApplyOn(updates.HostVersion) ? Loc.T("settings.extensions.pendingRestartShort") : Loc.T("settings.extensions.pendingHostShort"))
                    : updates.InstalledVersion(release) is null ? Loc.T("settings.extensions.install") : updates.HasUpdate(release) ? Loc.T("settings.extensions.update") : Loc.T("settings.extensions.upToDate");
                update.IsEnabled = updates.CanInstall(release);
                ToolTipService.SetToolTip(update, reason ?? release.Asset.Name);
            }
        }
        Refresh();
        if (!_indexingSearch) _repositoryRefreshers.Add(Refresh);
        return card;
    }

    private SettingsRow ExtensionDependencyRow(ExtensionDependency dependency)
    {
        string name = _services.Modules.Status.FirstOrDefault(module => module.Id == dependency.Id)?.Name
            ?? _services.Plugins.Status.FirstOrDefault(plugin => plugin.Id == dependency.Id)?.Name
            ?? _services.ExtensionUpdates.Catalog.FirstOrDefault(release => release.Id == dependency.Id)?.Name
            ?? dependency.Id;
        var parts = new List<string>
        {
            Loc.T(dependency.Optional ? "settings.extensions.dependency.optional" : "settings.extensions.dependency.required"),
            Loc.T(dependency.State switch
            {
                DependencyState.Ready => "settings.extensions.dependency.ready",
                DependencyState.Missing => "settings.extensions.dependency.missing",
                DependencyState.Disabled => "settings.extensions.dependency.disabled",
                DependencyState.IncompatibleVersion => "settings.extensions.dependency.versionMismatch",
                DependencyState.CapabilityMissing => "settings.extensions.dependency.capabilityMissing",
                DependencyState.Cycle => "settings.extensions.dependency.cycle",
                _ => "settings.extensions.dependency.unavailable",
            }),
        };
        if (dependency.Version is { } installed) parts.Add(Loc.T("settings.extensions.dependency.installedVersion", installed));
        if (dependency.MinimumVersion is { } from) parts.Add(Loc.T("settings.extensions.dependency.minimum", from));
        if (dependency.MaximumVersionExclusive is { } until) parts.Add(Loc.T("settings.extensions.dependency.maximum", until));
        if (dependency.Capability is { } capability) parts.Add(Loc.T("settings.extensions.dependency.capability", capability));
        var locate = ExtensionAction(Loc.T("settings.extensions.dependency.locate"), Loc.T("settings.extensions.dependency.locateNamed", name));
        locate.Click += (_, _) =>
        {
            if (!_extensionCards.TryGetValue(dependency.Id, out var target))
            {
                ShowNotification(Loc.T("settings.extensions.dependency.notInCatalog", name), InfoBarSeverity.Informational);
                return;
            }
            _workspace.RevealContent();
            target.Card.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true, VerticalAlignmentRatio = .2 });
            if (target.Focus.IsEnabled) target.Focus.Focus(FocusState.Programmatic);
        };
        return Row(name, locate, string.Join(" · ", parts));
    }

    private static Button ExtensionAction(string label, string accessibleName, string description = null)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
            MinHeight = 40, MinWidth = 0, MaxWidth = 320, Padding = new Thickness(12, 6, 12, 6),
        };
        Accessible(button, accessibleName, description);
        ToolTipService.SetToolTip(button, description ?? accessibleName);
        return button;
    }

    private async Task SetPluginEnabledAsync(string id, bool enabled)
    {
        var preferences = _services.ExtensionPreferences;
        bool previous = preferences.EnabledPlugins.Contains(id);
        preferences.PluginApprovals.TryGetValue(id, out var oldApproval);
        bool saved = false;
        try
        {
            PluginApproval approval = null;
            if (enabled)
            {
                var review = await _services.Plugins.ReviewApprovalAsync(id);
                if (_closed || (oldApproval?.Matches(review.Approval) != true && !await ConfirmPluginApprovalAsync(review.Name, review.Approval)))
                    return;
                approval = review.Approval;
                preferences.PluginApprovals[id] = approval;
                preferences.EnabledPlugins.Add(id);
            }
            else preferences.EnabledPlugins.Remove(id);
            _services.ExtensionStore.Save(preferences);
            saved = true;
            await _services.Plugins.SetEnabledAsync(id, enabled, approval);
        }
        catch (Exception ex)
        {
            if (previous && !saved) preferences.EnabledPlugins.Add(id); else preferences.EnabledPlugins.Remove(id);
            if (oldApproval is null) preferences.PluginApprovals.Remove(id); else preferences.PluginApprovals[id] = oldApproval;
            try { _services.ExtensionStore.Save(preferences); } catch { }
            if (!_closed) ShowNotification(Loc.T("settings.extensions.pluginStateFailed", ex.Message));
        }
        finally { if (!_closed) QueueRebuild(); }
    }

    private async Task<bool> ConfirmPluginApprovalAsync(string name, PluginApproval approval)
    {
        if (Content is not FrameworkElement { XamlRoot: { } root }) return false;
        var permissions = approval.Capabilities.Select(capability => capability switch
        {
            PluginCapability.Notifications => Loc.T("settings.extensions.pluginApproval.notifications"),
            PluginCapability.CanvasWrite => Loc.T("settings.extensions.pluginApproval.canvasWrite"),
            PluginCapability.FileImport => Loc.T("settings.extensions.pluginApproval.fileImport", string.Join(", ", approval.ImportExtensions)),
            _ => capability.ToString(),
        });
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = Loc.T("settings.extensions.pluginApproval.title"),
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        TextWrapping = TextWrapping.Wrap,
                        Text = Loc.T("settings.extensions.pluginApproval.message", name, approval.Version,
                            approval.Capabilities.Length == 0 ? Loc.T("settings.extensions.pluginApproval.none") : string.Join(", ", permissions)),
                    },
                    new TextBlock { Text = approval.Directory, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
                },
            },
            PrimaryButtonText = Loc.T("settings.extensions.pluginApproval.confirm"),
            CloseButtonText = Loc.T("dialogs.common.cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary && !_closed;
    }
    private static string StateText(ExtensionState state) => state switch
    {
        ExtensionState.Running => Loc.T("settings.extensions.state.running"), ExtensionState.Disabled => Loc.T("settings.extensions.state.disabled"), ExtensionState.Starting => Loc.T("settings.extensions.state.starting"),
        ExtensionState.Failed => Loc.T("settings.extensions.state.failed"), ExtensionState.Blocked => Loc.T("settings.extensions.state.blocked"), ExtensionState.Stopped => Loc.T("settings.extensions.state.stopped"), _ => Loc.T("settings.extensions.state.installed"),
    };
}
