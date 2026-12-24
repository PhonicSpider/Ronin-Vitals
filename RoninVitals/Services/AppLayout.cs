using System.IO;

namespace RoninVitals.Services;

/// <summary>Where the person installed or unzipped Vitals: above <c>app\</c> in the folder layout, beside the program otherwise.</summary>
internal static class AppLayout
{
    public const string AppFolderName = "app";
    public const string LauncherName = "RoninVitals.exe";

    public static string? Root(string? programFolder)
    {
        if (programFolder is null || !System.IO.Path.GetFileName(programFolder).Equals(AppFolderName, StringComparison.OrdinalIgnoreCase)) return programFolder;

        var parent = System.IO.Path.GetDirectoryName(programFolder);
        return parent is not null && File.Exists(System.IO.Path.Combine(parent, LauncherName)) ? parent : programFolder;
    }
}
