using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class UpdateRecencyRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0);

    [Fact]
    public void ParseUtcDate_ReadsTheScriptsFormat() =>
        Assert.Equal(new DateTime(2026, 12, 9, 5, 22, 0), UpdateRecencyRules.ParseUtcDate("2026-12-09T05:22:00\r"));

    [Fact]
    public void ParseUtcDate_MarksTheDateAsUtcBecauseWindowsUpdateRecordsItThatWay() =>
        Assert.Equal(DateTimeKind.Utc, UpdateRecencyRules.ParseUtcDate("2026-12-09T05:22:00")!.Value.Kind);

    [Theory]
    [InlineData("1899-12-30T00:00:00")]
    [InlineData("")]
    [InlineData("garbage")]
    public void ParseUtcDate_ANeverHappenedOrUnreadableDateIsNull(string text) =>
        Assert.Null(UpdateRecencyRules.ParseUtcDate(text));

    [Fact]
    public void Judge_ARecentInstallAndCheckIsAPass()
    {
        var result = UpdateRecencyRules.Judge(new UpdateRecency(Now.AddHours(-3), Now.AddDays(-1)), Now);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("1 day ago", result.ResultText);
    }

    [Fact]
    public void Judge_NoRecordOfAnInstallIsAWarning() =>
        Assert.Equal(CheckStatus.Warn, UpdateRecencyRules.Judge(new UpdateRecency(Now, null), Now).Status);

    [Theory]
    [InlineData(59, CheckStatus.Pass)]
    [InlineData(60, CheckStatus.Warn)]
    [InlineData(119, CheckStatus.Warn)]
    [InlineData(120, CheckStatus.Bad)]
    public void Judge_TheGapSinceTheLastInstallSetsTheStatus(int daysAgo, CheckStatus expected) =>
        Assert.Equal(expected, UpdateRecencyRules.Judge(new UpdateRecency(Now, Now.AddDays(-daysAgo)), Now).Status);

    [Fact]
    public void Judge_ALongGapIsDescribedInMonths() =>
        Assert.Contains("4 months ago", UpdateRecencyRules.Judge(new UpdateRecency(Now, Now.AddDays(-130)), Now).ResultText);

    [Fact]
    public void Judge_AStaleCheckWithAFreshInstallIsAWarning()
    {
        var result = UpdateRecencyRules.Judge(new UpdateRecency(Now.AddDays(-20), Now.AddDays(-5)), Now);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("hasn't checked", result.ResultText);
    }

    [Fact]
    public void BuildTables_ShowsBothEventsAndMarksTheStaleOne()
    {
        var table = Assert.Single(UpdateRecencyRules.BuildTables(new UpdateRecency(Now.AddDays(-1), Now.AddDays(-90)), Now));

        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[1].Emphasis);
        Assert.Equal("11 Sep 2026, 12:00", table.Rows[1].Cells[1]);
    }

    [Fact]
    public void BuildTables_NoRecordIsShownAsSuch()
    {
        var table = Assert.Single(UpdateRecencyRules.BuildTables(new UpdateRecency(null, null), Now));

        Assert.Equal("No record", table.Rows[0].Cells[1]);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[0].Emphasis);
    }

    [Fact]
    public void Describe_NeverMeansNoRecord() =>
        Assert.Contains("Last successful install: never", UpdateRecencyRules.Describe(new UpdateRecency(Now, null)));
}
