using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace RoninVitals.Services.Admin;

/// <summary>
/// The elevated helper's whole life. It ends when the app does, and when the screen is locked, the person signs out or the
/// desktop is disconnected, so administrator rights are never left behind for whoever comes next.
/// </summary>
internal static partial class AdminHelperProgram
{
    private const int BadArguments = 1;

    [GeneratedRegex("^RoninVitals-admin-[0-9a-f]{32}$")]
    private static partial Regex PipeNamePattern();

    /// <param name="appPath">The only program the helper answers; by default the app beside it.</param>
    public static int Run(string[] arguments, string? appPath = null)
    {
        if (arguments is not [var pipeName, var idText] || !PipeNamePattern().IsMatch(pipeName) || !int.TryParse(idText, out var appId)) return BadArguments;
        if (Path.GetDirectoryName(Environment.ProcessPath) is not { } folder) return BadArguments;
        appPath ??= Path.Combine(folder, "RoninVitals.exe");

        // Unelevated it could do nothing, and its jobs would go looking for another helper.
        if (!ElevationService.IsElevated) return BadArguments;

        using var stop = new CancellationTokenSource();
        void Stop() => stop.Cancel();
        SessionSwitchEventHandler onSwitch = (_, change) => { if (EndsAdmin(change.Reason)) Stop(); };
        SessionEndingEventHandler onEnding = (_, _) => Stop();
        SystemEvents.SessionSwitch += onSwitch;
        SystemEvents.SessionEnding += onEnding;
        try
        {
            using var app = Process.GetProcessById(appId);
            app.EnableRaisingEvents = true;
            app.Exited += (_, _) => Stop();
            if (app.HasExited) return 0;

            var pipe = AdminHelperServer.Create(pipeName);
            AdminHelperServer.ServeAsync(pipe, AdminJobs.ForThisPc().Behind(InstalledFiles.ProblemHere),
                clientId => clientId == appId && appPath.Equals(ProcessImagePath.Find(clientId), StringComparison.OrdinalIgnoreCase),
                stop.Token).GetAwaiter().GetResult();
            return 0;
        }
        catch (ArgumentException)
        {
            return 0; // the app had already gone
        }
        finally
        {
            SystemEvents.SessionSwitch -= onSwitch;
            SystemEvents.SessionEnding -= onEnding;
        }
    }

    internal static bool EndsAdmin(SessionSwitchReason reason) => reason is SessionSwitchReason.SessionLock
        or SessionSwitchReason.SessionLogoff or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect;
}
