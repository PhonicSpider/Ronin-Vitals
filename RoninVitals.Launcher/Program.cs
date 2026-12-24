using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using RoninVitals.Services;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

/// <summary>
/// Checks that the app's files are exactly what this release shipped, keeps them open so they can't be swapped, and only then
/// starts the app. It stays running, with no window, for as long as the app does. A damaged copy is offered a repair and is not
/// started. A copy of the launcher in the temp folder also runs updates and repairs, because those replace the launcher itself.
/// </summary>
internal static class Program
{
    private const int NotStarted = 2;
    private const string VerifyOnly = "--verify-only";
    private const string CheckFiles = "--check-files";

    [STAThread]
    private static int Main(string[] args)
    {
        DllGuard.Install();

        if (FinishPlan.Parse(args) is { } finish) return UpdateFinisher.Run(finish, new FinishMachine()) ? 0 : NotStarted;

        var manifest = ReadManifest();
        if (RepairPlan.Parse(args) is { } repair) return manifest is null ? NotStarted : RunRepair(repair, manifest);

        var verifyOnly = args.Contains(VerifyOnly);
        if (manifest is null)
        {
            if (!verifyOnly) Dialogs.Tell("This copy can't be checked", "It was built without its list of files, so it was not started.");
            return NotStarted;
        }

        var root = Path.GetDirectoryName(Environment.ProcessPath)!;
        var appFolder = Path.Combine(root, AppLayout.AppFolderName);
        if (InstalledVersion.RefusalFor(root, manifest.Version) is { } older)
        {
            if (!verifyOnly) Dialogs.Tell("This is an older copy", older);
            return NotStarted;
        }

        InstallCheckResult result;
        if (verifyOnly)
        {
            result = InstallCheck.Run(appFolder, manifest);
        }
        else
        {
            result = Dialogs.Progress("Checking Ronin Vitals' files", "This takes a moment.", (progress, _) => InstallCheck.Run(appFolder, manifest, progress));
        }

        using (result)
        {
            if (result.Problems.Count > 0)
            {
                if (!verifyOnly) OfferRepair(root, result.Problems);
                return NotStarted;
            }

            if (verifyOnly) return 0;
            if (args.Contains(CheckFiles)) Dialogs.Tell("All files are fine", $"All {manifest.Files.Count} files match what this version shipped.");

            return StartApp(appFolder, args.Where(argument => argument != CheckFiles));
        }
    }

    private static void OfferRepair(string root, IReadOnlyList<InstallProblem> problems)
    {
        var shown = problems.Take(8).Select(problem => $"{problem.Fault}: {problem.Path}");
        var more = problems.Count > 8 ? $"{Environment.NewLine}and {problems.Count - 8} more" : "";
        var text = "It was not started. Repair downloads this version again from Ronin Vitals' GitHub releases and replaces the files."
            + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, shown) + more;

        if (!Dialogs.Ask("Some files are missing or have been changed", text, "Repair")) return;

        try
        {
            FinishMachine.StartCopy(Environment.ProcessPath!, new RepairPlan(root, Environment.ProcessId).ToArguments());
        }
        catch (Exception exception)
        {
            Dialogs.Tell("The repair couldn't start", exception.Message + Environment.NewLine + Environment.NewLine + Repair.CannotStart);
        }
    }

    private static int RunRepair(RepairPlan plan, InstallManifest manifest)
    {
        var portable = PortableCopy.DataFolder(plan.Root) is not null;
        var log = PortableCopy.DataFolder(plan.Root) is { } data ? Path.Combine(data, "update.log") : UpdateLog.Path;
        var repaired = Repair.RunAsync(plan, portable, () => Task.FromResult(Download(manifest)), new FinishMachine(), log).GetAwaiter().GetResult();
        return repaired ? 0 : NotStarted;
    }

    private static string Download(InstallManifest manifest) =>
        Dialogs.Progress("Repairing Ronin Vitals", "Downloading a fresh copy of this version.", (progress, cancel) =>
        {
            var version = AppUpdateRules.ParseVersion(manifest.Version) ?? throw new UpdateException("This copy's version can't be read.");
            var platform = AppUpdateRules.PlatformFor(RuntimeInformation.ProcessArchitecture) ?? throw new UpdateException("There is no download for this kind of PC.");
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            var updater = new AppUpdateService(http, version, platform);
            try
            {
                var found = updater.FindRepairAsync(version, cancel).GetAwaiter().GetResult()
                    ?? throw new UpdateException($"Version {version} has no installer to repair from.");
                return updater.DownloadAsync(found, progress, cancel).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new HttpRequestException("GitHub didn't answer in time."); // not the person pressing Cancel
            }
        });

    private static int StartApp(string appFolder, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(appFolder, AppLayout.LauncherName)) { UseShellExecute = false, WorkingDirectory = appFolder };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        start.ArgumentList.Add(StartGuard.LaunchedBy + Environment.ProcessId);

        // Variables that make .NET load extra code into a program. None of them belong in one that runs as administrator.
        foreach (var name in start.Environment.Keys.Where(IsRuntimeHook).ToList()) start.Environment.Remove(name);

        using var app = Process.Start(start)!;
        app.WaitForExit();
        return app.ExitCode;
    }

    private static InstallManifest? ReadManifest()
    {
        using var list = Assembly.GetExecutingAssembly().GetManifestResourceStream("install-manifest.json");
        return list is null ? null : InstallManifest.Parse(new StreamReader(list).ReadToEnd());
    }

    private static bool IsRuntimeHook(string name) =>
        name.StartsWith("DOTNET_", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("CORECLR_", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("COR_", StringComparison.OrdinalIgnoreCase);
}
