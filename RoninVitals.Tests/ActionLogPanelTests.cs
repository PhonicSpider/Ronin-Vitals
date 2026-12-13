using RoninVitals.Models;
using RoninVitals.Services;
using RoninVitals.ViewModels;

namespace RoninVitals.Tests;

/// <summary>The log lives in a shared static list, so these tests run one at a time and clear it afterwards.</summary>
[Collection("Action log")]
public sealed class ActionLogPanelTests : IDisposable
{
    private readonly ShellViewModel _shell;

    public ActionLogPanelTests()
    {
        ActionLogService.Entries.Clear();
        _shell = new ShellViewModel(discovered: []);
    }

    public void Dispose() => ActionLogService.Entries.Clear();

    private static void Log(string description) => ActionLogService.Entries.Insert(0, new ActionLogEntry
    {
        Description = description, Timestamp = DateTime.Now, Note = "Test.",
    });

    [Fact]
    public void TheLog_IsHiddenUntilSomethingIsLogged()
    {
        Assert.False(_shell.IsLogVisible);

        Log("First");

        Assert.True(_shell.IsLogVisible);
    }

    [Fact]
    public void Hiding_KeepsTheEntries_AndANewEntryBringsTheLogBack()
    {
        Log("First");

        _shell.HideLogCommand.Execute(null);

        Assert.False(_shell.IsLogVisible);
        Assert.Single(_shell.LogEntries);

        Log("Second");

        Assert.True(_shell.IsLogVisible);
    }

    [Fact]
    public void EntriesFromEarlierSessionsStartTuckedAwayBehindAShowBar()
    {
        Log("From last week");
        var shell = new ShellViewModel(discovered: []);

        Assert.True(shell.HasLogEntries);
        Assert.False(shell.IsLogVisible);
        Assert.True(shell.IsLogShowBarVisible);
    }

    [Fact]
    public void ShowingTheLogHidesTheShowBarAndHidingBringsItBack()
    {
        Log("From last week");
        var shell = new ShellViewModel(discovered: []);

        shell.ShowLogCommand.Execute(null);
        Assert.True(shell.IsLogVisible);
        Assert.False(shell.IsLogShowBarVisible);

        shell.HideLogCommand.Execute(null);
        Assert.False(shell.IsLogVisible);
        Assert.True(shell.IsLogShowBarVisible);
    }

    [Fact]
    public void WithNoEntriesAtAllThereIsNoShowBar()
    {
        Assert.False(_shell.IsLogShowBarVisible);
        Assert.False(_shell.IsLogVisible);
    }

    [Fact]
    public void ANewEntryBringsTheLogUpAndTheShowBarGoesAway()
    {
        Log("From last week");
        var shell = new ShellViewModel(discovered: []);

        Log("Just now");

        Assert.True(shell.IsLogVisible);
        Assert.False(shell.IsLogShowBarVisible);
    }
}
