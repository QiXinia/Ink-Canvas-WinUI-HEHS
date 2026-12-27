using InkCanvas.Features.Persistence;

namespace InkCanvas.Features.Ppt;

/// <summary>Checks archive paths before following them, including not-yet-created descendants.</summary>
internal static class PptArchiveFiles
{
    // GetAttributes inspects a link itself, including dangling links. File.Exists can return
    // false for both a dangling link and an inaccessible file, neither of which is writable.
    private static FileAttributes? Attributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public static void CheckPath(string path)
    {
        var chain = new Stack<string>();
        for (string current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
            chain.Push(current);
        while (chain.TryPop(out string entry))
            if (!CheckEntry(entry)) break;
    }

    // The parent has already been checked. Do not recursively stat its ancestors per slide.
    public static bool CheckEntry(string path, bool writingFile = false)
    {
        if (Attributes(path) is not FileAttributes attributes) return false;
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"课件存档路径包含链接，已停止访问：{path}");
        if (writingFile && (attributes & (FileAttributes.ReadOnly | FileAttributes.Directory)) != 0)
            throw new IOException($"课件存档文件不可写：{path}");
        return true;
    }

    public static void WriteText(string path, string text)
    {
        CheckEntry(path, writingFile: true);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            using (var writer = new StreamWriter(stream)) writer.Write(text);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    public static string CreateStage(string target)
    {
        CheckPath(target);
        string parent = Path.GetDirectoryName(target);
        Directory.CreateDirectory(parent);
        string staging = Path.Combine(parent, ".ink-" + Guid.NewGuid().ToString("N"));
        return Directory.CreateDirectory(staging).FullName;
    }

    public static void PublishNewDirectory(string target, Action<string> copy)
    {
        string staging = CreateStage(target);
        try
        {
            copy(staging);
            Directory.Move(staging, target);
        }
        catch
        {
            StorageFiles.DeleteDirectory(staging);
            throw;
        }
    }

    public static void CopyNew(string source, string destination)
    {
        CheckEntry(source);
        using var input = File.OpenRead(source);
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        input.CopyTo(output);
    }
}
