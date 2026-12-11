using System.IO;

namespace RoninVitals.Services;

/// <summary>
/// Finds the system tools the app launches by bare name (powercfg, netsh, dism, sfc, powershell). A 32-bit copy of the app on 64-bit
/// Windows is redirected to the 32-bit versions of these, and some (sfc, dism, bcdedit) refuse to work that way. The Sysnative alias
/// reaches the real 64-bit tools, so it is used when it applies.
/// </summary>
internal static class SystemTools
{
    private const string AliasFolderName = "Sysnative";

    /// <summary>The real (64-bit) System32 folder. A 32-bit process on 64-bit Windows is otherwise told SysWOW64, which lacks files such as the recovery config.</summary>
    public static string NativeSystemDirectory => NativeSystemDirectoryFor(
        Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess,
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.SystemDirectory);

    internal static string NativeSystemDirectoryFor(bool isThirtyTwoBitOnSixtyFourBit, string windowsFolder, string systemDirectory) =>
        isThirtyTwoBitOnSixtyFourBit && !string.IsNullOrEmpty(windowsFolder) ? Path.Combine(windowsFolder, AliasFolderName) : systemDirectory;

    /// <summary>The path to launch for a tool: the 64-bit copy when this is a 32-bit process on 64-bit Windows, otherwise the name as given.</summary>
    public static string Resolve(string fileName) => Resolve(
        fileName,
        Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess,
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        File.Exists);

    internal static string Resolve(string fileName, bool isThirtyTwoBitOnSixtyFourBit, string windowsFolder, Func<string, bool> fileExists)
    {
        if (!isThirtyTwoBitOnSixtyFourBit || string.IsNullOrEmpty(windowsFolder) || !IsBareName(fileName)) return fileName;

        var name = Path.HasExtension(fileName) ? fileName : fileName + ".exe";
        var sixtyFourBitPath = Path.Combine(windowsFolder, AliasFolderName, name);
        if (fileExists(sixtyFourBitPath)) return sixtyFourBitPath;

        // PowerShell lives one folder deeper.
        var powerShellPath = Path.Combine(windowsFolder, AliasFolderName, "WindowsPowerShell", "v1.0", name);
        return name.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase) && fileExists(powerShellPath) ? powerShellPath : fileName;
    }

    private static bool IsBareName(string fileName) => fileName.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) < 0;
}
