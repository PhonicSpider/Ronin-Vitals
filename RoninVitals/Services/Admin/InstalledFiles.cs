using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using RoninVitals.Modules;

namespace RoninVitals.Services.Admin;

/// <summary>
/// The helper's own look at an installed or portable copy before it does anything for it: the signed launcher checks the shipped
/// files, so an app started some other way, or with files swapped, gets no administrator jobs.
/// </summary>
internal static class InstalledFiles
{
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromMinutes(2);

    /// <summary>Why this copy gets nothing done, or null. <paramref name="verify"/> gives the launcher's exit code, or null if it didn't finish.</summary>
    public static string? Problem(string? installedRoot, Func<string, bool> isTrusted, Func<string, int?> verify)
    {
        if (installedRoot is null) return null; // a single file or a developer build: there is no launcher and no file list

        var launcher = Path.Combine(installedRoot, AppLayout.LauncherName);
        using var held = FileGuard.TryHold(launcher); // so it can't be swapped between the signature check and running it
        if (!isTrusted(launcher))
            return "Ronin Vitals' starter program isn't signed by the same publisher, so nothing was done as administrator. Install it again.";

        try
        {
            return verify(launcher) switch
            {
                0 => null,
                null => "Ronin Vitals' files couldn't be checked in time, so nothing was done as administrator. Try again.",
                _ => "Some of Ronin Vitals' files are missing or changed, so nothing was done as administrator. Close it and open it again to repair them.",
            };
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException)
        {
            return $"Ronin Vitals' files couldn't be checked, so nothing was done as administrator: {exception.Message}";
        }
    }

    public static string? ProblemHere() => Problem(AppUpdateService.InstalledRoot, ModuleTrust.IsTrusted, RunLauncherCheck);

    private static int? RunLauncherCheck(string launcher)
    {
        using var check = Process.Start(new ProcessStartInfo(launcher, "--verify-only") { UseShellExecute = false })!;
        if (check.WaitForExit(CheckTimeout)) return check.ExitCode;

        ProcessRunner.KillTree(check);
        return null;
    }
}
