using System.IO;

namespace RoninVitals.Services;

/// <summary>Works out where a person's folders are from their profile folder and the paths Windows stores for them, without asking the running account.</summary>
internal static class UserLocationRules
{
    public const string DownloadsShellFolderName = "{374DE290-123F-4565-9164-ABE4F3E4A7B5}";

    /// <summary>
    /// Turns a stored folder path such as "%USERPROFILE%\Downloads" into a real one. User-specific variables are filled in from the
    /// given profile, never from the running account, and a path that still has an unknown variable falls back to the default.
    /// </summary>
    public static string Expand(string? storedPath, string profileFolder, string defaultPath)
    {
        if (string.IsNullOrWhiteSpace(storedPath)) return defaultPath;

        var withProfile = storedPath
            .Replace("%USERPROFILE%", profileFolder, StringComparison.OrdinalIgnoreCase)
            .Replace("%LOCALAPPDATA%", LocalAppData(profileFolder), StringComparison.OrdinalIgnoreCase)
            .Replace("%APPDATA%", RoamingAppData(profileFolder), StringComparison.OrdinalIgnoreCase);
        var expanded = Environment.ExpandEnvironmentVariables(withProfile);
        return expanded.Contains('%') || !Path.IsPathRooted(expanded) ? defaultPath : expanded;
    }

    public static string LocalAppData(string profileFolder) => Path.Combine(profileFolder, "AppData", "Local");

    public static string RoamingAppData(string profileFolder) => Path.Combine(profileFolder, "AppData", "Roaming");

    public static string DefaultTemp(string profileFolder) => Path.Combine(LocalAppData(profileFolder), "Temp");

    public static string DefaultStartup(string profileFolder) =>
        Path.Combine(RoamingAppData(profileFolder), "Microsoft", "Windows", "Start Menu", "Programs", "Startup");
}
