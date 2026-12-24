using System.IO;

namespace RoninVitals.Services;

internal enum StartVerdict { Run, StartThroughLauncher, Refuse }

/// <summary>
/// The app's own quick check. An installed or unzipped copy is only meant to be started by its launcher, which checks every
/// file first, so a copy opened directly is handed back to the launcher.
/// </summary>
internal static class StartGuard
{
    public const string LaunchedBy = "--launched-by=";

    /// <param name="isFolderBuild">A published folder layout, as opposed to a single file or a developer's build.</param>
    /// <param name="launcher">The launcher above this folder when it is there and can be trusted; otherwise null.</param>
    /// <param name="programOfProcess">The program a process is running, or null when there is no such process.</param>
    public static StartVerdict Judge(bool isFolderBuild, string? launcher, IReadOnlyList<string> arguments, Func<int, string?> programOfProcess)
    {
        if (!isFolderBuild) return StartVerdict.Run;
        if (launcher is null) return StartVerdict.Refuse;

        if (arguments.FirstOrDefault(argument => argument.StartsWith(LaunchedBy, StringComparison.Ordinal)) is not { } claim)
            return StartVerdict.StartThroughLauncher;

        // A claim that doesn't hold is refused rather than retried, so this can never go round in circles.
        return int.TryParse(claim.AsSpan(LaunchedBy.Length), out var id)
            && programOfProcess(id) is { } program && Path.GetFullPath(program).Equals(Path.GetFullPath(launcher), StringComparison.OrdinalIgnoreCase)
                ? StartVerdict.Run
                : StartVerdict.Refuse;
    }

    public static bool IsFolderBuild(string programFolder, bool isSingleFile) =>
        !isSingleFile
        && Path.GetFileName(programFolder).Equals(AppLayout.AppFolderName, StringComparison.OrdinalIgnoreCase)
        && File.Exists(Path.Combine(programFolder, "hostfxr.dll"));
}
