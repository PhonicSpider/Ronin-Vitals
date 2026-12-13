using RoninVitals.Models;
using RoninVitals.ViewModels;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>Uses a real PowerShell, so each wait is bounded: a hang fails the test instead of stalling the run.</summary>
public class TechConsoleViewModelTests
{
    private static readonly TimeSpan HangLimit = TimeSpan.FromSeconds(30);

    /// <summary>The console writes to the shared action log by default; tests keep theirs to themselves.</summary>
    private static void Record(ActionLogEntry entry)
    {
    }

    [Fact]
    public async Task StopEndsACommandThatWouldNeverReturn()
    {
        using var console = new TechConsoleViewModel(Record) { InputText = "Start-Sleep -Seconds 600" };

        var run = console.RunInputCommand.ExecuteAsync(null);
        Assert.True(console.IsBusy);
        console.StopCommand.Execute(null);
        await run.WaitAsync(HangLimit);

        Assert.False(console.IsBusy);
        Assert.Contains(console.Lines, line => line.Text == TechConsoleViewModel.StoppedMessage);
    }

    [Fact]
    public async Task ACommandWorksAgainAfterAStop()
    {
        using var console = new TechConsoleViewModel(Record) { InputText = "Read-Host 'wait'" };
        var stopped = console.RunInputCommand.ExecuteAsync(null);
        console.StopCommand.Execute(null);
        await stopped.WaitAsync(HangLimit);

        console.InputText = "Write-Output again";
        await console.RunInputCommand.ExecuteAsync(null).WaitAsync(HangLimit);

        Assert.Equal("again", console.Lines[^1].Text);
    }

    [Fact]
    public void StopDoesNothingWhenNoCommandIsRunning()
    {
        using var console = new TechConsoleViewModel(Record);

        console.StopCommand.Execute(null);

        Assert.Empty(console.Lines);
        Assert.False(console.IsBusy);
    }

    [Fact]
    public async Task ACommandThatFinishesOnItsOwnIsNotReportedAsStopped()
    {
        using var console = new TechConsoleViewModel(Record) { InputText = "Write-Output fine" };

        await console.RunInputCommand.ExecuteAsync(null).WaitAsync(HangLimit);

        Assert.DoesNotContain(console.Lines, line => line.Text == TechConsoleViewModel.StoppedMessage);
        Assert.Equal("fine", console.Lines[^1].Text);
    }
}
