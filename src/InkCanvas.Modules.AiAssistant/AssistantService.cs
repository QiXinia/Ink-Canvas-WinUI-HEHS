using System.Text.Json;
using InkCanvas.Core.AiAssistant;
using InkCanvas.Core.Localization;
using InkCanvas.Controls.Controls;
using InkCanvas.Controls.Lifecycle;
using InkCanvas.Host.Contracts;
using InkCanvas.Modules.AiAssistant.Providers;
using InkCanvas.Platform.System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.AiAssistant;

internal sealed partial class AssistantService : IAiAssistantService, IAiConnectionSettings, IDisposable
{
    private const string StorageId = "inkcanvas.ai-assistant";
    private readonly IAiAssistantHost _host;
    private readonly ICanvasToolsHost _canvasHost;
    private readonly AiConnectionStore _connections;
    private readonly string _preferencesPath;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly DispatcherQueueTimer _saveTimer;
    private readonly AiProviderClient _client = new();
    private AssistantPreferences _preferences = new();
    private AssistantWorkspace _workspace;
    private Guid _workspaceDocumentId;
    private AssistantWindow _window;
    private Window _connectionWindow;
    private CancellationTokenSource _cancellation;
    private AssistantChatTurn _activeTurn;
    private CanvasToolTarget _activeTarget;
    private (int Id, int Index, int Animation) _lastSlide;
    private Action _flushActiveTurn;
    private bool _disposed, _dirty, _executingTool, _openingBoard;
    private string _loadError;
    private int _generation;

    public AssistantService(IAiAssistantHost host, ICanvasToolsHost canvasHost, AiConnectionStore connections, string directory)
    {
        _host = host; _canvasHost = canvasHost; _connections = connections;
        _preferencesPath = Path.Combine(directory, "assistant.json");
        try { if (File.Exists(_preferencesPath)) _preferences = AssistantPreferences.Read(File.ReadAllBytes(_preferencesPath)); }
        catch (Exception exception) { Core.Diagnostics.FileLog.WriteLogToFile("助手设置读取失败 " + exception.Message); }
        _saveTimer = _dispatcher.CreateTimer(); _saveTimer.Interval = TimeSpan.FromMilliseconds(750); _saveTimer.IsRepeating = false;
        _saveTimer.Tick += (_, _) => Flush();
        _host.Board.DocumentChanged += OnDocumentChanged;
        _host.Board.Snapshotting += Flush;
        _canvasHost.TargetChanged += OnTargetChanged;
    }

    public bool IsOpen => _window is not null;
    public FrameworkElement CreateSettingsView()
    {
        if (_connections is null)
            return new TextBlock { Text = Loc.T("modules.ai.service.configReadFailed"), TextWrapping = TextWrapping.Wrap };
        var current = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var manage = new Button { Content = Loc.T("modules.ai.service.manageProviders"), MinHeight = 40 };
        AutomationProperties.SetName(manage, Loc.T("modules.ai.service.manageProviders"));
        manage.Click += (_, _) => OpenConnectionManager();
        var entry = new StackPanel { Spacing = 8, Children = { current, manage } };
        void Update()
        {
            current.Text = _connections.Active is { } active
                ? Loc.T("modules.ai.service.currentConnection", active.Name, active.Model) : Loc.T("modules.ai.service.noModelSelected");
        }
        Update();
        entry.Loaded += (_, _) => { _connections.Changed += Update; Update(); };
        entry.Unloaded += (_, _) => _connections.Changed -= Update;
        return entry;
    }

    private void OpenConnectionManager()
    {
        if (_disposed || _connections is null) return;
        if (_connectionWindow is { } current)
        {
            WindowActivation.Show(current);
            return;
        }
        var window = new Window { Title = Loc.T("modules.ai.service.providerSettingsTitle") };
        var view = new AiConnectionSettingsView(_connections);
        window.Content = view;
        _canvasHost.ConfigureWindow(window, 860, 720);
        WindowFrame.Attach(window, view).UseMica().Header.IconSource = new SymbolIconSource { Symbol = Symbol.Contact };
        _connectionWindow = window;
        window.Closed += (_, _) => _connectionWindow = null;
        WindowActivation.Show(window);
    }

