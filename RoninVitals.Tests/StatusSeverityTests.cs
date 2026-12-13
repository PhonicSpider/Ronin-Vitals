using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>A check that could not run must never hide a real problem found by another check of the same kind.</summary>
public class StatusSeverityTests
{
    [Fact]
    public void BadOutranksWarnWhichOutranksNotCheckedWhichOutranksPass()
    {
        var ranked = new[] { CheckStatus.Pass, CheckStatus.NotChecked, CheckStatus.Warn, CheckStatus.Bad }
            .Select(CheckStatusSeverity.Of).ToList();

        Assert.Equal(ranked.OrderBy(rank => rank), ranked);
        Assert.Equal(4, ranked.Distinct().Count());
    }

    [Fact]
    public void AGraphicsCardWithNoTemperatureDoesNotHideAnOverheatingOne()
    {
        var quiet = new GpuReading("Card A", TemperatureCelsius: null, FanPercent: 30, LoadPercent: 5, PowerWatts: 20, ThrottleReasons: 0);
        var hot = new GpuReading("Card B", TemperatureCelsius: 92, FanPercent: 90, LoadPercent: 99, PowerWatts: 200, ThrottleReasons: 0);

        var result = GpuRules.Judge([quiet, hot]);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("Card B", result.ResultText);
    }

    [Fact]
    public void AllNotCheckedIsNotAnAllClear()
    {
        var verdict = ReportSummaryRules.Verdict(totalChecks: 5, needLook: 0, notChecked: 5);

        Assert.DoesNotContain("Nothing wrong", verdict);
        Assert.Contains("None of the checks could be run", verdict);
    }
}
