using System.Runtime.InteropServices;

/// <summary>
/// Keeps Windows' libraries coming from Windows. The ones the program is linked against are already limited to System32 by the
/// linker (see the project file); this does the same for any loaded later.
/// </summary>
internal static class DllGuard
{
    private const uint SystemFoldersOnly = 0x800;

    public static void Install()
    {
        SetDefaultDllDirectories(SystemFoldersOnly);
        SetDllDirectory("");
    }

    [DllImport("kernel32.dll")]
    private static extern bool SetDefaultDllDirectories(uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "SetDllDirectoryW")]
    private static extern bool SetDllDirectory(string path);
}
