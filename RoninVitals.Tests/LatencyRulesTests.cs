using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.Tests;

public class LatencyRulesTests
{
    private static LatencyReading Reading(string target, params long[] roundTrips) => new(target, 10, roundTrips);

    private static LatencyReading Steady(string target, long milliseconds) =>
        Reading(target, Enumerable.Repeat(milliseconds, 10).ToArray());

    // ── What a run of pings tells ────────────────────────────────────────────

    [Fact]
    public void Reading_WorksOutLossAverageAndSwing()
    {
        var reading = Reading("Test", 10, 20, 10, 20);

        Assert.Equal(6, reading.Lost);
        Assert.Equal(15, reading.Average);
        Assert.Equal(10, reading.Fastest);
        Assert.Equal(20, reading.Slowest);
        Assert.Equal(10, reading.Jitter);
    }

    [Fact]
    public void Reading_NoRepliesReadsAsZeroRatherThanThrowing()
    {
        var reading = Reading("Test");

        Assert.Equal(0, reading.Average);
        Assert.Equal(0, reading.Jitter);
        Assert.Equal(10, reading.Lost);
    }

    // ── Response time ────────────────────────────────────────────────────────

    [Fact]
    public void JudgeResponseTime_FastAndSteadyIsFine()
    {
        var result = LatencyRules.JudgeResponseTime(Steady("Your router", 2), Steady("The internet", 25), isWireless: false);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("25 ms", result.ResultText);
    }

    [Fact]
    public void JudgeResponseTime_NoRepliesFromTheInternetIsSaidPlainly()
    {
        var result = LatencyRules.JudgeResponseTime(Steady("Your router", 2), Reading("The internet"), isWireless: false);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("No replies", result.ResultText);
    }

    [Fact]
    public void JudgeResponseTime_ASlowInternetBehindAFastRouterBlamesTheFarSide()
    {
        var result = LatencyRules.JudgeResponseTime(Steady("Your router", 2), Steady("The internet", 130), isWireless: false);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("beyond your router", result.ResultText);
    }

    [Fact]
    public void JudgeResponseTime_AVerySlowInternetIsAProblem() =>
        Assert.Equal(CheckStatus.Bad, LatencyRules.JudgeResponseTime(Steady("Your router", 2), Steady("The internet", 300), isWireless: false).Status);

    [Fact]
    public void JudgeResponseTime_ASlowRouterBlamesTheLinkToIt()
    {
        var result = LatencyRules.JudgeResponseTime(Steady("Your router", 60), Steady("The internet", 90), isWireless: true);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("between this PC and the router", result.ResultText);
    }

    [Theory]
    [InlineData(20, false, CheckStatus.Warn)]
    [InlineData(20, true, CheckStatus.Pass)]
    [InlineData(10, false, CheckStatus.Pass)]
    public void JudgeResponseTime_ARouterIsHeldToAStricterStandardOnACable(long routerMilliseconds, bool isWireless, CheckStatus expected) =>
        Assert.Equal(expected, LatencyRules.JudgeResponseTime(Steady("Your router", routerMilliseconds), Steady("The internet", 30), isWireless).Status);

    [Fact]
    public void JudgeResponseTime_AGoodAverageWithAWildSwingIsWarnedAbout()
    {
        var choppy = Reading("The internet", 10, 80, 10, 90, 10);

        var result = LatencyRules.JudgeResponseTime(Steady("Your router", 2), choppy, isWireless: false);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("choppy", result.ResultText);
    }

    [Fact]
    public void JudgeResponseTime_ARouterThatAnswersInUnderAMillisecondIsNotShownAsZero()
    {
        var result = LatencyRules.JudgeResponseTime(Steady("Your router", 0), Steady("The internet", 20), isWireless: false);

        Assert.Contains("your router: under 1 ms", result.ResultText);
        Assert.Equal("under 1 ms", Assert.Single(LatencyRules.BuildTables([Steady("Your router", 0)])).Rows[0].Cells[3]);
    }

