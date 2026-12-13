using System.IO;

namespace RoninVitals.Services;

/// <summary>
/// Gives the full path of the Windows tools the app launches (powercfg, netsh, dism, sfc, powershell). A bare name would make Windows
/// look in the app's own folder first, so a file planted there would run as administrator. These always come from the real system folder.
/// </summary>
internal static class SystemTools
{
    private const string AliasFolderName = "Sysnative";
    private const string PowerShellFileName = "powershell.exe";

    /// <summary>The real (64-bit) System32 folder. A 32-bit process on 64-bit Windows is otherwise told SysWOW64, which holds 32-bit copies of the tools and lacks files such as the recovery config.</summary>
    public static string NativeSystemDirectory => NativeSystemDirectoryFor(
        Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess,
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.SystemDirectory);

    internal static string NativeSystemDirectoryFor(bool isThirtyTwoBitOnSixtyFourBit, string windowsFolder, string systemDirectory) =>
        isThirtyTwoBitOnSixtyFourBit && !string.IsNullOrEmpty(windowsFolder) ? Path.Combine(windowsFolder, AliasFolderName) : systemDirectory;

    /// <summary>The path to launch for a tool. A bare name becomes its place in the system folder, even if the file is missing, so a missing tool fails instead of falling back to a search. A name that already has a folder in it is left alone.</summary>
    public static string Resolve(string fileName) => Resolve(fileName, NativeSystemDirectory);

    internal static string Resolve(string fileName, string systemDirectory)
    {
        if (!IsBareName(fileName)) return fileName;

        var name = Path.HasExtension(fileName) ? fileName : fileName + ".exe";
        return name.Equals(PowerShellFileName, StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(systemDirectory, "WindowsPowerShell", "v1.0", name)
            : Path.Combine(systemDirectory, name);
    }

    private static bool IsBareName(string fileName) => fileName.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) < 0;
}
