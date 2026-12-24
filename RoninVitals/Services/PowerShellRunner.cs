using System.IO;
using System.Text;

namespace RoninVitals.Services;

/// <summary>
/// Runs one PowerShell command line through <see cref="ProcessRunner"/> with UTF-8 output and errors that stop the script. The script
/// looks for modules only in the system's own folders: by default PowerShell also looks in the user's Documents folder first, so a module
/// dropped there could stand in for a real command (such as Get-MpComputerStatus) and run as administrator.
/// </summary>
internal static class PowerShellRunner
{
    internal static ToolResult Run(string script, TimeSpan timeout, ScriptNeeds? needs = null)
    {
        var host = PowerShellHost.Current;
        if (PowerShellRules.Unmet(needs ?? ScriptNeeds.Any, host, Environment.OSVersion.Version.Build) is { } unmet)
        {
            PowerShellTroubleNote.Add(unmet);
            return new ToolResult(-1, string.Empty, unmet, TimedOut: false);
        }

        string[] arguments = ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", BuildCommand(script, ModulePathFor(host))];
        var result = ProcessRunner.Run(PowerShellHost.ProgramPath, arguments, timeout, Encoding.UTF8);
        if (!result.Succeeded && !result.Cancelled && host.Trouble == PowerShellTrouble.Restricted)
            PowerShellTroubleNote.Add(PowerShellRules.Explain(host.Trouble));
        return result;
    }

    internal static string BuildCommand(string script, string moduleSearchPath) =>
        $"[Console]::OutputEncoding=[Text.Encoding]::UTF8; $env:PSModulePath='{moduleSearchPath.Replace("'", "''")}'; $ErrorActionPreference='Stop'; " + script;

    /// <summary>PowerShell 7 keeps its own basic modules beside itself and needs them ahead of Windows'.</summary>
    internal static string ModulePathFor(PowerShellHostChoice host) =>
        host.IsWindowsPowerShell ? SystemModulePath() : Path.Combine(Path.GetDirectoryName(PowerShellHost.SevenPath)!, "Modules") + ";" + SystemModulePath();

    /// <summary>The folders Windows itself sets for every PC, which only an administrator can change.</summary>
    internal static string SystemModulePath() => SystemModulePath(
        Environment.GetEnvironmentVariable("PSModulePath", EnvironmentVariableTarget.Machine),
        Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.Windows));

    internal static string SystemModulePath(string? machineSetting, string programFilesFolder, string windowsFolder) =>
        !string.IsNullOrWhiteSpace(machineSetting)
            ? machineSetting
            : Path.Combine(programFilesFolder, "WindowsPowerShell", "Modules") + ";" + Path.Combine(windowsFolder, "System32", "WindowsPowerShell", "v1.0", "Modules");
}
