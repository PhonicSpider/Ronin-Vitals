using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace RoninVitals.Services;

/// <summary>The real machine behind <see cref="UpdateFinisher"/>. Compiled into both the app and the launcher.</summary>
internal sealed class FinishMachine : IFinishMachine
{
    private static readonly TimeSpan WaitForOldCopy = TimeSpan.FromSeconds(60);

    public void WaitForExit(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            process.WaitForExit(WaitForOldCopy);
        }
        catch (ArgumentException)
        {
            // It has already closed.
        }
    }

    public (int ExitCode, string? InstalledRoot) RunSetup(FinishPlan plan)
    {
        // Held from the publisher check until setup has finished, so it can't be swapped.
        using var held = FileGuard.TryHold(plan.SetupPath) ?? throw new IOException("The downloaded installer couldn't be checked.");
        RequireSamePublisher(plan.SetupPath);

        Directory.CreateDirectory(Path.GetDirectoryName(plan.LogPath)!);
        // Setup writes where it installed beside this program, which only administrators can write to.
        var result = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, "installed.txt");
        var start = new ProcessStartInfo(plan.SetupPath) { UseShellExecute = false };
        foreach (var argument in plan.SetupArguments) start.ArgumentList.Add(argument);
        start.ArgumentList.Add($"/LOG={plan.LogPath}");
        start.ArgumentList.Add($"/RESULT={result}");

        using var setup = Process.Start(start)!;
        setup.WaitForExit();
        return (setup.ExitCode, File.Exists(result) ? File.ReadAllText(result).Trim() : null);
    }

    public bool Verifies(string root)
    {
        var launcher = Path.Combine(root, AppLayout.LauncherName);
        if (!File.Exists(launcher)) return false;

        RequireSamePublisher(launcher);
        using var check = Process.Start(new ProcessStartInfo(launcher, "--verify-only") { UseShellExecute = false })!;
        check.WaitForExit();
        return check.ExitCode == 0;
    }

    public void ReplaceWithShortcut(string oldProgram, string newProgram)
    {
        if (!File.Exists(oldProgram)) return;

        // The shortcut is made first: if it can't be, the old program stays.
        var shortcut = Path.Combine(Path.GetDirectoryName(oldProgram)!, SetupRules.FolderName + ".lnk");
        Shortcut.Create(shortcut, newProgram, Path.GetDirectoryName(newProgram)!);
        File.Delete(oldProgram);
    }

    public void MoveDriveRootCopy(string oldRoot, string newRoot)
    {
        DriveRootMove.Run(oldRoot, newRoot);
        ReplaceWithShortcut(Path.Combine(oldRoot, AppLayout.LauncherName), Path.Combine(newRoot, AppLayout.LauncherName));
    }

    public void Start(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(program)! };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        Process.Start(start)?.Dispose();
    }

    public void Tell(string message)
    {
        const uint InformationIcon = 0x40;
        MessageBox(IntPtr.Zero, message, "Ronin Vitals", InformationIcon);
    }

    /// <summary>A signed copy only ever runs files from its own publisher. An unsigned (development) copy has no one to match.</summary>
    private static void RequireSamePublisher(string candidate)
    {
        var own = FileSignatures.Read(Environment.ProcessPath!);
        if (own.IsValid && !PublisherRules.IsSamePublisher(own, FileSignatures.Read(candidate)))
            throw new IOException($"{Path.GetFileName(candidate)} isn't signed by the same publisher as this copy of Ronin Vitals.");
    }

    public const string UpdaterFolderPrefix = "RoninVitals-update-";

    /// <summary>
    /// A new folder to run the updater from. When the app is elevated so is the copy, and Windows looks beside a program for some
    /// of the libraries it loads, so the folder is one that only administrators can put files in.
    /// </summary>
    internal static string NewUpdaterFolder()
    {
        var name = UpdaterFolderPrefix + Guid.NewGuid().ToString("N");
        // Unelevated, the copy has no more rights than whoever could write beside it (setup asks for its own approval), and a
        // folder only administrators can write to would lock it out.
        if (!Environment.IsPrivilegedProcess) return Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), name)).FullName;

        var folder = new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), name));
        folder.Create(AdministratorsOnlyMayWrite());
        return folder.FullName;
    }

    internal static DirectorySecurity AdministratorsOnlyMayWrite()
    {
        const InheritanceFlags Everything = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        void Allow(WellKnownSidType who, FileSystemRights what) =>
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(who, null), what, Everything, PropagationFlags.None, AccessControlType.Allow));

        Allow(WellKnownSidType.BuiltinAdministratorsSid, FileSystemRights.FullControl);
        Allow(WellKnownSidType.LocalSystemSid, FileSystemRights.FullControl);
        Allow(WellKnownSidType.BuiltinUsersSid, FileSystemRights.ReadAndExecute);
        return security;
    }

    /// <summary>
    /// Copies <paramref name="program"/> to a folder of its own and starts it with <paramref name="arguments"/>, so the folder
    /// being replaced holds nothing that is running.
    /// </summary>
    public static void StartCopy(string program, IReadOnlyList<string> arguments)
    {
        var folder = NewUpdaterFolder();
        var copy = Path.Combine(folder, "RoninVitals-updater.exe");
        File.Copy(program, copy);

        using var held = FileGuard.TryHold(copy) ?? throw new IOException("The updater couldn't be checked.");
        RequireSamePublisher(copy);
        var start = new ProcessStartInfo(copy) { UseShellExecute = false, WorkingDirectory = folder };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        Process.Start(start)!.Dispose();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int MessageBox(IntPtr window, string text, string caption, uint type);
}
