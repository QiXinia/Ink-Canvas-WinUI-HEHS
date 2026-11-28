using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using InkCanvas.Features.Ppt;
using Microsoft.UI.Xaml;

namespace InkCanvas.App.Services;

internal static class PptPreviewWorker
{
    internal static bool TryStart(string[] args)
    {
        string Read(string key) => args.FirstOrDefault(arg => arg.StartsWith(key, StringComparison.Ordinal))?[key.Length..];
        string pipe = Read("--pptpreviewworker=");
        if (pipe is null) return false;
        string directory = Read("--pptpreviewdirectory=");
        if (pipe.StartsWith("inkcanvas-ppt-", StringComparison.Ordinal)
            && Guid.TryParseExact(pipe["inkcanvas-ppt-".Length..], "N", out _)
            && int.TryParse(Read("--pptpreviewparent="), out int parent) && parent > 0
            && IsPreviewDirectory(directory))
            _ = Run(pipe, parent, directory);
        else Application.Current.Exit();
        return true;
    }

    private static bool IsPreviewDirectory(string directory)
    {
        if (string.IsNullOrEmpty(directory)) return false;
        try
        {
            var path = new DirectoryInfo(Path.GetFullPath(directory));
            return path.Name.StartsWith("inkcanvas-ppt-preview-", StringComparison.Ordinal)
                && string.Equals(path.Parent?.FullName, Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase)
                && path.Exists && (path.Attributes & FileAttributes.ReparsePoint) == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    private static async Task Run(string pipeName, int parentId, string directory)
    {
        _ = Task.Run(async () =>
        {
            try { using var parent = Process.GetProcessById(parentId); await parent.WaitForExitAsync(); }
            catch (ArgumentException) { }
            Environment.Exit(0);
        });
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(5000);
            using var reader = new StreamReader(pipe, leaveOpen: true);
            using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
            using var interop = new PptInteropService();
            while (true)
            {
                using var idle = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                string line;
                try { line = await reader.ReadLineAsync(idle.Token); }
                catch (OperationCanceledException) { break; }
                if (line is null) break;
                PptPreviewResponse response;
                string path = Path.Combine(directory, "slide.png");
                try
                {
                    var request = JsonSerializer.Deserialize<PptPreviewRequest>(line) ?? throw new InvalidDataException();
                    interop.ProgIds = new[] { request.Presentation.ApplicationProgId };
                    if (!interop.TryAttach()) throw new InvalidOperationException("尚未连接到当前课件。");
                    var slide = interop.GetPreviewSlide(request.Presentation, request.Index);
                    bool saved = request.Presentation.IsSavedForPreview && interop.GetPreviewPresentation(request.Presentation).IsSavedForPreview;
                    if (!interop.ExportSlidePreview(request.Presentation, slide.SlideId, path))
                        throw new InvalidOperationException("此页暂时无法生成预览。");
                    saved = saved && interop.GetPreviewPresentation(request.Presentation).IsSavedForPreview;
                    byte[] image = await File.ReadAllBytesAsync(path);
                    response = new(new(slide, image) { IsSavedRevision = saved });
                }
                catch (Exception ex) { response = new(null, ex.GetBaseException().Message); }
                finally
                {
                    try { if (File.Exists(path)) File.Delete(path); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                await writer.WriteLineAsync(JsonSerializer.Serialize(response));
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException) { }
        finally { Application.Current.Exit(); }
    }
}
