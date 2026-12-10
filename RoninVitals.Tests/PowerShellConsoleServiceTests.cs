using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>Runs a real PowerShell process, so each test is bounded: a hang fails instead of stalling the run.</summary>
public class PowerShellConsoleServiceTests
{
    private static readonly TimeSpan HangLimit = TimeSpan.FromSeconds(30);

    private static async Task<string> RunAsync(params string[] commands)
    {
        using var shell = await PowerShellConsoleService.CreateAsync();
        var output = string.Empty;
        foreach (var command in commands)
            output = await shell.RunCommandAsync(command).WaitAsync(HangLimit);
        return output;
    }

    [Fact]
    public async Task ReturnsOnlyTheCommandsOutput() =>
        Assert.Equal("hello", await RunAsync("Write-Output hello"));

    [Fact]
    public async Task KeepsVariablesBetweenCommands() =>
        Assert.Equal("42", await RunAsync("$answer = 42", "$answer"));

    [Fact]
    public async Task KeepsMultiLineOutputInOrder() =>
        Assert.Equal("1\r\n2\r\n3", await RunAsync("1..3"));

    [Fact]
    public async Task ShowsErrorsInsteadOfDroppingThem()
    {
        var output = await RunAsync(@"Get-Item C:\definitely\missing\folder");

        Assert.Contains(@"C:\definitely\missing\folder", output);
    }

    [Fact]
    public async Task ATypoThatCannotParseReturnsAnErrorInsteadOfHanging()
    {
        var output = await RunAsync("Get-Date '");

        Assert.False(string.IsNullOrWhiteSpace(output));
    }

    [Fact]
    public async Task ThousandsOfErrorsDoNotFillThePipeAndFreezeTheShell()
    {
        var output = await RunAsync("1..3000 | ForEach-Object { Write-Error \"failure number $_\" }");

        Assert.Matches(@"(?m)failure number 1\r?$", output);
        Assert.Matches(@"(?m)failure number 3000\r?$", output);
    }

    [Fact]
    public async Task StillWorksAfterACommandFailed() =>
        Assert.Equal("ok", await RunAsync("Get-Date '", "Write-Output ok"));

    [Fact]
    public async Task StillWorksAfterARuntimeErrorIsThrown()
    {
        // A second failure trigger, independent of the parse error above.
        var output = await RunAsync("throw 'x'", "Write-Output ok");

        Assert.Equal("ok", output);
    }

    [Fact]
    public async Task ARuntimeErrorIsPrintedNotSwallowed()
    {
        var output = await RunAsync("throw 'boom-marker'");

        Assert.Contains("boom-marker", output);
    }

    [Fact]
    public async Task DisposingAHungShellAlsoKillsTheProcessesItStarted()
    {
        var shell = await PowerShellConsoleService.CreateAsync();
        System.Diagnostics.Process? child = null;
        try
        {
            child = await StartChildAsync(shell);

            // Keep the shell busy so "exit" queues behind it and Dispose has to force-kill.
            _ = shell.RunCommandAsync("Start-Sleep 60");
            await Task.Delay(500);

            shell.Dispose();

            Assert.True(child.WaitForExit(5000), "the child process outlived Dispose");
        }
        finally
        {
            shell.Dispose();
            CleanUp(child);
        }
    }

    [Fact]
    public async Task DisposingAnIdleShellAlsoKillsTheProcessesItStarted()
    {
        var shell = await PowerShellConsoleService.CreateAsync();
        System.Diagnostics.Process? child = null;
        try
        {
            child = await StartChildAsync(shell);

            shell.Dispose();

            Assert.True(child.WaitForExit(5000), "the child process outlived Dispose");
        }
        finally
        {
            shell.Dispose();
            CleanUp(child);
        }
    }

    /// <summary>
    /// Starts a long ping through the shell and returns a handle to it. Touching SafeHandle opens the OS
    /// handle now, which pins this exact process, so a reused PID can't make the test watch something else.
    /// </summary>
    private static async Task<System.Diagnostics.Process> StartChildAsync(PowerShellConsoleService shell)
    {
        var idText = await shell.RunCommandAsync(
            "(Start-Process ping -ArgumentList '-n','60','127.0.0.1' -PassThru -WindowStyle Hidden).Id").WaitAsync(HangLimit);
        var childId = int.Parse(idText.Trim());
        Assert.NotEqual(shell.ProcessId, childId);
        var child = System.Diagnostics.Process.GetProcessById(childId);
        _ = child.SafeHandle;
        return child;
    }

    private static void CleanUp(System.Diagnostics.Process? child)
    {
        if (child is null) return;
        try { if (!child.HasExited) child.Kill(); }
        catch (InvalidOperationException) { }
        child.Dispose();
    }

    [Fact]
    public async Task ACommandThatKillsTheShellStillReturnsInsteadOfHanging()
    {
        // TEMPORARY: this pins today's quiet behavior, which is known to be the worst option.
        // A null read ends both loops silently, so the call returns partial or empty output with no error.
        // When ShellExited lands this test MUST flip to assert that explicit result. Do not keep it as is.
        using var shell = await PowerShellConsoleService.CreateAsync();

        var exception = await Record.ExceptionAsync(() => shell.RunCommandAsync("exit").WaitAsync(HangLimit));

        Assert.IsNotType<TimeoutException>(exception);
    }
}
