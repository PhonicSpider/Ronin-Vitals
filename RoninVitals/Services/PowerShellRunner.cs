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
    internal static ToolResult Run(string script, TimeSpan timeout)
    {
        string[] arguments = ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", BuildCommand(script, SystemModulePath())];
        return ProcessRunner.Run("powershell.exe", arguments, timeout, Encoding.UTF8);
    }

    internal static string BuildCommand(string script, string moduleSearchPath) =>
        $"[Console]::OutputEncoding=[Text.Encoding]::UTF8; $env:PSModulePath='{moduleSearchPath.Replace("'", "''")}'; $ErrorActionPreference='Stop'; " + script;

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
