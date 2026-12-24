using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using RoninVitals.Modules;

namespace RoninVitals.Services.Admin;

/// <summary>Starts RoninVitals.Admin.exe from beside the app through the standard Windows prompt.</summary>
internal sealed class ElevatedHelperStarter : IAdminHelperStarter
{
    public const string HelperFileName = "RoninVitals.Admin.exe";
    private const int ErrorCancelled = 1223; // "No" on the prompt

    public AdminHelperStart Start(string pipeName)
    {
        if (!AdminSplit.IsOn) return new AdminHelperStart(null, Error: "This needs Ronin Vitals to be running as administrator.");

        var folder = Path.GetDirectoryName(Environment.ProcessPath);
        if (folder is null) return new AdminHelperStart(null, Error: "Couldn't locate the app's own folder.");
        var path = Path.Combine(folder, HelperFileName);

        // Held from the check until it has started, so it can't be swapped in between. Same publisher rule as optional modules.
        using var held = FileGuard.TryHold(path);
        if (held is null) return new AdminHelperStart(null, Error: $"{HelperFileName} is missing from the app's folder.");
        if (!ModuleTrust.IsTrusted(path)) return new AdminHelperStart(null, Error: $"{HelperFileName} isn't signed by the same publisher as this app, so it was not started.");

        try
        {
            var process = Process.Start(new ProcessStartInfo(path, $"{pipeName} {Environment.ProcessId}")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            })!;
            return new AdminHelperStart(new AdminHelper(process.Id, () => process.HasExited));
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == ErrorCancelled)
        {
            return new AdminHelperStart(null, Declined: true);
        }
        catch (Win32Exception exception)
        {
            return new AdminHelperStart(null, Error: exception.Message);
        }
    }
}
