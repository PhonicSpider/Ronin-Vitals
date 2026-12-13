using System.ServiceProcess;
using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;
using static RoninVitals.Services.WebAccessRules;

namespace RoninVitals.Tests;

public class UpdateTablesTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 18, 0, 0);

    [Fact]
    public void BuildServiceTables_GivesEachServiceItsEverydayNameAndMarksADisabledOne()
    {
        var table = Assert.Single(UpdateRules.BuildServiceTables([
            new ServiceState("wuauserv", ServiceControllerStatus.Stopped, ServiceStartMode.Manual),
            new ServiceState("bits", ServiceControllerStatus.Running, ServiceStartMode.Disabled)]));

        Assert.Equal("Windows Update", table.Rows[0].Cells[0]);
        Assert.Equal("Stopped", table.Rows[0].Cells[2]);
        Assert.Equal("Manual", table.Rows[0].Cells[3]);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[1].Emphasis);
        Assert.Empty(UpdateRules.BuildServiceTables([]));
    }

    [Fact]
    public void BuildFailureTables_ShowsARepeatedFailureOnceWithACount()
    {
        var failures = new[]
        {
            new UpdateFailure("0x80070002", "2026-11 Cumulative Update", Now.AddDays(-3)),
            new UpdateFailure("0x80070002", "2026-11 Cumulative Update", Now.AddDays(-1)),
            new UpdateFailure("0x80070BC9", "Some driver", Now.AddDays(-2)),
        };

        var table = Assert.Single(UpdateRules.BuildFailureTables(failures));

        Assert.Equal(2, table.Rows.Count);
        Assert.Equal("2026-11 Cumulative Update", table.Rows[0].Cells[0]);
        Assert.Equal("2", table.Rows[0].Cells[3]);
        Assert.Equal("8 Dec 2026, 18:00", table.Rows[0].Cells[4]);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[0].Emphasis);
    }

    [Fact]
    public void BuildFailureTables_ExplainsAKnownCodeAndAdmitsAnUnknownOne()
    {
        var table = Assert.Single(UpdateRules.BuildFailureTables([new UpdateFailure("0x80070002", "a"), new UpdateFailure("0x80070BC9", "b")]));

        Assert.StartsWith("A file Windows needed was missing", table.Rows.Single(row => row.Cells[1] == "0x80070002").Cells[2]);
        Assert.Equal("Not a code Vitals can explain", table.Rows.Single(row => row.Cells[1] == "0x80070BC9").Cells[2]);
        Assert.Equal("Not recorded", table.Rows[0].Cells[4]);
        Assert.Empty(UpdateRules.BuildFailureTables([]));
    }

    [Theory]
    [InlineData("2026-11 Cumulative Update for Windows 11 Version 25H2 for x64-based Systems (KB5068861)", "Security update")]
    [InlineData("Security Intelligence Update for Microsoft Defender Antivirus", "Security update")]
    [InlineData("Windows 11, version 26H1", "Feature update")]
    [InlineData("Definition Update for Windows Defender", "Virus definitions")]
    [InlineData("NVIDIA - Display - 32.0.15.7602", "Other update")]
    [InlineData("Intel Driver Update", "Driver")]
    [InlineData("2026-10 Update for .NET Framework 3.5", ".NET update")]
    public void ClassifyUpdate_NamesTheKindFromTheTitle(string title, string expected) =>
        Assert.Equal(expected, UpdateRules.ClassifyUpdate(title));

    [Fact]
    public void BuildPendingTables_MarksSecurityUpdatesNotable()
    {
        var table = Assert.Single(UpdateRules.BuildPendingTables(["2026-11 Cumulative Update for Windows 11", "Intel Driver Update"]));

        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[0].Emphasis);
        Assert.Equal("Driver", table.Rows[1].Cells[1]);
        Assert.Empty(UpdateRules.BuildPendingTables([]));
    }

    [Fact]
    public void BuildRestartTables_ListsEachReasonAndAMutedRoutineLine()
    {
        var table = Assert.Single(UpdateRules.BuildRestartTables(["a Windows update"], routineFileReplacements: true));

        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Muted, table.Rows[1].Emphasis);
        Assert.Empty(UpdateRules.BuildRestartTables([], routineFileReplacements: false));
    }

    [Theory]
    [InlineData(5, "Not enough", ReportRowEmphasis.Notable)]
    [InlineData(15, "Tight", ReportRowEmphasis.Notable)]
    [InlineData(60, "Plenty", ReportRowEmphasis.Normal)]
    public void BuildSpaceTables_JudgesTheFreeSpace(double freeGigabytes, string expected, ReportRowEmphasis emphasis)
    {
        var row = Assert.Single(Assert.Single(UpdateRules.BuildSpaceTables("C:\\", freeGigabytes, 500)).Rows);

        Assert.Equal(expected, row.Cells[4]);
        Assert.Equal(emphasis, row.Emphasis);
    }

    private static SiteResult Result(string name, SiteOutcome outcome = SiteOutcome.Loaded, string detail = "HTTP 200") => new(name, "Updates", outcome, 120, detail);

    [Fact]
    public void JudgeServers_AllAnsweringIsAPass() =>
        Assert.Equal(CheckStatus.Pass, UpdateRules.JudgeServers([Result("a"), Result("b")]).Status);

    [Fact]
    public void JudgeServers_NoneAnsweringIsBadAndBlamesThisSide()
    {
        var result = UpdateRules.JudgeServers([Result("a", SiteOutcome.DnsFailed, "DNS lookup failed"), Result("b", SiteOutcome.TimedOut, "timed out")]);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("proxy", result.ResultText);
    }

    [Fact]
    public void JudgeServers_SomeAnsweringNamesTheOnesThatDidNot()
    {
        var result = UpdateRules.JudgeServers([Result("Update service", SiteOutcome.TlsFailed, "secure connection (TLS) failed"), Result("b")]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("Update service", result.ResultText);
    }

    [Fact]
    public void JudgeServers_NothingTestedIsNotChecked() =>
        Assert.Equal(CheckStatus.NotChecked, UpdateRules.JudgeServers([]).Status);

    [Fact]
    public void BuildServerTables_ShowsThePurposeAndTheTimeOrTheReason()
    {
        var servers = new[] { new UpdateServer("a", "Downloads files.", "http://a"), new UpdateServer("b", "Finds updates.", "http://b") };

        var table = Assert.Single(UpdateRules.BuildServerTables(servers, [Result("a"), Result("b", SiteOutcome.TimedOut, "timed out")]));

        Assert.Equal("Downloads files.", table.Rows[0].Cells[1]);
        Assert.Equal("120 ms", table.Rows[0].Cells[3]);
        Assert.Equal("timed out", table.Rows[1].Cells[3]);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[1].Emphasis);
    }
}
