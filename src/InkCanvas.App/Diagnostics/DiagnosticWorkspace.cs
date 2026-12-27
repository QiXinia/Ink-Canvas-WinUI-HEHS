namespace InkCanvas.App.Diagnostics;

// A diagnostic output directory can be reused across runs. Keep mutable
// settings and test documents separate from saved reports and screenshots.
internal sealed class DiagnosticWorkspace : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("InkCanvas-check-");
    public string Scratch => _root.FullName;
    public string Settings => Path.Combine(_root.FullName, "settings");
    public string Documents => Path.Combine(_root.FullName, "documents");

    public void Dispose()
    {
        // Only the private directory allocated by this instance is removed.
        // A deferred preview decoder may still hold a file as WinUI exits.
        try { _root.Delete(recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
