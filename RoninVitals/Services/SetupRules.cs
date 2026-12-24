using System.IO;

namespace RoninVitals.Services;

/// <summary>Where a setup is to put the app. Without <paramref name="ExistingRoot"/> this is a first move and the person picks.</summary>
internal sealed record SetupTarget(string? ExistingRoot, bool Portable, string? AddOnFolder);

internal static class SetupRules
{
    public const string FolderName = "Ronin Vitals";

    /// <summary>Vitals always has a folder of its own, so a copy at the top of a drive moves into one.</summary>
    public static string TargetRoot(string existingRoot) =>
        IsDriveRoot(existingRoot) ? Path.Combine(existingRoot, FolderName) : existingRoot;

    public static bool IsDriveRoot(string folder) =>
        Path.GetPathRoot(folder) is { Length: > 0 } root
        && Path.TrimEndingDirectorySeparator(folder).Equals(Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<string> Arguments(SetupTarget target)
    {
        List<string> arguments = target.ExistingRoot is { } root
            ? ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", $"/DIR={TargetRoot(root)}", target.Portable ? "/TASKS=portable" : "/TASKS="]
            : [];
        if (target.AddOnFolder is { } folder) arguments.Add($"/ADDONS={folder}");
        return arguments;
    }
}
