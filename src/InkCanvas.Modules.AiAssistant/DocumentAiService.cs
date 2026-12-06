using System.Text.Json;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Settings;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using InkCanvas.Modules.AiAssistant.Providers;

namespace InkCanvas.Modules.AiAssistant;

internal sealed class DocumentAiService : IAiDocumentService, IDisposable
{
    private readonly IAiAssistantHost _assistant;
    private readonly IAiDocumentHost _host;
    private readonly DocumentNamingClient _client;
    private readonly AiConnectionStore _connections;
    private readonly SemaphoreSlim _gate = new(1);
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource _automatic = new();
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly HashSet<string> _queued = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AiDocumentRequest> _requeued = new(StringComparer.OrdinalIgnoreCase);
    private event Action StatusChanged;
    private bool _disposed;
    private AiDocumentSettings Settings => _assistant.Settings.Ai.Documents ??= new();
    public string Status { get; private set; } = Loc.T("modules.ai.archive.noPreviousNaming");
    public bool SupportsSuggestions => true;

    public DocumentAiService(IAiAssistantHost assistant, IAiDocumentHost host, AiConnectionStore connections = null)
    {
        _connections = connections;
        _client = new DocumentNamingClient(connections: connections);
        _assistant = assistant; _host = host; host.DocumentSaved += OnSaved;
        _ = ResumeAsync();
    }

    private async Task ResumeAsync()
    {
        try
        {
            await Task.Delay(1000, _lifetime.Token);
            string pending = Path.Combine(_host.DataDirectory, "pending.json");
            if (!Settings.Enabled || !File.Exists(pending)) return;
            var paths = JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(pending, _lifetime.Token)) ?? Array.Empty<string>();
            foreach (string path in paths.Where(File.Exists).Take(32)) OnSaved(new(path));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { SetStatus(Loc.T("modules.ai.archive.resumeFailedPrefix") + ex.Message); }
    }

    private void OnSaved(AiDocumentRequest request)
    {
        if (_disposed || !Settings.Enabled || _queued.Count >= 32) return;
        if (!_queued.Add(request.Path)) { _requeued[request.Path] = request; return; }
        PersistQueue();
        _ = ProcessSavedAsync(request);
    }
    private async Task ProcessSavedAsync(AiDocumentRequest request)
    {
        bool completed = false;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, _automatic.Token);
        try
        {
            await Task.Delay(150, cancellation.Token);
            if (!Settings.Enabled) { completed = true; return; }
            await DescribeAsync(request, cancellation.Token); completed = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { SetStatus(Loc.T("modules.ai.archive.namingFailedPrefix") + ex.GetBaseException().Message); completed = true; }
        finally
        {
            if (completed)
            {
                _queued.Remove(request.Path); PersistQueue();
                if (_requeued.Remove(request.Path, out var next)) OnSaved(next);
            }
        }
    }
    private void PersistQueue()
    {
        try
        {
            Directory.CreateDirectory(_host.DataDirectory);
            string destination = Path.Combine(_host.DataDirectory, "pending.json");
            File.WriteAllText(destination + ".tmp", JsonSerializer.Serialize(_queued.Where(path => Path.GetExtension(path).Equals(".icink", StringComparison.OrdinalIgnoreCase))));
            File.Move(destination + ".tmp", destination, true);
        }
        catch (Exception ex) { Core.Diagnostics.FileLog.WriteLogToFile("记录 AI 存档队列 " + ex.Message); }
    }

