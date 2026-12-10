using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.Tests;

public class ShutdownRulesTests
{
    private static readonly DateTime FifthOfDecember = new(2026, 12, 5, 21, 53, 31);

    private static UnexpectedShutdown Abrupt(int daysAgo = 1) =>
        new(FifthOfDecember.AddDays(-daysAgo), ShutdownCause.PowerLost, StopCode: null);

    // ── Telling the causes apart from what Windows logged ───────────────────

    [Fact]
    public void Classify_ASuddenLossOfPowerHasNoStopCodeAndNoPowerButton()
    {
        var shutdown = ShutdownRules.Classify(FifthOfDecember, new Dictionary<string, string> { ["BugcheckCode"] = "0", ["PowerButtonTimestamp"] = "0" });

        Assert.Equal(ShutdownCause.PowerLost, shutdown.Cause);
        Assert.Null(shutdown.StopCode);
    }

    [Fact]
    public void Classify_AStopCodeMeansWindowsCrashed()
    {
        var shutdown = ShutdownRules.Classify(FifthOfDecember, new Dictionary<string, string> { ["BugcheckCode"] = "209", ["PowerButtonTimestamp"] = "0" });

        Assert.Equal(ShutdownCause.BlueScreen, shutdown.Cause);
        Assert.Equal("0xD1", shutdown.StopCode);
    }

    [Fact]
    public void Classify_APowerButtonTimestampMeansTheButtonWasHeldDown()
    {
        var shutdown = ShutdownRules.Classify(FifthOfDecember, new Dictionary<string, string> { ["BugcheckCode"] = "0", ["PowerButtonTimestamp"] = "133111111111111111" });

        Assert.Equal(ShutdownCause.PowerButtonHeld, shutdown.Cause);
    }

    [Fact]
    public void Classify_MissingDetailsCountAsAbruptRatherThanBeingIgnored() =>
        Assert.Equal(ShutdownCause.PowerLost, ShutdownRules.Classify(FifthOfDecember, new Dictionary<string, string>()).Cause);

    // ── Judging ─────────────────────────────────────────────────────────────

    [Fact]
    public void Judge_NoShutdownsIsFine()
    {
        var result = ShutdownRules.Judge([]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("30 days", result.ResultText);
    }

    [Theory]
    [InlineData(1, CheckStatus.Warn)]
    [InlineData(4, CheckStatus.Warn)]
    [InlineData(5, CheckStatus.Bad)]
    public void Judge_AbruptShutdownsWarnThenBecomeAProblemWhenRepeated(int count, CheckStatus expected) =>
        Assert.Equal(expected, ShutdownRules.Judge(Enumerable.Range(1, count).Select(day => Abrupt(day)).ToList()).Status);

    [Fact]
    public void Judge_SaysHowManyWhenTheLatestWasAndWhatMightBeBehindIt()
    {
        var result = ShutdownRules.Judge([Abrupt(0), Abrupt(5), Abrupt(9)]);

        Assert.Contains("3 times", result.ResultText);
        Assert.Contains("5 Dec", result.ResultText);
        Assert.Contains("Overheating", result.ResultText);
        Assert.Contains("power supply", result.ResultText);
    }

    [Fact]
    public void Judge_HoldingThePowerButtonOnItsOwnIsNothingToFix()
    {
        var result = ShutdownRules.Judge([new(FifthOfDecember, ShutdownCause.PowerButtonHeld, null)]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("power button", result.ResultText);
    }

    [Fact]
    public void Judge_BlueScreensAreMentionedAndWarnEvenWithNoAbruptShutdowns()
    {
        var result = ShutdownRules.Judge([new(FifthOfDecember, ShutdownCause.BlueScreen, "0xD1")]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("blue screen", result.ResultText);
    }

    [Fact]
    public void Judge_BlueScreensAreAddedToAnAbruptShutdownWarning()
    {
        var result = ShutdownRules.Judge([Abrupt(), new(FifthOfDecember, ShutdownCause.BlueScreen, "0x1A")]);

        Assert.Contains("1 time", result.ResultText);
        Assert.Contains("blue screen", result.ResultText);
    }

    // ── Report table ────────────────────────────────────────────────────────

    [Fact]
    public void Table_ListsEachShutdownWithWhatWindowsRecorded()
    {
        var table = Assert.Single(ShutdownRules.BuildTables([Abrupt(0), new(FifthOfDecember.AddDays(-2), ShutdownCause.BlueScreen, "0xD1")]));

        Assert.Equal("5 Dec 2026, 21:53", table.Rows[0].Cells[0]);
        Assert.Contains("lost power", table.Rows[0].Cells[1]);
        Assert.Contains("0xD1", table.Rows[1].Cells[1]);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[0].Emphasis);
    }

    [Fact]
    public void Table_IsAbsentWhenThereWereNoShutdowns() => Assert.Empty(ShutdownRules.BuildTables([]));
}
