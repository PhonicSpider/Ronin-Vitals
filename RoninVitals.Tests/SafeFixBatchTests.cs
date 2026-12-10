using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.Tests;

public class SafeFixBatchTests
{
    private static readonly RestorePointResult Created = new(RestorePointOutcome.Created, "A System Restore point was created.");
    private static readonly RestorePointResult TurnedOff = new(RestorePointOutcome.SystemRestoreDisabled, "System Restore is turned off.");

    private readonly List<ActionLogEntry> _log = [];
    private int _restorePoints;
    private int _stepsRun;

    private FixStep Step(string description, bool succeeds = true) => new(description, () =>
    {
        _stepsRun++;
        return Task.FromResult(succeeds);
    });

    private Task<BatchOutcome> RunAsync(RestorePointResult restorePoint, params FixStep[] steps) =>
        SafeFixService.ApplyBatchAsync("Debloat", steps,
            _ =>
            {
                _restorePoints++;
                return Task.FromResult(restorePoint);
            },
            _log.Add);

    [Fact]
    public async Task ABatch_MakesOneRestorePoint_AndLogsEveryChange()
    {
        var batch = await RunAsync(Created, Step("First"), Step("Second"));

        Assert.True(batch.CheckpointCreated);
        Assert.Equal(1, _restorePoints);
        Assert.Equal(["First", "Second"], _log.Select(entry => entry.Description));
        Assert.All(_log, entry => Assert.Equal(Created.Message, entry.Note));
    }

    [Fact]
    public async Task WithoutARestorePoint_NothingRuns()
    {
        var batch = await RunAsync(TurnedOff, Step("First"));

        Assert.False(batch.CheckpointCreated);
        Assert.Equal(TurnedOff.Message, batch.CheckpointMessage);
        Assert.Equal(0, _stepsRun);
        Assert.Empty(_log);
    }

    [Fact]
    public async Task OneFailure_DoesNotStopTheRest()
    {
        var batch = await RunAsync(Created, Step("Broken", succeeds: false), Step("Fine"));

        Assert.Equal([false, true], batch.Steps.Select(step => step.Succeeded));
        Assert.Equal("Fine", Assert.Single(_log).Description);
    }

    [Fact]
    public async Task AStepsOwnNote_IsAddedAfterTheRestorePointNote()
    {
        await RunAsync(Created, Step("First") with { ExtraNote = "Get it back from the Store." });

        Assert.Equal($"{Created.Message} Get it back from the Store.", Assert.Single(_log).Note);
    }
}
