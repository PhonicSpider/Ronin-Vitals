using System.IO;

namespace RoninVitals.Services;

/// <summary>
/// Everything the updater needs after the app has closed: which setup to run, what to open if it works, and what to reopen if it
/// doesn't. It travels on the command line, never in a file another program could rewrite.
/// </summary>
/// <param name="TargetRoot">Where setup was told to install, or null when the person picks in the wizard.</param>
/// <param name="OldProgram">A single-file copy being moved; replaced by a shortcut only once the new copy works.</param>
/// <param name="OldRoot">A copy at the top of a drive being moved into a folder of its own.</param>
internal sealed record FinishPlan(
    string SetupPath,
    IReadOnlyList<string> SetupArguments,
    int WaitForProcess,
    string Reopen,
    string LogPath,
    string? TargetRoot = null,
    string? OldProgram = null,
    string? OldRoot = null)
{
    public const string Switch = "--finish-update";
    private const string EndOfPlan = "--";

    public IReadOnlyList<string> ToArguments() =>
    [
        Switch,
        "setup=" + SetupPath,
        "wait=" + WaitForProcess,
        "reopen=" + Reopen,
        "log=" + LogPath,
        "target=" + TargetRoot,
        "old-program=" + OldProgram,
        "old-root=" + OldRoot,
        EndOfPlan,
        .. SetupArguments,
    ];

    /// <summary>Null when these aren't a plan to finish an update.</summary>
    public static FinishPlan? Parse(IReadOnlyList<string> arguments)
    {
        var end = -1;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (arguments.Count == 0 || arguments[0] != Switch) return null;

        for (var index = 1; index < arguments.Count && end < 0; index++)
        {
            if (arguments[index] == EndOfPlan) end = index;
            else if (arguments[index].Split('=', 2) is [var name, var value]) values[name] = value;
        }

        string? Value(string name) => values.TryGetValue(name, out var value) && value.Length > 0 ? value : null;

        return end >= 0 && Value("setup") is { } setup && Value("reopen") is { } reopen && Value("log") is { } log && int.TryParse(Value("wait"), out var wait)
            ? new FinishPlan(setup, [.. arguments.Skip(end + 1)], wait, reopen, log, Value("target"), Value("old-program"), Value("old-root"))
            : null;
    }
}

/// <summary>What finishing an update does to the machine, behind an interface so the order of events can be tested.</summary>
internal interface IFinishMachine
{
    void WaitForExit(int processId);

    /// <summary>Setup's exit code and, when it installed, the folder it installed into.</summary>
    (int ExitCode, string? InstalledRoot) RunSetup(FinishPlan plan);

    /// <summary>Whether the installed copy passes its own file check.</summary>
    bool Verifies(string root);

    void ReplaceWithShortcut(string oldProgram, string newProgram);

    void MoveDriveRootCopy(string oldRoot, string newRoot);

    void Start(string program, params string[] arguments);

    void Tell(string message);
}

/// <summary>Waits for setup, then opens the new version, or says what happened and reopens the old one.</summary>
internal static class UpdateFinisher
{
    private const int CancelledBeforeInstalling = 2;
    private const int CancelledWhileInstalling = 5;

    public static bool Run(FinishPlan plan, IFinishMachine machine)
    {
        machine.WaitForExit(plan.WaitForProcess);

        int exitCode;
        string? root;
        try
        {
            (exitCode, root) = machine.RunSetup(plan);
        }
        catch (Exception exception)
        {
            return Fail(plan, machine, $"The installer couldn't be started: {exception.Message}");
        }

        if (exitCode != 0)
        {
            // A silent setup has no window to cancel, and it uses the same codes when it gives up on an error.
            var cancelled = exitCode is CancelledBeforeInstalling or CancelledWhileInstalling && !plan.SetupArguments.Contains("/VERYSILENT");
            return Fail(plan, machine, cancelled
                ? "The update was cancelled, so nothing was changed."
                : $"The update didn't finish (setup code {exitCode}), so nothing was changed. If you said No to the administrator prompt, that is why.");
        }

        root ??= plan.TargetRoot;
        if (root is null || !machine.Verifies(root))
            return Fail(plan, machine, "The new copy didn't pass its file check, so your old copy was kept.");

        var newProgram = Path.Combine(root, AppLayout.LauncherName);
        try
        {
            if (plan.OldRoot is { } oldRoot) machine.MoveDriveRootCopy(oldRoot, root);

            // Never the new copy itself: setup may have installed over the old program.
            if (plan.OldProgram is { } old && !IsInside(old, root)) machine.ReplaceWithShortcut(old, newProgram);
        }
        catch (Exception exception)
        {
            machine.Tell($"Ronin Vitals was updated, but the old copy couldn't be tidied up and was left where it is: {exception.Message}");
        }

        machine.Start(newProgram);
        return true;
    }

    private static bool Fail(FinishPlan plan, IFinishMachine machine, string what)
    {
        machine.Tell($"{what}{Environment.NewLine}{Environment.NewLine}Details: {plan.LogPath}");
        machine.Start(plan.Reopen, AppUpdateRules.SkipUpdateCheckArgument);
        return false;
    }

    private static bool IsInside(string path, string folder) =>
        Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
