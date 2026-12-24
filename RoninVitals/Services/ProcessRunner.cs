using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace RoninVitals.Services;

/// <summary>Result of running an external tool to completion.</summary>
internal sealed record ToolResult(int ExitCode, string Output, string Error, bool TimedOut, bool Cancelled = false)
{
    public bool Succeeded => ExitCode == 0 && !TimedOut;

    /// <summary>The Windows error number when the program couldn't be started at all.</summary>
    public int StartError { get; init; }
}

/// <summary>
/// Runs an external tool with no window, a hard timeout, and both output streams captured. A tool that hangs is
/// killed and reported as timed out, instead of freezing the check that started it. A check that is called off
/// (see <see cref="CheckCancellation"/>) stops its tool the same way.
/// </summary>
internal static class ProcessRunner
{
    /// <summary>How often a waiting run looks at whether it has been called off.</summary>
    private static readonly TimeSpan CancellationCheckInterval = TimeSpan.FromMilliseconds(200);

    internal static ToolResult Run(string fileName, string arguments, TimeSpan timeout, Encoding? outputEncoding = null) =>
        Run(new ProcessStartInfo { FileName = SystemTools.Resolve(fileName), Arguments = arguments }, timeout, outputEncoding);

    internal static ToolResult Run(string fileName, IEnumerable<string> argumentList, TimeSpan timeout, Encoding? outputEncoding = null)
    {
        var startInfo = new ProcessStartInfo { FileName = SystemTools.Resolve(fileName) };
        foreach (var argument in argumentList) startInfo.ArgumentList.Add(argument);
        return Run(startInfo, timeout, outputEncoding);
    }

    private static ToolResult Run(ProcessStartInfo startInfo, TimeSpan timeout, Encoding? outputEncoding)
    {
        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        if (outputEncoding is not null)
        {
            startInfo.StandardOutputEncoding = outputEncoding;
            startInfo.StandardErrorEncoding = outputEncoding;
        }

        var cancellation = CheckCancellation.Current;
        if (cancellation.IsCancellationRequested) return new ToolResult(-1, string.Empty, "Cancelled.", TimedOut: false, Cancelled: true);

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null) return new ToolResult(-1, string.Empty, $"{startInfo.FileName} didn't start.", TimedOut: false);

            // Read both streams while waiting: a full pipe buffer would otherwise block the child forever.
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();

            switch (WaitForExit(process, timeout, cancellation))
            {
                case WaitOutcome.TimedOut:
                    KillTree(process);
                    return new ToolResult(-1, string.Empty, "Timed out.", TimedOut: true);
                case WaitOutcome.Cancelled:
                    KillTree(process);
                    return new ToolResult(-1, string.Empty, "Cancelled.", TimedOut: false, Cancelled: true);
            }

            return new ToolResult(process.ExitCode, outputTask.Result.Trim(), errorTask.Result.Trim(), TimedOut: false);
        }
        catch (Win32Exception exception)
        {
            return new ToolResult(-1, string.Empty, exception.Message, TimedOut: false) { StartError = exception.NativeErrorCode };
        }
    }

    private enum WaitOutcome { Exited, TimedOut, Cancelled }

    /// <summary>Waits in short steps so a call-off is noticed within a fraction of a second.</summary>
    private static WaitOutcome WaitForExit(Process process, TimeSpan timeout, CancellationToken cancellation)
    {
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            if (cancellation.IsCancellationRequested) return WaitOutcome.Cancelled;

            var remaining = timeout - elapsed.Elapsed;
            if (remaining <= TimeSpan.Zero) return WaitOutcome.TimedOut;

            var step = remaining < CancellationCheckInterval ? remaining : CancellationCheckInterval;
            if (process.WaitForExit((int)Math.Max(1, step.TotalMilliseconds))) return WaitOutcome.Exited;
        }
    }

    /// <summary>Ends the program and what it started. Never throws: it may have exited on its own, or part of its tree may refuse to end.</summary>
    internal static void KillTree(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or AggregateException or IOException)
        {
            // Already gone, or a child could not be ended; nothing more to do.
        }
    }
}
