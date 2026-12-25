using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace RoninVitals.Services;

/// <summary>Things started through the administrator prompt at the person's own request.</summary>
internal static class AdminStart
{
    public const string Declined = "The administrator prompt was declined.";

    /// <summary>Starts Ronin Vitals again with administrator rights, through the launcher when there is one so the files are checked.</summary>
    public static string? Relaunch(IEnumerable<string> args)
    {
        var program = AppUpdateService.InstalledRoot is { } root ? Path.Combine(root, AppLayout.LauncherName) : Environment.ProcessPath!;
        var start = new ProcessStartInfo(program) { WorkingDirectory = Path.GetDirectoryName(program)! };
        foreach (var argument in args.Where(argument => !argument.StartsWith(StartGuard.LaunchedBy, StringComparison.Ordinal))) start.ArgumentList.Add(argument);
        return Run(start);
    }

    /// <summary>A PowerShell window of its own. Nothing is passed to it: the person types what they want there.</summary>
    public static string? OpenPowerShell() =>
        Run(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe")) { WorkingDirectory = Environment.SystemDirectory });

    private static string? Run(ProcessStartInfo start)
    {
        const int Cancelled = 1223;
        start.UseShellExecute = true;
        start.Verb = "runas";
        try
        {
            Process.Start(start)?.Dispose();
            return null;
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == Cancelled)
        {
            return Declined;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            return exception.Message;
        }
    }
}
