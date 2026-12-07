using InkCanvas.Extensibility;
using InkCanvas.Controls.Lifecycle;
using InkCanvas.Core.Localization;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.Library;

public sealed class LibraryModule : IApplicationModule
{
    private LibraryService _service;
    public void Start(IModuleContext context)
    {
        _service = new LibraryService(context.GetService<IBoardLibraryHost>());
        context.RegisterCleanup(_service.Dispose);
        context.Export<IBoardLibraryService>(_service);
        context.RegisterCommand(new("open", Loc.T("modules.library.module.name"), Loc.T("modules.library.command.open.description"), "\uF6F3", CommandPlacement.Dedicated, false), () => { _service.Open(); return Task.CompletedTask; });
        _service.RegisterAssistant(context);
        context.RegisterCleanup(context.GetService<IModuleSettingsRegistry>().Register(new(
            "inkcanvas.library.settings", Loc.T("modules.library.module.name"), "\uF6F3", Loc.T("modules.library.settings.keywords"),
            builder => builder.AddView(Loc.T("modules.library.settings.defaultLevel"), _service.CreateEducationSettings))).Dispose);
    }
    public void Stop() { _service?.Dispose(); _service = null; }
}

internal sealed partial class LibraryService(IBoardLibraryHost host) : IBoardLibraryService, IDisposable
{
    private readonly LibraryStore _store = new(host);
    internal Microsoft.UI.Xaml.FrameworkElement CreateEducationSettings()
    {
        var combo = new Microsoft.UI.Xaml.Controls.ComboBox
        {
            Header = Loc.T("modules.library.settings.defaultLevel"), ItemsSource = AcademicSubjects.Levels.Select(AcademicSubjects.LevelLabel).ToArray(),
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
        };
        combo.Loaded += async (_, _) =>
        {
            await _store.LoadAsync();
            combo.SelectedIndex = LevelIndex(_store.State.EducationLevel);
        };
        combo.SelectionChanged += async (_, _) =>
        {
            if (combo.SelectedIndex < 0 || combo.SelectedIndex >= AcademicSubjects.Levels.Count) return;
            string level = AcademicSubjects.Levels[combo.SelectedIndex];
            if (level == _store.State.EducationLevel) return;
            _store.State.EducationLevel = level;
            await _store.SaveAsync();
        };
        return combo;
    }
    private static int LevelIndex(string level)
    {
        for (int index = 0; index < AcademicSubjects.Levels.Count; index++)
            if (AcademicSubjects.Levels[index] == level) return index;
        return 0;
    }
    public void Relocate(string previous, string path) => _ = RelocateAsync(previous, path);
    private async Task RelocateAsync(string previous, string path)
    {
        try
        {
            if (!previous.Equals(path, StringComparison.OrdinalIgnoreCase) && File.Exists(previous)) return;
            await _store.LoadAsync(); _store.RelocatePaths(previous, path); await _store.SaveAsync();
            _window?.Relocate(previous, path);
        }
        catch (Exception ex) { Core.Diagnostics.FileLog.WriteLogToFile("更新文稿库名称 " + ex.Message); }
    }
    private LibraryWindow _window;
    private bool _disposed;
    public void Open() => Show(LibraryMode.Browse);
    private LibraryWindow Show(LibraryMode mode, string name = null, IReadOnlyList<string> extensions = null)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(LibraryService));
        if (_window is not null)
        {
            if (_window.Mode == mode)
            {
                WindowActivation.Show(_window);
                return _window;
            }
            _window.Close();
        }
        var window = new LibraryWindow(host, mode, name, extensions, _store);
        _window = window;
        window.Closed += (_, _) => { if (ReferenceEquals(_window, window)) _window = null; };
        WindowActivation.Show(window);
        return window;
    }
    public Task<string> PickOpenAsync(IReadOnlyList<string> extensions) => Show(LibraryMode.Open, extensions: extensions).Result;
    public Task<string> PickSaveAsync(string suggestedName) => Show(LibraryMode.Save, suggestedName).Result;
    public void Dispose() { _disposed = true; _window?.Close(); _window = null; }
}