    public async Task<AiDocumentResult> DescribeAsync(AiDocumentRequest request, CancellationToken token = default)
    {
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = operation.Token;
        await _gate.WaitAsync(token);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var settings = new AiDocumentSettings { Endpoint = Settings.Endpoint, Model = Settings.Model, AssistantProtocol = Settings.AssistantProtocol };
            if (_connections?.Active is null || !string.IsNullOrWhiteSpace(settings.Endpoint)) DocumentNamingClient.ValidateConfiguration(settings);
            var result = await Task.Run(() => ProcessFileAsync(request, settings, token), token);
            if (!request.PreviewOnly)
                try { _host.Completed(result); } catch (Exception ex) { Core.Diagnostics.FileLog.WriteLogToFile("同步 AI 文稿结果 " + ex.Message); }
            return result;
        }
        catch (OperationCanceledException) { SetStatus(Loc.T("modules.ai.archive.namingCancelled")); throw; }
        catch (Exception ex) { SetStatus(Loc.T("modules.ai.archive.namingFailedPrefix") + ex.GetBaseException().Message); throw; }
        finally { _gate.Release(); }
    }

    private async Task<AiDocumentResult> ProcessFileAsync(AiDocumentRequest request, AiDocumentSettings settings, CancellationToken token)
    {
        var stamp = new FileInfo(request.Path);
        long length = stamp.Length; DateTime written = stamp.LastWriteTimeUtc;
        string root = Path.Combine(_host.DataDirectory, "Images");
        string directory = Path.Combine(root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            SetStatus(Loc.T("modules.ai.archive.generatingPngPrefix") + stamp.Name);
            var images = request.ExportImages is not null ? request.ExportImages(directory, token) : ArchiveImageRenderer.ExportAsync(request.Path, directory, token);
            var batch = new List<AiDocumentImage>();
            var all = new List<AiDocumentImage>();
            var processed = new Queue<(string Path, long Bytes)>();
            long retainedBytes = 0;
            long batchBytes = 0;
            void RetireBatch()
            {
                foreach (var image in batch) processed.Enqueue((image.Path, new FileInfo(image.Path).Length));
                while (retainedBytes > 128L * 1024 * 1024 && processed.TryDequeue(out var entry))
                {
                    try { File.Delete(entry.Path); retainedBytes -= entry.Bytes; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }
            DocumentCaption caption = null;
            await foreach (var image in images.WithCancellation(token))
            {
                if (!Path.GetFullPath(image.Path).StartsWith(Path.GetFullPath(directory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(Loc.T("modules.ai.archive.pluginTempDir"));
                long bytes = new FileInfo(image.Path).Length;
                if (bytes <= 0 || bytes > 32L * 1024 * 1024 || image.Width is <= 0 or > 3840 || image.Height is <= 0 or > 3840)
                    throw new InvalidDataException(Loc.T("modules.ai.archive.pngTooLarge"));
                if (batch.Count >= 4 || batchBytes + bytes > 32L * 1024 * 1024 && batch.Count > 0)
                {
                    SetStatus(Loc.T("modules.ai.archive.analyzingBatch", all.Count - batch.Count + 1, all.Count));
                    caption = await _client.DescribeAsync(batch, caption?.Description, settings, token, request.EducationLevel);
                    RetireBatch();
                    batch.Clear(); batchBytes = 0;
                }
                batch.Add(image); all.Add(image); batchBytes += bytes; retainedBytes += bytes;
            }
            if (batch.Count > 0)
            {
                caption = await _client.DescribeAsync(batch, caption?.Description, settings, token, request.EducationLevel);
                RetireBatch();
            }
            if (caption is null) throw new InvalidDataException(Loc.T("modules.ai.archive.noAnalyzablePages"));
            token.ThrowIfCancellationRequested();
            string destination = request.Path;
            if (!request.PreviewOnly)
            {
                if (Path.GetExtension(request.Path).Equals(".icink", StringComparison.OrdinalIgnoreCase))
                    destination = await BoardService.DescribeArchiveAsync(request.Path, caption.Title, caption.Description, length, written, token);
                else
                {
                    stamp.Refresh();
                    if (stamp.Length != length || stamp.LastWriteTimeUtc != written) throw new IOException(Loc.T("modules.ai.archive.fileChanged"));
                    // PDF and construction editors retain open file handles. Their adapters receive the suggested name.
                    string details = request.Path + ".ai.json";
                    await File.WriteAllTextAsync(details + ".tmp", JsonSerializer.Serialize(caption), token);
                    File.Move(details + ".tmp", details, true);
                }
            }
            var result = new AiDocumentResult(request.Path, destination, caption.Title, caption.Description, all.Count, DateTimeOffset.UtcNow)
            {
                EducationLevel = request.EducationLevel,
                Subject = AcademicSubjects.IsValid(request.EducationLevel, caption.Subject) ? caption.Subject : null,
            };
            try { await File.WriteAllTextAsync(Path.Combine(directory, "analysis.json"), JsonSerializer.Serialize(new { Result = result, Images = all })); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Core.Diagnostics.FileLog.WriteLogToFile("记录 AI 图像缓存 " + ex.Message); }
            SetStatus(Loc.T("modules.ai.archive.generatedSummary", caption.Title, all.Count));
            return result;
        }
        finally { try { TrimCache(root, directory); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    private static void TrimCache(string root, string current)
    {
        long bytes = 0;
        foreach (var folder in new DirectoryInfo(root).EnumerateDirectories().OrderByDescending(folder => folder.CreationTimeUtc))
        {
            bytes += folder.EnumerateFiles().Sum(file => file.Length);
            if (bytes <= 256L * 1024 * 1024 || folder.FullName == current) continue;
            try { folder.Delete(true); } catch (IOException) { }
        }
    }
    private void SetStatus(string status)
    {
        Status = status;
        _dispatcher.TryEnqueue(() => { if (!_disposed) StatusChanged?.Invoke(); });
    }

    public FrameworkElement CreateSettingsView()
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = Loc.T("modules.ai.archive.settingsTitle"), FontSize = 20 });
        var enabled = new ToggleSwitch { Header = Loc.T("modules.ai.archive.autoNameAfterSave"), IsOn = Settings.Enabled };
        panel.Children.Add(enabled);
        panel.Children.Add(new TextBlock { Text = Loc.T("modules.ai.archive.autoNameInfo"), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = Loc.T("modules.ai.archive.endpointFallbackInfo"), TextWrapping = TextWrapping.Wrap });
        var endpoint = new TextBox { Header = Loc.T("modules.ai.archive.endpointLabel"), Text = Settings.Endpoint, PlaceholderText = "https://…/v1/chat/completions", MinHeight = 44 };
        var model = new TextBox { Header = Loc.T("modules.ai.archive.modelLabel"), Text = Settings.Model, MinHeight = 44 };
        var protocol = new ComboBox { Header = Loc.T("modules.ai.archive.protocolLabel"), ItemsSource = new[] { Loc.T("modules.ai.archive.protocolOpenAi"), Loc.T("modules.ai.archive.protocolInkCanvas") }, SelectedIndex = Settings.AssistantProtocol ? 1 : 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var key = new PasswordBox { Header = Loc.T("modules.ai.archive.apiKeyLabel"), PlaceholderText = Loc.T("modules.ai.archive.apiKeyPlaceholder"), MinHeight = 44 };
        var save = new Button { Content = Loc.T("modules.ai.archive.saveConfig"), MinHeight = 44 };
        var status = new TextBlock { Text = Status, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        enabled.Toggled += (_, _) =>
        {
            Settings.Enabled = enabled.IsOn;
            if (!enabled.IsOn)
            {
                _automatic.Cancel(); _automatic.Dispose(); _automatic = new();
                _queued.Clear(); _requeued.Clear(); PersistQueue();
            }
            _assistant.SaveSettings();
        };
        save.Click += (_, _) =>
        {
            Settings.Endpoint = endpoint.Text.Trim(); Settings.Model = model.Text.Trim(); Settings.AssistantProtocol = protocol.SelectedIndex == 1;
            try { if (!string.IsNullOrEmpty(key.Password)) { DocumentNamingClient.SaveCredential(key.Password); key.Password = ""; } _assistant.SaveSettings(); status.Text = Loc.T("modules.ai.archive.configSaved"); }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        void Update() => status.Text = Status;
        panel.Loaded += (_, _) => StatusChanged += Update;
        panel.Unloaded += (_, _) => StatusChanged -= Update;
        foreach (var control in new UIElement[] { endpoint, model, protocol, key, save, status }) panel.Children.Add(control);
        return panel;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _host.DocumentSaved -= OnSaved; _lifetime.Cancel(); PersistQueue();
    }
}
