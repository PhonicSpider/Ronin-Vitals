using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>The parts of the restore point service that don't need Windows to make a real point.</summary>
public class RestorePointServiceTests
{
    [Theory]
    [InlineData(RestorePointOutcome.Created)]
    [InlineData(RestorePointOutcome.Throttled)]
    [InlineData(RestorePointOutcome.Failed)]
    public void AnOutcomeSurvivesTheTripThroughTheElevatedHelpersExitCode(RestorePointOutcome outcome)
    {
        var exitCode = RestorePointService.ExitCodeFor(outcome);

        Assert.Equal(outcome, RestorePointService.MapExitCode(exitCode).Outcome);
    }

    [Fact]
    public void ARestorePointWindowsDidNotMakeIsNeverReportedAsCreated()
    {
        Assert.Equal(RestorePointOutcome.Failed, RestorePointService.MapExitCode(1).Outcome);
        Assert.Equal(RestorePointOutcome.SystemRestoreDisabled, RestorePointService.MapExitCode(2).Outcome);
        Assert.Equal(RestorePointOutcome.Failed, RestorePointService.MapExitCode(-1).Outcome);
        Assert.Equal(RestorePointOutcome.Failed, RestorePointService.MapExitCode(9999).Outcome);
    }

    [Fact]
    public void TheThrottledMessageTellsThePersonTheChangeRelaysOnAnEarlierPoint() =>
        Assert.Contains("one new restore point a day", RestorePointService.MapExitCode(3).Message);
}
