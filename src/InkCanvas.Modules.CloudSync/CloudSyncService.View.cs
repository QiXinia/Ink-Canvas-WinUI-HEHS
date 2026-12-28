using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.CloudSync;

internal sealed partial class CloudSyncService
{
    public FrameworkElement CreateSettingsView()
    {
        var panel = new StackPanel { Spacing = 12 };
        var service = new TextBox { Header = Loc.T("modules.other.cloudSync.view.serviceHeader"), Text = _state.ServiceUrl, PlaceholderText = Loc.T("modules.other.cloudSync.view.servicePlaceholder"), MinHeight = 44 };
        var email = new TextBox { Header = Loc.T("modules.other.cloudSync.view.account"), Text = _state.Email, MinHeight = 44 };
        var password = new PasswordBox { Header = Loc.T("modules.other.cloudSync.view.password"), MinHeight = 44 };
        var invitation = new PasswordBox { Header = Loc.T("modules.other.cloudSync.view.invitation"), MinHeight = 44 };
        var notice = new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational,
            Message = Loc.T("modules.other.cloudSync.view.notice") };
        var status = new TextBlock { Text = _status, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var enabled = new ToggleSwitch { Header = Loc.T("modules.other.cloudSync.view.autoBackup"), IsOn = _state.Enabled };
        var preferences = new ToggleSwitch { Header = Loc.T("modules.other.cloudSync.view.syncPreferences"), IsOn = _state.SyncPreferences };
        var interval = new NumberBox { Header = Loc.T("modules.other.cloudSync.view.interval"), Minimum = 1, Maximum = 120, Value = _state.IntervalMinutes,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        var files = new StackPanel { Spacing = 8 };
        var buttons = new List<Button>();
        bool busy = false;
        void Update()
        {
            status.Text = _status;
            bool signedIn = !string.IsNullOrWhiteSpace(_state.UserId);
            enabled.IsEnabled = preferences.IsEnabled = interval.IsEnabled = signedIn && !busy;
            service.IsEnabled = email.IsEnabled = password.IsEnabled = invitation.IsEnabled = !busy;
            foreach (var button in buttons) button.IsEnabled = !busy;
        }
        async Task Run(Func<Task> action)
        {
            if (busy || !await _gate.WaitAsync(0)) return;
            busy = true; Update();
            try { await action(); }
            catch (Exception error) { Status(error is ArgumentException or InvalidOperationException or IOException ? error.Message : Loc.T("modules.other.cloudSync.view.operationFailed")); }
            finally { busy = false; _gate.Release(); if (!_disposed) Update(); }
        }
        Button Action(string text, Func<Task> action)
        {
            var button = new Button { Content = text, MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(button, text);
            button.Click += async (_, _) => await Run(action);
            buttons.Add(button);
            return button;
        }
        var signIn = Action(Loc.T("modules.other.cloudSync.view.signIn"), async () =>
        {
            string endpoint = ValidateServiceUrl(service.Text);
            string account = email.Text.Trim().ToLowerInvariant();
            if (password.Password.Length < 12) throw new ArgumentException(Loc.T("modules.other.cloudSync.view.passwordLength"));
            string previousEndpoint = _state.ServiceUrl;
            _changingPresentationAccount = true;
            LoginResult login;
            try
            {
                if (endpoint != previousEndpoint || account != _state.Email) await InvalidatePresentationAccount();
                _state.ServiceUrl = endpoint;
                login = string.IsNullOrWhiteSpace(invitation.Password)
                    ? await SendAsync<LoginResult>(HttpMethod.Post, "v1/auth/login", new { email = account, password = password.Password }, false)
                    : await SendAsync<LoginResult>(HttpMethod.Post, "v1/auth/register", new { email = account, password = password.Password, invitation = invitation.Password }, false);
            }
            catch { _state.ServiceUrl = previousEndpoint; throw; }
            finally { _changingPresentationAccount = false; }
            if (_state.ServiceUrl != previousEndpoint || login.User.Id != _state.UserId)
            {
                _state.Pending.Clear(); _state.PreferenceVersion = 0;
                _state.Enabled = _state.SyncPreferences = _state.PreferencesDirty = false;
                enabled.IsOn = preferences.IsOn = false;
            }
            AcceptLogin(login);
            password.Password = invitation.Password = "";
            email.Text = _state.Email;
            files.Children.Clear();
            Status(Loc.T("modules.other.cloudSync.view.signedIn", _state.Email));
        });
        enabled.Toggled += (_, _) => { if (busy) return; _state.Enabled = enabled.IsOn; Save(); if (enabled.IsOn) _ = SyncAsync(); };
        preferences.Toggled += (_, _) => { if (busy) return; _state.SyncPreferences = preferences.IsOn; _state.PreferencesDirty = preferences.IsOn; Save(); };
        interval.ValueChanged += (_, args) =>
        {
            if (busy || !double.IsFinite(args.NewValue)) return;
            _state.IntervalMinutes = (int)Math.Clamp(args.NewValue, 1, 120);
            _timer.Interval = TimeSpan.FromMinutes(_state.IntervalMinutes); Save();
        };
        var sync = new Button { Content = Loc.T("modules.other.cloudSync.view.syncNow"), MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(sync, Loc.T("modules.other.cloudSync.view.syncNow"));
        sync.Click += async (_, _) => await SyncAsync();
        var list = Action(Loc.T("modules.other.cloudSync.view.viewFiles"), async () =>
        {
            var result = await SendAsync<FileList>(HttpMethod.Get, "v1/files?limit=100");
            files.Children.Clear();
            foreach (var file in result.Files)
            {
                var download = new Button { Content = Loc.T("modules.other.cloudSync.view.restoreCopy"), MinHeight = 44 };
                download.Click += async (_, _) => await Run(() => DownloadAsync(file));
                files.Children.Add(new SettingsRow(file.Name, download, 0,
                    file.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm") + " · " + (file.Size / 1024d / 1024).ToString("0.0") + " MiB"));
            }
            if (result.Files.Length == 0) files.Children.Add(new TextBlock { Text = Loc.T("modules.other.cloudSync.view.noFiles") });
            Status(result.NextBefore is null ? Loc.T("modules.other.cloudSync.view.filesRefreshed") : Loc.T("modules.other.cloudSync.view.filesLimited"));
        });
        var restore = Action(Loc.T("modules.other.cloudSync.view.restoreCloud"), () => RestorePreferencesAsync(false));
        var publish = Action(Loc.T("modules.other.cloudSync.view.publishLocal"), () => RestorePreferencesAsync(true));
        var logout = Action(Loc.T("modules.other.cloudSync.view.logout"), async () =>
        {
            _changingPresentationAccount = true;
            try
            {
                await InvalidatePresentationAccount();
                await SendAsync<System.Text.Json.JsonElement>(HttpMethod.Post, "v1/auth/logout");
            }
            finally
            {
                _changingPresentationAccount = false;
                StoreRefresh(null); _accessToken = null; _state.Enabled = _state.SyncPreferences = false; _state.UserId = "";
                _state.Pending.Clear(); _state.PreferenceVersion = 0; _state.PreferencesDirty = false;
                enabled.IsOn = preferences.IsOn = false; Save(); files.Children.Clear(); Status(Loc.T("modules.other.cloudSync.view.loggedOut"));
            }
        });
        panel.Children.Add(notice);
        foreach (var control in new UIElement[] { service, email, password, invitation, signIn, enabled, preferences, interval,
            sync, status, list, files, restore, publish, logout }) panel.Children.Add(control);
        panel.Loaded += (_, _) => { Changed += Update; Update(); };
        panel.Unloaded += (_, _) => Changed -= Update;
        Update();
        return panel;
    }
}
