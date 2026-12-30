using System.Globalization;
using InkCanvas.App.Diagnostics;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Settings;
using InkCanvas.Features.Board;
using InkCanvas.Features.Persistence;
using InkCanvas.Features.Ppt;
using InkCanvas.Features.Tools;
using InkCanvas.Ink;
using InkCanvas.Extensibility;
using InkCanvas.Extensions;
using InkCanvas.Host.Contracts;
using InkCanvas.Features.Update;
using Microsoft.UI.Xaml;
using InkCanvas.Controls.Controls;

namespace InkCanvas.App.Services;

/// <summary>
/// Composition root. Owns the long-lived services and is the only place that translates
/// persisted settings into live behaviour.
/// </summary>
public sealed class AppServices : IDisposable
{
    private readonly Func<IPolygonExtension> _getPolygonExtension;
    private readonly Func<IInlineShapeProvider> _getInlineShapeProvider;

    public AppServices(string settingsDirectory = null) : this(settingsDirectory, extensionUpdate: null) { }

    internal AppServices(string settingsDirectory, UpdateService extensionUpdate)
    {
        Store = new SettingsStore(settingsDirectory);
        Modules = new ModuleRuntime(Store.Directory);
        _getPolygonExtension = Modules.GetExport<IPolygonExtension>;
        _getInlineShapeProvider = Modules.GetExport<IInlineShapeProvider>;
        Settings = Store.Load();
        Settings.Storage ??= new();
        Settings.Archive ??= new();
        // 语言：Windows 内置 en-US，其余语言以 LanguagePacks/<id> 数据包随程序分发。
        // 启动时按 Settings.Appearance.Language / 系统语言解析；请求的语言没有可用包时回退 en-US。
        var supportedLocales = BuiltinLocales.All
            .Where(locale => locale.Windows || locale.PackId is not null)
            .Select(locale => locale.Tag)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        AvailableLanguages = BuiltinLocales.All;
        LanguagePacks = new LanguagePackStore(
            Path.Combine(AppContext.BaseDirectory, "LanguagePacks"),
            Path.Combine(Store.Directory, "LanguagePacks"),
            supportedLocales,
            BuiltinStrings.EnUs);
        var discoveredPacks = LanguagePacks.Discover();
        if (DiagnosticLocalization.ForcedService is { } forcedLocalization)
        {
            // Diagnostics pin Loc to the bundled zh-Hans pack before AppServices runs (see
            // DiagnosticLocalization). Honor that pin instead of resolving the saved/system
            // locale over it. Pack discovery above still runs so LanguagePacks reflects the
            // shipped set; --languagecheck is excluded from pinning, so its path is unchanged.
            Localization = forcedLocalization;
            Loc.Initialize(Localization);
        }
        else
        {
            string systemLanguage = CultureInfo.CurrentUICulture.Name;
            if (string.IsNullOrWhiteSpace(systemLanguage))
            {
                try { systemLanguage = Windows.Globalization.ApplicationLanguages.Languages.FirstOrDefault() ?? string.Empty; }
                catch { systemLanguage = string.Empty; }
            }
            string languageTag = LocaleResolver.Resolve(
                Settings.Appearance.Language,
                AvailableLanguages.Select(locale => locale.Tag).ToArray(),
                systemLanguage);
            var languagePack = discoveredPacks.FirstOrDefault(pack =>
                string.Equals(pack.Locale, languageTag, StringComparison.OrdinalIgnoreCase));
            if (!string.Equals(languageTag, "en-US", StringComparison.OrdinalIgnoreCase) && languagePack is null)
            {
                languageTag = "en-US";
                if (!string.Equals(Settings.Appearance.Language, "en-US", StringComparison.OrdinalIgnoreCase))
                {
                    Settings.Appearance.Language = "en-US";
                    Store.Save(Settings);
                }
            }
            // Effective table: en-US baseline overlaid per key by the active pack (design §4.3).
            // A pack that passes discovery can still fail to load (corrupt or deleted strings.json);
            // startup must never throw for bad translation data, so degrade to en-US instead.
            var languageStrings = new Dictionary<string, string>(BuiltinStrings.EnUs, StringComparer.Ordinal);
            if (languagePack is not null)
            {
                try
                {
                    foreach (var pair in LanguagePacks.LoadStrings(languagePack))
                    {
                        languageStrings[pair.Key] = pair.Value;
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                    or System.Text.Json.JsonException or InvalidDataException)
                {
                    Core.Diagnostics.FileLog.WriteLogToFile(
                        $"语言包 {languagePack.Locale} 加载失败，回退 en-US：{exception.Message}", Core.Diagnostics.LogType.Error);
                    languageStrings = new Dictionary<string, string>(BuiltinStrings.EnUs, StringComparer.Ordinal);
                    languageTag = "en-US";
                    if (!string.Equals(Settings.Appearance.Language, "en-US", StringComparison.OrdinalIgnoreCase))
                    {
                        Settings.Appearance.Language = "en-US";
                        Store.Save(Settings);
                    }
                }
            }
            bool rightToLeft = BuiltinLocales.All.FirstOrDefault(locale =>
                string.Equals(locale.Tag, languageTag, StringComparison.OrdinalIgnoreCase))?.Rtl == true;
            Localization = new LocalizationService(languageTag, languageStrings, rightToLeft);
            Loc.Initialize(Localization);
        }
        ScreenTrackingStatus = Loc.T("app.screenTracking.disabled");
        // 图标风格（Fluent Filled/Regular，与鸿蒙端同一 MIT 字体集）注入字体族解析。
        Controls.Controls.IconFontStyle.BindStyleSource(() => Settings.Appearance.IsIconRegularStyle);
        UpdateCache = new UpdateCache(settingsDirectory is null ? null : Path.Combine(settingsDirectory, "UpdateCache"));
        ExtensionInstalls = new ExtensionInstallStore(Store.Directory);
        ExtensionInstalls.ApplyPending(UpdateService.CurrentApplicationVersion);
        ExtensionStore = new ExtensionPreferencesStore(Store.Directory);
        ExtensionPreferences = ExtensionStore.Load();
        Plugins = new PluginManager(Path.Combine(AppContext.BaseDirectory, "PluginHost", "InkCanvas.PluginHost.exe"), Path.Combine(Store.Directory, "PluginData"));
        Plugins.DiscoverManaged(Path.Combine(AppContext.BaseDirectory, "Plugins"), Path.Combine(Store.Directory, "Plugins"));
        ExtensionUpdates = new ExtensionUpdateCoordinator(this, extensionUpdate);
        Board = new BoardService();
        Archives = new BoardArchiveService(Board, () => Settings.Archive, Store.Directory);
        ScreenImages = new BoardService(OverlayInk);
        ScreenArchives = new ScreenArchiveService(ScreenImages, () => Settings.Archive, Store.Directory);
        _cloudSync = new CloudSyncHost(this);
        OverlayInk.GetSelectableElements = ScreenImages.GetSelectionElements;
        ScreenImages.ImagePlacementChanged += OnScreenImagePlacementChanged;
        // 1:1 SetBoardTheme：白板模式决定画板明暗。未验证。
        Board.Background = Core.Theming.ThemeResolver.GetBoardTheme(Settings.Canvas.UsingWhiteboard)
            == Core.Theming.AppTheme.Light ? BoardBackground.White : BoardBackground.Black;
        Ppt = new PptInteropService();
        AutoSave = new AutoSaveService(Settings.Automation);
        Lottery = new LotteryService();
        LotteryMemory = new LotteryMemoryStore(Lottery, Store.Directory);
        BoardResume = new BoardResumeService(Board, Store.Directory, () => Settings.Resume.Whiteboard);
        ApplySettings();
    }

    public SettingsStore Store { get; }

    /// <summary>Bundled and user language packs, resolved before any UI service starts.</summary>
    public LanguagePackStore LanguagePacks { get; }

    /// <summary>The locale table bound to <see cref="Loc"/> for this process.</summary>
    public LocalizationService Localization { get; }

    /// <summary>Locales the Windows app can show, in manifest order.</summary>
    public IReadOnlyList<BuiltinLocale> AvailableLanguages { get; }

    public BoardResumeService BoardResume { get; }
    public UpdateCache UpdateCache { get; }
    public ExtensionInstallStore ExtensionInstalls { get; }
    public ExtensionUpdateCoordinator ExtensionUpdates { get; }

    public AppSettings Settings { get; private set; }
    public ModuleRuntime Modules { get; }
    public ModuleSettingsRegistry ModuleSettings { get; } = new();
    public AssistantToolRegistry AssistantTools { get; } = new();
    private readonly CloudSyncHost _cloudSync;
    public PluginManager Plugins { get; }
    internal IReadOnlyList<BoardFileType> BoardFileTypes
    {
        get
        {
            var types = new List<BoardFileType> { BoardFileType.Native };
            foreach (var format in BoardFormatExtensions())
                types.Add(new(format.Label, format.Extension, format.CompanionSuffix));
            if (Modules.HasExport<IPdfFileService>()) types.Add(BoardFileType.Pdf);
            return types;
        }
    }

    internal IReadOnlyList<BoardFileType> OpenFileTypes
    {
        get
        {
            var types = BoardFileTypes.ToList();
            if (!Modules.HasExport<IPdfFileService>() && Modules.HasExport<IPdfWorkspaceService>())
                types.Add(BoardFileType.Pdf with { CanPreview = false });
            // Only an explicit open should hand a selected file to an external importer.
            foreach (string extension in Plugins.GetImportExtensions(includeStarting: true))
                if (!types.Any(type => type.Extension.Equals(extension, StringComparison.OrdinalIgnoreCase)))
                    types.Add(new(extension[1..].ToUpperInvariant(), extension) { CanPreview = false });
            return types;
        }
    }

    internal IEnumerable<string> InkOpenExtensions() => OpenFileTypes.Select(type => type.Extension);

    internal string FindStartupBoardArgument(IEnumerable<string> arguments)
    {
        var types = OpenFileTypes;
        return arguments.FirstOrDefault(path => !path.StartsWith("--", StringComparison.Ordinal)
            && !BoardFileType.Pdf.Matches(path) && types.Any(type => type.Matches(path)));
    }

    internal Task<string> PickInkSavePathAsync(Window owner, string name) => Modules.GetExport<IBoardLibraryService>() is { } library
        ? library.PickSaveAsync(name) : ImageFilePicker.SaveArchiveAsync(WindowChrome.GetWorkArea(owner),
            ArchivePolicy.ResolveDirectory(Settings.Archive.DefaultDirectory), name, BoardFileTypes);

    internal async Task SaveInkAsync(BoardService target, string path, bool entireBoard)
    {
        if (BoardFileType.Native.Matches(path))
        {
            await Archives.SaveManualAsync(target, path, entireBoard);
            return;
        }
        if (BoardFileType.Pdf.Matches(path))
        {
            var pdf = Modules.GetExport<IPdfFileService>() ?? throw new InvalidOperationException(Loc.T("app.pdf.exportPluginRequired"));
            await pdf.ExportAsync(target, path, entireBoard);
            return;
        }
        var format = BoardFormatFor(path) ?? throw new InvalidOperationException(Loc.T("app.format.pluginRequired"));
        var indices = entireBoard ? Enumerable.Range(0, target.PageCount) : new[] { target.CurrentIndex };
        var pages = indices.Select(index => BoardFormatPage.Capture(target.GetPageInfo(index))).ToArray();
        await format.WriteAsync(path, pages);
    }

    internal async Task<Action> PrepareInkOpenAsync(string path, BoardService target, bool entireBoard = false)
    {
        if (BoardFormatFor(path) is { } format)
        {
            var pages = await format.ReadAsync(path);
            return target.PrepareInterchangeBoard(pages.Select(page => page.ToBoardPage()).ToArray(), entireBoard);
        }
        if (BoardFileType.Native.Matches(path))
        {
            return await target.PrepareOpenAsync(path, entireBoard);
        }

        string directory = Directory.CreateTempSubdirectory("InkCanvas-import-").FullName;
        string output = Path.Combine(directory, "page.icink");
        try
        {
            var import = await Plugins.ConvertAuthorizedFileAsync(Path.GetFullPath(path), output);
            if (new FileInfo(output).Length > 192L * 1024 * 1024)
                throw new InvalidDataException(Loc.T("app.plugin.boardTooLarge"));
            var apply = await target.PrepareImportedPageAsync(output, entireBoard);
            // The worker may have been disabled during parsing or the replace-board prompt.
            return () =>
            {
                if (!import.TryApply(apply))
                    throw new OperationCanceledException(Loc.T("app.format.pluginRequired"));
            };
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    internal Task<(int PageCount, byte[] Png)> PreviewInkAsync(string path, int index, CancellationToken token)
    {
        if (BoardFileType.Native.Matches(path))
            return BoardService.ReadPagePreviewAsync(path, index, token);
        if (BoardFileType.Pdf.Matches(path) && Modules.GetExport<IPdfFileService>() is { } pdf)
            return pdf.PreviewAsync(path, index, token);
        var format = BoardFormatFor(path) ?? throw new InvalidOperationException(Loc.T("app.format.pluginRequired"));
        return Task.Run(async () =>
        {
            var pages = await format.ReadAsync(path, token).ConfigureAwait(false);
            if ((uint)index >= (uint)pages.Count) throw new ArgumentOutOfRangeException(nameof(index), Loc.T("app.board.pageMissing"));
            var preview = new BoardService();
            try
            {
                preview.PrepareInterchangeBoard(new[] { pages[index].ToBoardPage() }, entireBoard: false)();
                return (pages.Count, await BoardPreview.RenderAsync(preview, token: token).ConfigureAwait(false));
            }
            finally { foreach (var page in preview.Pages) page.Dispose(); }
        }, token);
    }

    private IReadOnlyList<IBoardFormatExtension> BoardFormatExtensions()
    {
        if (Modules.GetExport<IBoardFormatCatalog>() is { Formats: { Count: > 0 } formats }) return formats;
        return Modules.GetExport<IBoardFormatExtension>() is { } single ? [single] : Array.Empty<IBoardFormatExtension>();
    }

    private IBoardFormatExtension BoardFormatFor(string path) => BoardFormatExtensions()
        .FirstOrDefault(format => Path.GetExtension(path).Equals(format.Extension, StringComparison.OrdinalIgnoreCase));

    public ExtensionPreferencesStore ExtensionStore { get; }
    public ExtensionPreferences ExtensionPreferences { get; }
    private bool _modulesStarted;
    public void StartModules(IScreenTrackingHost host, IDocumentWorkspaceHost documents = null, ICanvasToolsHost canvasTools = null, IAiAssistantHost assistant = null, IBoardLibraryHost library = null, IAiDocumentHost documentAi = null, IStylusInputHost stylus = null)
    {
        if (_modulesStarted) return; _modulesStarted = true;
        Modules.AddService<IModuleSettingsRegistry>(ModuleSettings);
        Modules.AddService<IAssistantToolRegistry>(AssistantTools);
        Modules.AddService<IMcpHost>(new McpHost(Path.Combine(Store.Directory, "PluginData", "inkcanvas.mcp")));
        Modules.AddService<ICloudSyncHost>(_cloudSync);
        Modules.AddService(host);
        if (documents is not null) Modules.AddService(documents);
        if (canvasTools is not null) Modules.AddService(canvasTools);
        if (canvasTools is IInteractionHintsHost hints) Modules.AddService(hints);
        if (canvasTools is not null) Modules.AddService<IToolProfilesHost>(new ToolProfilesHost(this));
        if (assistant is not null) Modules.AddService(assistant);
        if (documentAi is not null) Modules.AddService(documentAi);
        if (library is not null) Modules.AddService(library);
        if (stylus is not null) Modules.AddService(stylus);
        if (stylus is not null) Modules.RegisterPackage("inkcanvas.stylus", Loc.T("app.module.stylus"), ExtensionInstalls.ModuleManifest(AppContext.BaseDirectory, "inkcanvas.stylus"));
        if (library is not null) Modules.RegisterPackage("inkcanvas.library", Loc.T("app.module.library"), ExtensionInstalls.ModuleManifest(AppContext.BaseDirectory, "inkcanvas.library"));
        Modules.RegisterPackage("inkcanvas.screen-tracking", Loc.T("app.module.screenTracking"), ExtensionInstalls.ModuleManifest(AppContext.BaseDirectory, "inkcanvas.screen-tracking"));
        if (documents is not null) Modules.RegisterPackage("inkcanvas.pdf", Loc.T("app.module.pdf"), ExtensionInstalls.ModuleManifest(AppContext.BaseDirectory, "inkcanvas.pdf"));
        if (documents is not null) Modules.RegisterPackage("inkcanvas.infinite-board", Loc.T("app.module.infiniteBoard"), ExtensionInstalls.ModuleManifest(AppContext.BaseDirectory, "inkcanvas.infinite-board"));
        if (documents is not null && canvasTools is not null) Modules.RegisterPackage("inkcanvas.visualizer", Loc.T("app.module.visualizer"),
            ExtensionInstalls.ModuleManifest(AppContext.BaseDirectory, "inkcanvas.visualizer"));
        if (canvasTools is not null) Modules.RegisterPackage("inkcanvas.analytic-geometry", Loc.T("app.module.geometry"), ExtensionInstalls.ModuleManifest(AppContext.BaseDirectory, "inkcanvas.analytic-geometry"));
        if (canvasTools is not null) Modules.RegisterPackage("inkcanvas.ink-layers", Loc.T("app.module.inkLayers"), ExtensionInstalls.ModuleManifest(AppContext.BaseDirectory, "inkcanvas.ink-layers"));
        if (canvasTools is not null) Modules.RegisterPackage("inkcanvas.floating-window-interceptor", Loc.T("app.module.windowInterceptor"),
            ExtensionInstalls.ModuleManifest(AppContext.BaseDirectory, "inkcanvas.floating-window-interceptor"));
        if (canvasTools is not null) Modules.RegisterPackage("inkcanvas.tool-profiles", Loc.T("app.module.toolProfiles"),
            ExtensionInstalls.ModuleManifest(AppContext.BaseDirectory, "inkcanvas.tool-profiles"));
        if (canvasTools is IInteractionHintsHost) Modules.RegisterPackage("inkcanvas.interaction-hints", Loc.T("app.module.interactionHints"),
            ExtensionInstalls.ModuleManifest(AppContext.BaseDirectory, "inkcanvas.interaction-hints"));
        if (canvasTools is not null) Modules.RegisterPackage("inkcanvas.render-hud", Loc.T("app.module.renderHud"),
            ExtensionInstalls.ModuleManifest(AppContext.BaseDirectory, "inkcanvas.render-hud"));
        Modules.RegisterPackage("inkcanvas.format-compatibility", Loc.T("app.module.formatCompatibility"),
            ExtensionInstalls.ModuleManifest(AppContext.BaseDirectory, "inkcanvas.format-compatibility"));
        Modules.RegisterPackage("inkcanvas.shape-expansion", Loc.T("app.module.shapeExpansion"), ExtensionInstalls.ModuleManifest(AppContext.BaseDirectory, "inkcanvas.shape-expansion"));
        if (assistant is not null) Modules.RegisterPackage("inkcanvas.ai-assistant", Loc.T("app.module.aiAssistant"), ExtensionInstalls.ModuleManifest(AppContext.BaseDirectory, "inkcanvas.ai-assistant"));
        Modules.RegisterPackage("inkcanvas.cloud-sync", Loc.T("app.module.cloudSync"), ExtensionInstalls.ModuleManifest(AppContext.BaseDirectory, "inkcanvas.cloud-sync"));
        Modules.RegisterPackage("inkcanvas.mcp", Loc.T("app.module.mcp"), ExtensionInstalls.ModuleManifest(AppContext.BaseDirectory, "inkcanvas.mcp"));
        if (documents is not null && canvasTools is not null)
            Modules.DiscoverPackages(ExtensionInstalls, AppContext.BaseDirectory);
        Modules.Start(ExtensionPreferences.DisabledModules);
        if (Settings.Canvas.ShapeKind is { } savedShape)
            foreach (var controller in AllControllers())
                if (controller.ShapeKind != savedShape && Enum.IsDefined(savedShape) && controller.CanDrawShape(savedShape))
                    controller.ShapeKind = savedShape;
        Modules.Changed += UpdateModuleStatus;
        UpdateModuleStatus();
    }
    private void UpdateModuleStatus()
    {
        var status = Modules.Status.FirstOrDefault(module => module.Id == "inkcanvas.screen-tracking");
        if (status is not null && status.State != ExtensionState.Running)
            ScreenTrackingStatus = Loc.T("app.screenTracking.notRunning", status.State.ToString(), status.Error);
    }

    /// <summary>Ink on the transparent screen overlay.</summary>
    public InkController OverlayInk { get; } = new();

    public BoardService Board { get; }
    public BoardService ScreenImages { get; }

    private void OnScreenImagePlacementChanged(BoardImageAsset image) => OverlayInk.NotifyElementsChanged();

    public PptInteropService Ppt { get; }

    public AutoSaveService AutoSave { get; }
    public BoardArchiveService Archives { get; }
    public ScreenArchiveService ScreenArchives { get; }

    public LotteryService Lottery { get; }
    public LotteryMemoryStore LotteryMemory { get; }
    public string ScreenTrackingStatus { get; internal set; }
    public event Action SettingsApplied;
    public event Action ScreenTrackingResetRequested;
    public void ResetScreenTrackingAnchor() => ScreenTrackingResetRequested?.Invoke();

    /// <summary>Push the current settings into every controller.</summary>
    public void ApplySettings()
    {
        Settings.Canvas.InkWash = Settings.Canvas.InkWash.Normalize();
        Settings.Canvas.InkWashWidth = double.IsFinite(Settings.Canvas.InkWashWidth) ? Math.Clamp(Settings.Canvas.InkWashWidth, 1, 120) : 30;
        Settings.Storage ??= new();
        Settings.Archive ??= new();
        Settings.Resume ??= new();
        Settings.Resume.Whiteboard = ResumeStore.Normalize(Settings.Resume.Whiteboard);
        Settings.Resume.Pdf = ResumeStore.Normalize(Settings.Resume.Pdf);
        Settings.Archive.AutoSaveMinutes = Math.Clamp(Settings.Archive.AutoSaveMinutes, 1, 120);
        Settings.Archive.AutomaticCopiesToKeep = Math.Clamp(Settings.Archive.AutomaticCopiesToKeep, 1, 200);
        Settings.Archive.ScreenCapture.IntervalMinutes = Math.Clamp(Settings.Archive.ScreenCapture.IntervalMinutes, 1, 120);
        Settings.Archive.ScreenCapture.CopiesToKeep = Math.Clamp(Settings.Archive.ScreenCapture.CopiesToKeep, 1, 200);
        Archives.Configure();
        ScreenArchives.Configure();
        AutoSave.Settings = Settings.Automation;
        Settings.Storage.UpdateCacheDays = Math.Clamp(Settings.Storage.UpdateCacheDays, 1, 30);
        Settings.Experimental ??= new ExperimentalSettings();
        foreach (var controller in AllControllers())
        {
            ConfigureController(controller);
        }

        Ppt.AllowWps = Settings.PowerPoint.IsSupportWPS;
        Lottery.PeopleCount = Settings.Rand.PeopleCount;
        Lottery.CooldownHalfLifeDays = Settings.Rand.CooldownHalfLifeDays;
        Lottery.CooldownPenaltyStrength = Settings.Rand.CooldownPenaltyStrength;
        Lottery.SamplingMode = Settings.Rand.SamplingMode;
        Core.Diagnostics.FileLog.Enabled = Settings.Advanced.IsLogEnabled;
        SettingsApplied?.Invoke();
    }

    public void ConfigureController(InkController controller)
    {
        controller.GetPolygonExtension = _getPolygonExtension;
        controller.GetInlineShapeProvider = _getInlineShapeProvider;
        controller.SelectionMode = Enum.IsDefined(Settings.Canvas.SelectionMode) ? Settings.Canvas.SelectionMode : Core.Selection.InkSelectionMode.Rectangle;
        controller.RequireFullRegionSelection = Settings.Canvas.RequireFullRegionSelection;
        var taper = OriginalMenuCatalog.ToTaperKind(Settings.Canvas.InkStyle);
        controller.ConfigurePenWidths((float)Math.Clamp(Settings.Canvas.InkWidth, .5, 60),
            (float)Math.Clamp(Settings.Canvas.HighlighterWidth ?? Settings.Canvas.InkWidth, .5, 60));
        controller.ConfigurePenColors(Settings.Canvas.PenColor is uint pen ? InkColor.FromPackedArgb(pen) : DefaultPenColor(Settings.Appearance.Theme),
            Settings.Canvas.HighlighterColor is uint highlighter ? InkColor.FromPackedArgb(highlighter) : null);
        controller.PolygonVertexCount = Settings.Canvas.PolygonVertexCount ?? 5;
        if (Settings.Canvas.ShapeKind is { } shape && Enum.IsDefined(shape))
        {
            if (!controller.CanDrawShape(shape)) shape = Core.Shapes.ShapeKind.Line;
            if (controller.ShapeKind != shape) controller.ShapeKind = shape;
        }
        controller.CurrentAttributes.TaperKind = taper;
        controller.CurrentAttributes.PathMode = Enum.IsDefined(Settings.Canvas.StrokePathMode) ? Settings.Canvas.StrokePathMode : StrokePathMode.Simple;
        controller.CurrentAttributes.PressureCurve = Enum.IsDefined(Settings.Canvas.PressureCurve) ? Settings.Canvas.PressureCurve : PressureCurve.Linear;
        controller.CurrentAttributes.PressureCalibration = Settings.Canvas.GetPressureCalibration();
        controller.SmartScriptMode = Enum.IsDefined(Settings.Canvas.SmartScript) ? Settings.Canvas.SmartScript : SmartScriptMode.Off;
        controller.SmartScriptStyle = Enum.IsDefined(Settings.Canvas.SmartScriptStyle) ? Settings.Canvas.SmartScriptStyle : SmartScriptStyle.Natural;
        controller.SmartScriptCharacterSpacing = (float)(Settings.Canvas.SmartScriptCharacterSpacing is double cs && double.IsFinite(cs) ? Math.Clamp(cs, 0.6, 1.8) : 1.0);
        controller.SmartScriptLineSpacing = (float)(Settings.Canvas.SmartScriptLineSpacing is double ls && double.IsFinite(ls) ? Math.Clamp(ls, 0.8, 2.0) : 1.0);
        controller.SmartScriptStraightenStrokes = Settings.Canvas.SmartScriptStraightenStrokes ?? true;
        controller.SmartScriptAlignLines = Settings.Canvas.SmartScriptAlignLines ?? true;
        controller.InkWashWidth = (float)(double.IsFinite(Settings.Canvas.InkWashWidth) ? Math.Clamp(Settings.Canvas.InkWashWidth, 1, 120) : 30);
        controller.CurrentAttributes.InkWash = Settings.Canvas.InkWash.Normalize();
        controller.CurrentAttributes.Nib = Enum.IsDefined(Settings.Canvas.PenNib) ? Settings.Canvas.PenNib : PenNib.Round;
        controller.CurrentAttributes.HighlighterAlpha = (byte)Math.Clamp(Settings.Canvas.InkAlpha, 0, 255);
        controller.ShowPenCursor = Settings.Canvas.IsShowCursor;
        controller.EraserRadius = OriginalMenuCatalog.ToEraserRadius(Settings.Canvas);
        controller.PredictionMode = Enum.IsDefined(Settings.Canvas.InkPrediction) ? Settings.Canvas.InkPrediction : InkPredictionMode.Off;
        controller.SpeedEraserEnabled = Settings.Canvas.SpeedEraser;
        controller.RepairLiftHook = Settings.Canvas.RepairLiftHook;
        controller.ReconnectTouchEnabled = Settings.Gesture.ReconnectTouch;
        controller.ApplyEraserModeSetting(Settings.Canvas.EraserType);
        controller.RecognizeShapes = Settings.InkToShape.IsInkToShapeEnabled;
        controller.RecognitionOptions = Settings.InkToShape;
        controller.UseHardwarePressure = Settings.Canvas.UseHardwarePressure;
        controller.UsePenTilt = Settings.Canvas.UsePenTilt;
        controller.Palm.PenHasPriority = Settings.Gesture.PenHasPriority;
        controller.PalmErases = Settings.Gesture.PalmErases;
        controller.PalmMode = Settings.Gesture.PalmTouchMode is { } palm && Enum.IsDefined(palm) ? palm : null;
        controller.MultiTouchEnabled = Settings.Gesture.IsEnableMultiTouchMode;
        controller.PanZoomEnabled = Settings.Gesture.IsEnableTwoFingerGesture;
        controller.ConfigureGestures(
            Settings.Gesture.IsEnableTwoFingerZoom,
            Settings.Gesture.IsEnableTwoFingerTranslate,
            Settings.Gesture.IsEnableTwoFingerRotation);
        if (BoardModeActive && Board.Pages.Contains(controller) && Settings.Gesture.AutoSwitchTwoFingerGesture)
        {
            controller.MultiTouchEnabled = false;
            controller.ConfigureGestures(Settings.Gesture.IsEnableTwoFingerZoom, true, Settings.Gesture.IsEnableTwoFingerRotation);
        }
        controller.TouchGesturesEnabled = !ReferenceEquals(controller, OverlayInk) || !PresentationActive
            || Settings.PowerPoint.IsEnableTwoFingerGestureInPresentationMode;
        if (!controller.TouchGesturesEnabled)
            controller.ConfigureGestures(false, false, false);
        controller.Palm.PalmContactThreshold = Math.Max(8, Settings.Advanced.FingerModeBoundsWidth);
        controller.GesturesTargetSelection = Settings.Gesture.IsEnableTwoFingerRotationOnSelection;

        // 1:1 特殊屏移植接线（QuadIR / TouchMultiplier / 笔尖-手指分档）。未验证。
        controller.Palm.Advanced = Settings.Advanced;
        controller.Palm.FilterContactNoise = Settings.Advanced.IsSpecialScreen || Settings.Advanced.IsQuadIR;
        controller.Palm.NibMode = Settings.Startup.IsEnableNibMode;
        controller.TransformCenterOption = Settings.Gesture.MatrixTransformCenterPoint;
    }

    internal static InkColor DefaultPenColor(int theme)
    {
        bool dark = theme switch
        {
            1 => false,
            2 => true,
            _ => SystemThemeIsDark(),
        };
        return dark ? InkColor.White : InkColor.Red;
    }

    private static bool SystemThemeIsDark()
    {
        try
        {
            var background = new Windows.UI.ViewManagement.UISettings().GetColorValue(Windows.UI.ViewManagement.UIColorType.Background);
            return (background.R * 299 + background.G * 587 + background.B * 114) / 1000 < 128;
        }
        catch { return Application.Current?.RequestedTheme == Microsoft.UI.Xaml.ApplicationTheme.Dark; }
    }

    public IEnumerable<InkController> AllControllers()
    {
        yield return OverlayInk;
        foreach (var page in Board.DocumentPages) yield return page;
    }

    public void SaveSettings() { Store.Save(Settings); _cloudSync?.NotifyPreferencesSaved(); }

    private sealed class ToolProfilesHost(AppServices services) : IToolProfilesHost
    {
        public ToolProfile Capture()
        {
            var settings = services.Settings.Clone();
            return new(settings.Canvas, settings.Gesture, settings.InkToShape);
        }

        public bool Apply(ToolProfile profile)
        {
            if (services.AllControllers().Any(controller => controller.HasActiveInteraction)) return false;
            var settings = services.Settings;
            var next = new AppSettings { Canvas = profile.Canvas, Gesture = profile.Gesture, InkToShape = profile.Recognition }.Clone();
            var previous = new ToolProfile(settings.Canvas, settings.Gesture, settings.InkToShape);
            try
            {
                Set(new(next.Canvas, next.Gesture, next.InkToShape));
                services.SaveSettings();
                return true;
            }
            catch
            {
                Set(previous);
                throw;
            }

            void Set(ToolProfile tools)
            {
                bool changeBackground = settings.Canvas.UsingWhiteboard != tools.Canvas.UsingWhiteboard;
                settings.Canvas = tools.Canvas; settings.Gesture = tools.Gesture; settings.InkToShape = tools.Recognition;
                services.ApplySettings();
                if (changeBackground)
                    services.Board.SetBackground(settings.Canvas.UsingWhiteboard ? BoardBackground.White : BoardBackground.Black);
            }
        }
    }

    public void RememberToolOptions(InkController controller)
    {
        if (controller.Tool == InkTool.Highlighter) Settings.Canvas.HighlighterColor = controller.CurrentAttributes.Color.PackedArgb;
        else if (controller.Tool == InkTool.Pen) Settings.Canvas.PenColor = controller.CurrentAttributes.Color.PackedArgb;
        if (controller.Tool == InkTool.Shape)
        {
            Settings.Canvas.ShapeKind = controller.ShapeKind;
            if (controller.ShapeKind == Core.Shapes.ShapeKind.Polygon) Settings.Canvas.PolygonVertexCount = controller.PolygonVertexCount;
        }
        ApplySettings();
        SaveSettings();
    }
    public bool BoardModeActive { get; set; }
    public bool PresentationActive { get; set; }

    /// <summary>Re-read settings from disk (used after the settings window edits them).</summary>
    public void Reload()
    {
        Settings = Store.Load();
        ApplySettings();
    }

    public void Dispose()
    {
        BoardResume.Dispose();
        ExtensionUpdates.Dispose();
        Archives.Dispose();
        ScreenArchives.Dispose();
        LotteryMemory.Dispose();
        Plugins.Dispose();
        Modules.Changed -= UpdateModuleStatus;
        Modules.Dispose();
        _cloudSync.Dispose();
        ScreenImages.ImagePlacementChanged -= OnScreenImagePlacementChanged;
        OverlayInk.Dispose();
        foreach (var page in Board.DocumentPages) page.Dispose();
    }
}
