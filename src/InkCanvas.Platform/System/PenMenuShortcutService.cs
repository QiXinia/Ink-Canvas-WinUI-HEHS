using System.Runtime.InteropServices;

namespace InkCanvas.Platform.System;

/// <summary>Creates the per-user Start menu entry used by Windows to discover portable apps.</summary>
public static class PenMenuShortcutService
{
    private const string PortableShortcutName = "Ink Canvas (Portable).lnk";

    public static string PortableShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), PortableShortcutName);

    public static void RegisterPortableApp(string executable)
    {
        executable = Path.GetFullPath(executable);
        if (!File.Exists(executable) || !Path.GetFileName(executable).Equals("InkCanvas.exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("找不到 Ink Canvas 程序。", nameof(executable));

        string shortcutPath = PortableShortcutPath;
        Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath)!);

        Type shellType = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!;
        object shell = Activator.CreateInstance(shellType)!;
        object shortcut = null;
        try
        {
            dynamic shellAutomation = shell;
            shortcut = shellAutomation.CreateShortcut(shortcutPath);
            dynamic link = shortcut;
            link.TargetPath = executable;
            link.WorkingDirectory = Path.GetDirectoryName(executable);
            link.Description = "Ink Canvas 白板与屏幕批注";
            link.IconLocation = executable + ",0";
            link.Save();
        }
        finally
        {
            if (shortcut is not null && Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
            if (Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
        }

        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    public static void UnregisterPortableApp()
    {
        string shortcutPath = PortableShortcutPath;
        if (File.Exists(shortcutPath)) File.Delete(shortcutPath);
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint events, uint flags, IntPtr item1, IntPtr item2);
}