    [Fact]
    public void JudgeResponseTime_NoRouterReadingStillJudgesTheInternet()
    {
        var result = LatencyRules.JudgeResponseTime(new LatencyReading("Your router", 0, []), Steady("The internet", 25), isWireless: false);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.DoesNotContain("your router:", result.ResultText);
    }

    [Fact]
    public void BuildTables_OneRowPerTargetWithLossHighlighted()
    {
        var table = Assert.Single(LatencyRules.BuildTables([Steady("Your router", 2), Reading("The internet", 20, 30)]));

        Assert.Equal(["Your router", "10 of 10", "2 ms", "2 ms", "2 ms", "0 ms"], table.Rows[0].Cells);
        Assert.Equal("2 of 10", table.Rows[1].Cells[1]);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[1].Emphasis);
    }

    // ── Upload ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(20, CheckStatus.Pass)]
    [InlineData(5, CheckStatus.Pass)]
    [InlineData(2.5, CheckStatus.Warn)]
    [InlineData(0.4, CheckStatus.Bad)]
    public void JudgeUpload_FastEnoughForACallIsFineAndTooSlowIsAProblem(double megabits, CheckStatus expected) =>
        Assert.Equal(expected, LatencyRules.JudgeUpload(megabits).Status);

    // ── Packet size ──────────────────────────────────────────────────────────

    [Fact]
    public void FindLargestPayload_AFullSizePathNeedsOnlyOneTry()
    {
        var tries = 0;

        var largest = LatencyRules.FindLargestPayload(_ => { tries++; return true; }, smallest: 576, largest: 1472);

        Assert.Equal(1472, largest);
        Assert.Equal(1, tries);
    }

    [Theory]
    [InlineData(1372)]
    [InlineData(1464)]
    [InlineData(600)]
    public void FindLargestPayload_FindsTheExactLimitWithFewTries(int limit)
    {
        var tries = 0;

        var largest = LatencyRules.FindLargestPayload(payload => { tries++; return payload <= limit; }, smallest: 576, largest: 1472);

        Assert.Equal(limit, largest);
        Assert.InRange(tries, 1, 14);
    }

    [Fact]
    public void FindLargestPayload_NothingGettingThroughGivesZero() =>
        Assert.Equal(0, LatencyRules.FindLargestPayload(_ => false, smallest: 576, largest: 1472));

    [Fact]
    public void JudgePathSize_FullSizePacketsAreFine()
    {
        var result = LatencyRules.JudgePathSize(1472, plainPingWorks: true);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("1500 bytes", result.ResultText);
    }

    [Fact]
    public void JudgePathSize_ALittleUnderIsNormalForDslAndVpns()
    {
        var result = LatencyRules.JudgePathSize(1450, plainPingWorks: true);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("1478 bytes", result.ResultText);
    }

    [Theory]
    [InlineData(1300, CheckStatus.Warn)]
    [InlineData(1000, CheckStatus.Bad)]
    public void JudgePathSize_MuchSmallerPacketsCauseTroubleOnSomeSites(int payload, CheckStatus expected) =>
        Assert.Equal(expected, LatencyRules.JudgePathSize(payload, plainPingWorks: true).Status);

    [Fact]
    public void JudgePathSize_NoReplyAtAnySizeIsSaidPlainlyNotBlamedOnTheConnection()
    {
        Assert.Equal(CheckStatus.Warn, LatencyRules.JudgePathSize(0, plainPingWorks: true).Status);
        Assert.Equal(CheckStatus.Warn, LatencyRules.JudgePathSize(0, plainPingWorks: false).Status);
    }

    [Fact]
    public void BuildPathSizeTables_ShowsThePacketNotThePayload() =>
        Assert.Equal("1478 bytes", Assert.Single(LatencyRules.BuildPathSizeTables(1450)).Rows[0].Cells[1]);
}