    public FrameworkElement CreateBehaviorSettingsView()
    {
        var view = new StackPanel { Spacing = 12 };
        var tools = new ToggleSwitch { Header = Loc.T("modules.ai.service.toolsEnabled"), OnContent = Loc.T("modules.ai.service.on"), OffContent = Loc.T("modules.ai.service.off"), IsOn = _preferences.ToolsEnabled };
        var budget = new NumberBox { Header = Loc.T("modules.ai.service.contextTokens"), Minimum = 8192, Maximum = 1048576, Value = _preferences.ContextTokens,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        var threshold = new NumberBox { Header = Loc.T("modules.ai.service.compactPercent"), Minimum = 50, Maximum = 95, Value = _preferences.CompactAtPercent,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        var instructions = new TextBox { Header = Loc.T("modules.ai.service.teacherInstructions"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            MinHeight = 100, MaxHeight = 240, Text = _preferences.Instructions };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
        void Save()
        {
            try
            {
                _preferences.ToolsEnabled = tools.IsOn;
                _preferences.ContextTokens = double.IsFinite(budget.Value) ? Math.Clamp((int)budget.Value, 8192, 1048576) : AssistantPreferences.DefaultContextTokens;
                _preferences.CompactAtPercent = double.IsFinite(threshold.Value) ? Math.Clamp((int)threshold.Value, 50, 95) : 80;
                _preferences.Instructions = instructions.Text;
                Directory.CreateDirectory(Path.GetDirectoryName(_preferencesPath)!);
                string temporary = _preferencesPath + ".tmp";
                File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(_preferences));
                File.Move(temporary, _preferencesPath, true); error.Text = "";
            }
            catch (Exception exception) { error.Text = exception.Message; }
        }
        tools.Toggled += (_, _) => { if (!tools.IsOn) CancelActive(); Save(); };
        budget.ValueChanged += (_, _) => Save(); threshold.ValueChanged += (_, _) => Save(); instructions.LostFocus += (_, _) => Save();
        view.Children.Add(tools); view.Children.Add(budget); view.Children.Add(threshold); view.Children.Add(instructions); view.Children.Add(error); return view;
    }

    public void Open()
    {
        if (_disposed) return;
        if (_window is not null) { _window.ShowPanel(); return; }
        EnsureWorkspace();
        var window = new AssistantWindow(_host.Settings.Appearance.Theme); _window = window;
        window.SetPlacementBounds(() => _host.AssistantPlacementBounds);
        window.ConfigureEdgeHandle += (handle, topmost) => _host.ConfigureEdgeHandle(handle, topmost);
        window.ConfigureFullScreenWindow += _host.ConfigureFullScreenWindow;
        window.SetWorkspace(_workspace);
        window.ConfigureModelPicker(_connections, OpenConnectionManager);
        window.Changed += MarkDirty; window.StopRequested += CancelActive; window.ConversationChanging += CancelActive;
        window.SendRequested += chat => _ = SendAsync(chat);
        window.CaptureRequested += ReferenceWorkspace;
        window.RetryRequested += id =>
        {
            var chat = _workspace.Active; var turn = chat?.Turns.LastOrDefault();
            if (turn?.Id != id || _cancellation is not null || turn.Tools.Count > 0) return;
            chat.Draft = turn.Question; chat.DraftAttachments = turn.Attachments.ToList(); chat.Turns.RemoveAt(chat.Turns.Count - 1);
            chat.SummarizedTurns = Math.Min(chat.SummarizedTurns, chat.Turns.Count);
            window.SetWorkspace(_workspace); _ = SendAsync(chat);
        };
        window.Closed += () => { CancelActive(); Flush(); if (ReferenceEquals(_window, window)) _window = null; };
        _host.ConfigureWindow(window); window.UseNativeFrame(); WindowActivation.Show(window);
        if (!string.IsNullOrEmpty(_loadError)) window.ReportError(_loadError);
    }

    private void EnsureWorkspace()
    {
        if (_workspace is null) ReadWorkspace();
    }

    private void ReadWorkspace()
    {
        _saveTimer.Stop();
        _dirty = false;
        _workspaceDocumentId = _host.Board.DocumentId;
        try { _workspace = AssistantWorkspace.Load(_host.Board.ReadExtension(StorageId)); _loadError = null; }
        catch (Exception exception) { _workspace = new(); _loadError = Loc.T("modules.ai.service.historyUnreadable") + exception.Message; }
    }

    private void ShowWorkspace()
    {
        _window?.SetWorkspace(_workspace);
        _window?.ReportError(_loadError);
    }

    private AssistantChat ContinueInOpenedBoard(AssistantChat previous, AssistantChatTurn turn)
    {
        ReadWorkspace();
        var chat = _workspace.CreateChat();
        chat.Title = previous.Title;
        chat.Thinking = previous.Thinking;
        chat.Effort = previous.Effort;
        chat.Turns.Add(turn);
        ShowWorkspace();
        _activeTarget = _canvasHost.CaptureTarget();
        return chat;
    }

    private void MarkDirty() { _dirty = true; if (!_saveTimer.IsRunning) _saveTimer.Start(); }
    private void Flush()
    {
        _flushActiveTurn?.Invoke();
        _saveTimer.Stop();
        if (!_dirty || _workspace is null || _workspaceDocumentId != _host.Board.DocumentId || !string.IsNullOrEmpty(_loadError)) return;
        _host.Board.WriteExtension(StorageId, _workspace.Save()); _dirty = false;
    }
    private void OnDocumentChanged()
    {
        // The tool's returned document ID determines whether this was its own navigation.
        if (_openingBoard) { _saveTimer.Stop(); return; }
        CancelActive(false);
        ReadWorkspace();
        ShowWorkspace();
    }
    private void OnTargetChanged()
    {
        if (_executingTool || _cancellation is null || _activeTarget is not null && _canvasHost.IsCurrent(_activeTarget)) return;
        CancelActive();
    }
    public void NotifyBoardChanged() => OnTargetChanged();
    public void SetCanvasVisible(bool visible) => _window?.SetCanvasVisible(visible);
    public void NotifySlideChanged(int slideId, int slideIndex, int animationStep)
    {
        var source = (slideId, slideIndex, animationStep);
        if (source == _lastSlide) return;
        _lastSlide = source;
        if (!_executingTool && _activeTarget?.Kind == "screen") CancelActive();
    }
    private void CancelActive() => CancelActive(true);
    private void CancelActive(bool persist)
    {
        _flushActiveTurn?.Invoke(); _flushActiveTurn = null;
        _generation++; _cancellation?.Cancel(); _cancellation = null; _executingTool = _openingBoard = false; _toolImagesAvailable = 0;
        if (_activeTurn is { State: "running" } turn) { turn.State = "stopped"; turn.Activity = ""; turn.Refresh(); }
        _activeTurn = null; _activeTarget = null; _window?.SetBusy(false);
        if (!persist || _workspace is null) return;
        if (_workspaceDocumentId != _host.Board.DocumentId)
        {
            ReadWorkspace();
            ShowWorkspace();
        }
        else { MarkDirty(); Flush(); }
    }

    public void Review(int slideId, int slideIndex, int animationStep, string text)
    {
        Open(); CancelActive();
        var chat = _workspace.CreateChat(); chat.Title = Loc.T("modules.ai.service.coursewareRecord");
        chat.Turns.Add(new() { Answer = text ?? "", State = "done" }); _window.SetWorkspace(_workspace); MarkDirty();
    }
    public void Dispose()
    {
        if (_disposed) return;
        CancelActive(); Flush(); _disposed = true;
        _host.Board.DocumentChanged -= OnDocumentChanged; _host.Board.Snapshotting -= Flush;
        _canvasHost.TargetChanged -= OnTargetChanged; _saveTimer.Stop();
        _connectionWindow?.Close();
        _window?.Close(); _window = null; _client.Dispose();
    }
}
