using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using RoninVitals.Modules;
using RoninVitals.Services;

namespace RoninVitals.Services.Admin;

/// <summary>
/// Starts the helper through the standard Windows prompt: RoninVitals.Admin.exe from beside the app. A single-file copy (and a
/// developer's build) has no such file, so the program starts itself as the helper.
/// </summary>
internal sealed class ElevatedHelperStarter : IAdminHelperStarter
{
    public const string HelperFileName = "RoninVitals.Admin.exe";
    private const int ErrorCancelled = 1223; // "No" on the prompt

    public const string HelperSwitch = "--admin-helper";

    // Windows' own libraries that have been seen to load from the helper's folder when a copy is there. None is ever shipped.
    private static readonly string[] WindowsLibraries =
        ["bcrypt.dll", "crypt32.dll", "cryptbase.dll", "sspicli.dll", "ucrtbase.dll", "version.dll", "wintrust.dll"];

    /// <summary>
    /// The first such library found in the folder, or null. The helper's manifest and build settings stop most of them being used,
    /// but .NET loads bcrypt and ucrtbase before any of the helper's own code runs, so it must not be started beside one.
    /// </summary>
    internal static string? PlantedLibrary(string folder) => WindowsLibraries.FirstOrDefault(name => File.Exists(Path.Combine(folder, name)));

    public AdminHelperStart Start(string pipeName)
    {
        if (!AdminSplit.IsOn) return new AdminHelperStart(null, Error: "This needs Ronin Vitals to be running as administrator.");

        var folder = Path.GetDirectoryName(Environment.ProcessPath);
        if (folder is null) return new AdminHelperStart(null, Error: "Couldn't locate the app's own folder.");
        var path = Path.Combine(folder, HelperFileName);
        var arguments = $"{pipeName} {Environment.ProcessId}";

        // An installed or portable copy must have its own helper; its app files aren't all inside one program.
        var asItself = !File.Exists(path) && AppUpdateService.InstalledRoot is null;
        if (asItself)
        {
            path = Environment.ProcessPath!;
            arguments = $"{HelperSwitch} {arguments}";
        }

        // Held from the check until it has started, so it can't be swapped in between. Same publisher rule as optional modules.
        using var held = FileGuard.TryHold(path);
        if (held is null) return new AdminHelperStart(null, Error: $"{HelperFileName} is missing from the app's folder. Repair or reinstall Ronin Vitals.");
        if (!asItself && !ModuleTrust.IsTrusted(path)) return new AdminHelperStart(null, Error: $"{HelperFileName} isn't signed by the same publisher as this app, so it was not started.");

        if (PlantedLibrary(Path.GetDirectoryName(path)!) is { } planted)
            return new AdminHelperStart(null, Error: $"{planted} is in Ronin Vitals' folder and doesn't belong there, so the administrator program was not started. It could run as administrator. Delete that file, or move Ronin Vitals to a folder of its own.");

        try
        {
            var process = Process.Start(new ProcessStartInfo(path, arguments)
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
