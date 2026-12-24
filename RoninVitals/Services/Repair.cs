using System.IO;
using System.Net.Http;

namespace RoninVitals.Services;

/// <summary>Which installed copy to repair, passed to the copy of the launcher that does it.</summary>
internal sealed record RepairPlan(string Root, int WaitForProcess)
{
    public const string Switch = "--repair";

    public IReadOnlyList<string> ToArguments() => [Switch, Root, WaitForProcess.ToString()];

    public static RepairPlan? Parse(IReadOnlyList<string> arguments) =>
        arguments is [Switch, var root, var process] && int.TryParse(process, out var id) && Directory.Exists(root) ? new RepairPlan(root, id) : null;
}

/// <summary>Puts a damaged copy right by running the setup of the same version over it, then checks it again.</summary>
internal static class Repair
{
    public const string CannotStart = "Ronin Vitals will not start until its files are put right.";

    /// <param name="download">Fetches and verifies the setup, and returns where it is. Throws when it can't.</param>
    public static async Task<bool> RunAsync(RepairPlan plan, bool portable, Func<Task<string>> download, IFinishMachine machine, string logPath)
    {
        machine.WaitForExit(plan.WaitForProcess);

        string setup;
        try
        {
            setup = await download();
        }
        catch (OperationCanceledException)
        {
            return Fail(machine, "The repair was stopped.");
        }
        catch (UpdateException exception)
        {
            return Fail(machine, $"The repair didn't work. {exception.Message} You can install Ronin Vitals again from a fresh download.");
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return Fail(machine, "The repair needs the internet, and the files couldn't be downloaded. Connect and open Ronin Vitals again, "
                + $"or install it again from a fresh download.{Environment.NewLine}{Environment.NewLine}{exception.Message}");
        }

        var target = new SetupTarget(plan.Root, portable, AddOnFolder: null);
        var finish = AppUpdateService.PlanFor(setup, target, Path.Combine(plan.Root, AppLayout.LauncherName), plan.WaitForProcess, logPath);
        try
        {
            var (exitCode, installed) = machine.RunSetup(finish);
            var root = installed ?? finish.TargetRoot!;
            if (exitCode != 0 || !machine.Verifies(root)) return Fail(machine, $"The repair didn't work (setup code {exitCode}). Details: {logPath}");

            if (finish.OldRoot is { } oldRoot) machine.MoveDriveRootCopy(oldRoot, root);
            machine.Start(Path.Combine(root, AppLayout.LauncherName));
            return true;
        }
        catch (Exception exception)
        {
            return Fail(machine, $"The repair didn't work: {exception.Message}");
        }
    }

    private static bool Fail(IFinishMachine machine, string what)
    {
        machine.Tell($"{what}{Environment.NewLine}{Environment.NewLine}{CannotStart}");
        return false;
    }
}
