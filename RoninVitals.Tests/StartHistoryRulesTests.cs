using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class StartHistoryRulesTests
{
    private static readonly DateTime Noon = new(2026, 12, 5, 12, 0, 0);

    private static List<DateTime> StartsAt(params int[] minutesAfterNoon) =>
        minutesAfterNoon.Select(minutes => Noon.AddMinutes(minutes)).ToList();

    [Fact]
    public void Judge_NoStartsIsAPassThatSaysWhy() =>
        Assert.Contains("running since before then", StartHistoryRules.Judge([]).ResultText);

    [Fact]
    public void Judge_StartsSpreadOutAreAPass()
    {
        var result = StartHistoryRules.Judge([Noon, Noon.AddDays(2), Noon.AddDays(5)]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("3 full starts", result.ResultText);
    }

    [Fact]
    public void Judge_FourStartsInAnHourLooksLikeARestartLoop()
    {
        var result = StartHistoryRules.Judge(StartsAt(0, 15, 30, 45));

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("4 times within an hour on 5 Dec", result.ResultText);
    }

    [Fact]
    public void Judge_ThreeStartsInAnHourIsRoutineAfterAnInstall() =>
        Assert.Equal(CheckStatus.Pass, StartHistoryRules.Judge(StartsAt(0, 20, 40)).Status);

    [Fact]
    public void Judge_SixStartsInAnHourIsABadLoop() =>
        Assert.Equal(CheckStatus.Bad, StartHistoryRules.Judge(StartsAt(0, 5, 10, 15, 20, 25)).Status);

    [Fact]
    public void Judge_StartsJustOverAnHourApartAreNotALoop() =>
        Assert.Equal(CheckStatus.Pass, StartHistoryRules.Judge(StartsAt(0, 61, 122)).Status);

    [Fact]
    public void FindBusiestHour_ReturnsTheDenserHourAndWhenItBegan()
    {
        var busiest = StartHistoryRules.FindBusiestHour(StartsAt(0, 300, 310, 320, 330));

        Assert.Equal(4, busiest.Count);
        Assert.Equal(Noon.AddMinutes(300), busiest.Began);
    }

    [Fact]
    public void BuildTables_ShowsNewestFirstAndMarksQuickRestarts()
    {
        var table = Assert.Single(StartHistoryRules.BuildTables(StartsAt(0, 30, 3000)));

        Assert.Equal("Earliest in this list", table.Rows[^1].Cells[1]);
        Assert.Equal("2 days", table.Rows[0].Cells[1]);
        Assert.Equal("30 minutes", table.Rows[1].Cells[1]);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[1].Emphasis);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[0].Emphasis);
    }

    [Fact]
    public void BuildQuery_AsksForKernelGeneralEventTwelve() =>
        Assert.Contains("Kernel-General", StartHistoryRules.BuildQuery());
}
