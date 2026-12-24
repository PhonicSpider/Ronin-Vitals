using System.Diagnostics;
using System.Text;

namespace RoninVitals.Services;

/// <summary>
/// One persistent PowerShell process behind Tech Mode's console, so variables and the current
/// folder carry over between commands. Run one command at a time; the console disables input
/// while a command is running.
/// </summary>
public sealed class PowerShellConsoleService : IDisposable
{
    private readonly Process _process;

    private PowerShellConsoleService(Process process)
    {
        _process = process;
    }

    /// <summary>True once the shell has exited, for instance after the technician types exit.</summary>
    internal bool HasEnded => _process.HasExited;

    /// <summary>The PowerShell process id. Internal so tests can check what survives Dispose.</summary>
    internal int ProcessId => _process.Id;

    public static Task<PowerShellConsoleService> CreateAsync()
    {
        var host = PowerShellHost.Current;
        if (!host.CanRun) throw new InvalidOperationException(PowerShellRules.Explain(host.Trouble));

        var startInfo = new ProcessStartInfo
        {
            FileName = PowerShellHost.ProgramPath,
            Arguments = "-NoLogo -NoProfile",
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        // Only the system's own module folders: a module dropped in the user's Documents must not run as administrator.
        startInfo.Environment["PSModulePath"] = PowerShellRunner.ModulePathFor(host);

        var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Couldn't start PowerShell.");

        // Errors are folded into the output (see BuildScript); this only stops the pipe from filling up and freezing the shell.
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();

        return Task.FromResult(new PowerShellConsoleService(process));
    }

    /// <summary>Runs one command and returns what it printed, errors included.</summary>
    public async Task<string> RunCommandAsync(string command)
    {
        var token = Guid.NewGuid().ToString("N");
        var beginMarker = $"__RONIN_BEGIN_{token}__";
        var endMarker = $"__RONIN_END_{token}__";

        await _process.StandardInput.WriteLineAsync(BuildScript(command, beginMarker, endMarker));
        await _process.StandardInput.FlushAsync();

        // The host echoes the input line, which contains the marker text too, so only a line that is exactly the marker counts.
        string? line;
        while ((line = await _process.StandardOutput.ReadLineAsync()) is not null)
        {
            if (line.Trim() == beginMarker) break;
        }

        var output = new StringBuilder();
        while ((line = await _process.StandardOutput.ReadLineAsync()) is not null)
        {
            if (line.Trim() == endMarker) break;
            output.AppendLine(line);
        }

        return output.ToString().TrimEnd();
    }

    /// <summary>
    /// Wraps the command as one input line so nothing can interleave between the markers. The command
    /// travels as Base64 and runs through Invoke-Expression inside try/catch: a typo that cannot parse
    /// becomes a printed error, not an unterminated line the shell waits on forever. The dot-sourced
    /// block keeps variables in the session scope while still letting 2&gt;&amp;1 catch the command's errors.
    /// </summary>
    private static string BuildScript(string command, string beginMarker, string endMarker)
    {
        var encodedCommand = Convert.ToBase64String(Encoding.UTF8.GetBytes(command));
        return $"Write-Output '{beginMarker}'; " +
               $"try {{ . {{ Invoke-Expression ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{encodedCommand}'))) }} 2>&1 | Out-String -Stream }} " +
               "catch { $_.ToString() }; " +
               $"Write-Output '{endMarker}'";
    }

    /// <summary>
    /// Ends the shell and the programs it started that are still its children, which also ends a command that never returns (ping -t, Read-Host). The
    /// pending <see cref="RunCommandAsync"/> then returns what it had read; the session's variables are lost with the shell.
    /// </summary>
    public void Stop()
    {
        ProcessRunner.KillTree(_process);
    }

    public void Dispose()
    {
        // No graceful "exit": the session holds nothing worth saving, and a polite exit would leave
        // anything the shell started (ping, a stuck installer) running on its own.
        ProcessRunner.KillTree(_process);
        _process.Dispose();
    }
}
