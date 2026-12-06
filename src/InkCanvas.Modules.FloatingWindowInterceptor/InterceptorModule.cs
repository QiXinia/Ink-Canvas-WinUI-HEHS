using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;
using InkCanvas.Platform.Interop;
using Microsoft.UI.Dispatching;

namespace InkCanvas.Modules.FloatingWindowInterceptor;

public sealed class InterceptorModule : IApplicationModule
{
    private sealed record Rule(string Id, string Label, string ProcessName, string ClassName, string Title,
        int? Style, int Width, int Height);
    private sealed record HiddenWindow(uint Process, uint Thread, string ClassName, string RuleId);

    private static Rule[] Rules =>
    [
        new("seewo5", Loc.T("modules.other.floatingWindowInterceptor.rules.seewo5"), "EasiNote", "HwndWrapper[EasiNote;;*", "", 0x16080000, 550, 200),
        new("seewo5c", Loc.T("modules.other.floatingWindowInterceptor.rules.seewo5c"), "EasiNote5C", "HwndWrapper[EasiNote5C;;*", "", 0x16080000, 550, 200),
        new("seewo-ppt", Loc.T("modules.other.floatingWindowInterceptor.rules.seewoPpt"), "PPTService", "HwndWrapper[PPTService.exe;;*", "", null, 480, 300),
        new("aiclass", Loc.T("modules.other.floatingWindowInterceptor.rules.aiclass"), "ClassIn", "UIWndTransparent", "TransparentWindow", null, 480, 300),
        new("hite", Loc.T("modules.other.floatingWindowInterceptor.rules.hite"), "HiteVision", "Qt5QWindowToolSaveBits", "HiteAnnotation", null, 480, 300),
    ];

    private readonly Dictionary<nint, HiddenWindow> _hidden = new();
    private readonly HashSet<string> _enabled = new(StringComparer.Ordinal);
    private DispatcherQueueTimer _timer;
    private string _settingsPath;

    public void Start(IModuleContext context)
    {
        string root = context.GetService<ICanvasToolsHost>().DataDirectory;
        _settingsPath = Path.Combine(root, "PluginData", "inkcanvas.floating-window-interceptor", "rules.json");
        try
        {
            if (File.Exists(_settingsPath) && new FileInfo(_settingsPath).Length <= 4096)
                _enabled.UnionWith(JsonSerializer.Deserialize<string[]>(File.ReadAllText(_settingsPath)) ?? []);
            _enabled.IntersectWith(Rules.Select(rule => rule.Id));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }

        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(850);
        var scan = context.Protect(Scan);
        _timer.Tick += (_, _) => scan();
        context.RegisterCleanup(context.GetService<IModuleSettingsRegistry>().Register(new(
            "inkcanvas.floating-window-interceptor.settings", Loc.T("modules.other.floatingWindowInterceptor.module.name"), "\uED1A",
            Loc.T("modules.other.floatingWindowInterceptor.settings.keywords"),
            builder =>
            {
                builder.AddInfo(Loc.T("modules.other.floatingWindowInterceptor.settings.info"));
                foreach (var rule in Rules)
                    builder.AddToggle(rule.Label, () => _enabled.Contains(rule.Id), enabled => SetRule(rule.Id, enabled));
                builder.AddStatus(Loc.T("modules.other.floatingWindowInterceptor.settings.statusTitle"), () => Loc.T("modules.other.floatingWindowInterceptor.settings.hiddenCount", _hidden.Count));
            })).Dispose);
        if (_enabled.Count != 0) _timer.Start();
    }

    private void SetRule(string id, bool enabled)
    {
        if (enabled) _enabled.Add(id);
        else
        {
            _enabled.Remove(id);
            foreach (var pair in _hidden.Where(pair => pair.Value.RuleId == id).ToArray()) Restore(pair.Key, pair.Value);
        }
        if (_enabled.Count > 0) { Scan(); _timer.Start(); }
        else _timer.Stop();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            var temporary = _settingsPath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(_enabled));
            File.Move(temporary, _settingsPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Core.Diagnostics.FileLog.WriteLogToFile("浮窗拦截器设置保存失败 " + ex.GetType().Name);
        }
    }

    private void Scan()
    {
        foreach (var pair in _hidden.ToArray())
            if (!IsSameWindow(pair.Key, pair.Value)) _hidden.Remove(pair.Key);
        var foreground = NativeMethods.GetForegroundWindow();
        var names = new Dictionary<uint, string>();
        var enabled = Rules.Where(rule => _enabled.Contains(rule.Id)).ToArray();
        var text = new StringBuilder(512);
        EnumWindows((window, _) =>
        {
            if (window == foreground || !NativeMethods.IsWindowVisible(window) || IsZoomed(window)) return true;
            uint thread = NativeMethods.GetWindowThreadProcessId(window, out uint pid);
            if (thread == 0 || pid == Environment.ProcessId || pid == 0 || GetClassNameW(window, text, text.Capacity) == 0) return true;
            string className = text.ToString();
            foreach (var rule in enabled)
            {
                if (!MatchesClass(rule.ClassName, className) || !GetWindowRect(window, out var rect)) continue;
                if (!names.TryGetValue(pid, out string process))
                {
                    try { using var target = Process.GetProcessById((int)pid); process = target.ProcessName; }
                    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { process = ""; }
                    names[pid] = process;
                }
                if (!string.Equals(rule.ProcessName, process, StringComparison.OrdinalIgnoreCase)) continue;
                int style = (int)GetWindowLongPtrW(window, -16);
                if (rule.Style is int exact ? exact != style : (style & 0x00C00000) != 0) continue;
                text.Clear();
                GetWindowTextW(window, text, text.Capacity);
                if (!text.ToString().Equals(rule.Title, StringComparison.Ordinal)) continue;
                double dpi = Math.Max(96, NativeMethods.GetDpiForWindow(window)) / 96d;
                double width = (rect.Right - rect.Left) / dpi, height = (rect.Bottom - rect.Top) / dpi;
                bool sizeMatches = rule.Style.HasValue
                    ? Math.Abs(width - rule.Width) <= 12 && Math.Abs(height - rule.Height) <= 12
                    : width > 0 && height > 0 && width <= rule.Width && height <= rule.Height;
                if (!sizeMatches) continue;
                if (ShowWindowAsync(window, 0)) _hidden[window] = new(pid, thread, className, rule.Id);
                break;
            }
            return true;
        }, 0);
    }

    private static bool MatchesClass(string pattern, string actual) => pattern.EndsWith('*')
        ? actual.StartsWith(pattern[..^1], StringComparison.Ordinal) : actual == pattern;

    private static bool IsSameWindow(nint window, HiddenWindow saved)
    {
        if (NativeMethods.GetWindowThreadProcessId(window, out uint pid) != saved.Thread || pid != saved.Process) return false;
        var text = new StringBuilder(512);
        return GetClassNameW(window, text, text.Capacity) > 0 && text.ToString() == saved.ClassName;
    }

    private void Restore(nint window, HiddenWindow saved)
    {
        if (IsSameWindow(window, saved)) ShowWindowAsync(window, 4);
        _hidden.Remove(window);
    }

    public void Stop()
    {
        _timer?.Stop();
        foreach (var pair in _hidden.ToArray()) Restore(pair.Key, pair.Value);
    }

    private delegate bool WindowCallback(nint window, nint state);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint state);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out NativeMethods.RECT rect);
    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint window, StringBuilder text, int length);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, StringBuilder text, int length);
}
