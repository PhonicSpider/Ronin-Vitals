using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class BootRulesTests
{
    [Fact]
    public void JudgeBootTimes_NoDataIsNotCheckedAndSaysNothingWasMeasured()
    {
        var result = BootRules.JudgeBootTimes([]);

        Assert.Equal(CheckStatus.NotChecked, result.Status);
        Assert.Contains("isn't recording", result.ResultText);
    }

    [Theory]
    [InlineData(25, CheckStatus.Pass)]
    [InlineData(59, CheckStatus.Pass)]
    [InlineData(60, CheckStatus.Warn)]
    [InlineData(119, CheckStatus.Warn)]
    [InlineData(120, CheckStatus.Bad)]
    public void JudgeBootTimes_UsesTheAverageAgainstSixtyAndOneTwentySeconds(double seconds, CheckStatus expected) =>
        Assert.Equal(expected, BootRules.JudgeBootTimes([seconds, seconds]).Status);

    [Fact]
    public void JudgeBootTimes_AveragesSeveralBoots() =>
        Assert.Contains("40 seconds", BootRules.JudgeBootTimes([20, 60]).ResultText);

    [Fact]
    public void JudgeShutdowns_CleanIsAPass() =>
        Assert.Equal(CheckStatus.Pass, BootRules.JudgeShutdowns(0, []).Status);

    [Theory]
    [InlineData(1, CheckStatus.Warn)]
    [InlineData(2, CheckStatus.Warn)]
    [InlineData(3, CheckStatus.Bad)]
    public void JudgeShutdowns_RepeatedUnexpectedShutdownsAreAProblem(int count, CheckStatus expected) =>
        Assert.Equal(expected, BootRules.JudgeShutdowns(count, []).Status);

    [Fact]
    public void JudgeShutdowns_ABlueScreenIsAlwaysAProblemAndShowsTheStopCode()
    {
        var result = BootRules.JudgeShutdowns(1, ["0x0000009f"]);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("0x0000009f", result.ResultText);
    }

    [Fact]
    public void JudgeShutdowns_ABlueScreenWithAKnownCodeIsNamedAndExplained()
    {
        var result = BootRules.JudgeShutdowns(0, ["0x0000009f"]);

        Assert.Contains("0x0000009f (DRIVER_POWER_STATE_FAILURE)", result.ResultText);
        Assert.Contains("sleep", result.ResultText);
    }

    [Fact]
    public void JudgeShutdowns_AnUnknownCodeIsStillShownAsIs() =>
        Assert.Contains("stop code 0x0000ffff).", BootRules.JudgeShutdowns(0, ["0x0000ffff"]).ResultText);

    [Fact]
    public void BuildShutdownTables_ListsEachUnexpectedShutdownNewestFirst()
    {
        var table = Assert.Single(BootRules.BuildShutdownTables([new DateTime(2026, 12, 1, 8, 0, 0), new DateTime(2026, 12, 5, 9, 30, 0)]));

        Assert.Equal("5 Dec 2026, 09:30", table.Rows[0].Cells[0]);
        Assert.Empty(BootRules.BuildShutdownTables([]));
    }

    [Fact]
    public void BuildBootTimeTables_JudgesEachStartUp()
    {
        var table = Assert.Single(BootRules.BuildBootTimeTables([
            new BootTimeReading(new DateTime(2026, 12, 1, 8, 0, 0), 30),
            new BootTimeReading(new DateTime(2026, 12, 2, 8, 0, 0), 75),
            new BootTimeReading(new DateTime(2026, 12, 3, 8, 0, 0), 130)]));

        Assert.Equal(["Very slow", "Slow", "Healthy"], table.Rows.Select(row => row.Cells[2]));
        Assert.Equal("130 seconds", table.Rows[0].Cells[1]);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[2].Emphasis);
        Assert.Empty(BootRules.BuildBootTimeTables([]));
    }

    [Theory]
    [InlineData(101, "Program")]
    [InlineData(102, "Driver")]
    [InlineData(103, "Service")]
    [InlineData(100, null)]
    public void ClassifySlowdown_NamesTheKindFromTheEventId(int eventId, string? expected) =>
        Assert.Equal(expected, BootRules.ClassifySlowdown(eventId));

    [Fact]
    public void ToSlowdown_PrefersTheFriendlyNameAndConvertsMillisecondsToSeconds()
    {
        var data = new Dictionary<string, string> { ["Name"] = "chat.exe", ["FriendlyName"] = "Chat Launcher", ["DegradationTime"] = "12500" };

        var slowdown = BootRules.ToSlowdown(101, data);

        Assert.Equal(new StartupSlowdown("Program", "Chat Launcher", 12.5), slowdown);
    }

    [Fact]
    public void ToSlowdown_FallsBackToTheNameAndIgnoresEntriesWithNoName()
    {
        Assert.Equal("chat.exe", BootRules.ToSlowdown(103, new Dictionary<string, string> { ["Name"] = "chat.exe" })?.Name);
        Assert.Null(BootRules.ToSlowdown(103, new Dictionary<string, string>()));
        Assert.Null(BootRules.ToSlowdown(100, new Dictionary<string, string> { ["Name"] = "x" }));
    }

    [Fact]
    public void BuildSlowdownTables_AveragesRepeatsAndShowsTheWorstFirst()
    {
        var table = Assert.Single(BootRules.BuildSlowdownTables([
            new StartupSlowdown("Program", "Chat", 10), new StartupSlowdown("Program", "Chat", 20),
            new StartupSlowdown("Driver", "Audio", 2)]));

        Assert.Equal("Chat", table.Rows[0].Cells[0]);
        Assert.Equal("15 seconds", table.Rows[0].Cells[2]);
        Assert.Equal("2", table.Rows[0].Cells[3]);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[1].Emphasis);
        Assert.Empty(BootRules.BuildSlowdownTables([]));
    }

    [Theory]
    [InlineData("0x0000009F (0xffffa80, 0x2, 0x3, 0x4)", "0x0000009f")]
    [InlineData("The bugcheck was: 0x00000133.", "0x00000133")]
    [InlineData("no code here", null)]
    public void ExtractStopCode_FindsTheHexCode(string text, string? expected) =>
        Assert.Equal(expected, BootRules.ExtractStopCode(text));

    [Theory]
    [InlineData("<WinreLocation path=\"\\Recovery\\WindowsRE\" />\r\n  <InstallState state=\"1\"/>\r\n  <OsInstallAvailable state=\"0\"/>", CheckStatus.Pass)]
    [InlineData("<InstallState state=\"0\"/>", CheckStatus.Warn)]
    [InlineData("<OsInstallAvailable state=\"1\"/>", CheckStatus.NotChecked)]
    [InlineData("", CheckStatus.NotChecked)]
    public void JudgeRecoveryEnvironment_ReadsInstallState(string xml, CheckStatus expected) =>
        Assert.Equal(expected, BootRules.JudgeRecoveryEnvironment(xml).Status);

    [Theory]
    [InlineData("Volume - C: is NOT Dirty", DirtyState.Clean)]
    [InlineData("Volume - C: is Dirty", DirtyState.Dirty)]
    [InlineData("Error:  Access is denied.", DirtyState.Unknown)]
    [InlineData("", DirtyState.Unknown)]
    public void InterpretDirtyQuery_DistinguishesDirtyFromNotDirty(string output, DirtyState expected) =>
        Assert.Equal(expected, BootRules.InterpretDirtyQuery(output));

    [Fact]
    public void JudgeDirtyDrives_ADirtyDriveIsNamed_AllUnknownIsNotChecked_CleanIsAPass()
    {
        var dirty = BootRules.JudgeDirtyDrives([("C:", DirtyState.Clean), ("D:", DirtyState.Dirty)]);
        Assert.Equal(CheckStatus.Bad, dirty.Status);
        Assert.Contains("D:", dirty.ResultText);

        Assert.Equal(CheckStatus.NotChecked, BootRules.JudgeDirtyDrives([("C:", DirtyState.Unknown)]).Status);
        Assert.Equal(CheckStatus.NotChecked, BootRules.JudgeDirtyDrives([]).Status);
        Assert.Equal(CheckStatus.Pass, BootRules.JudgeDirtyDrives([("C:", DirtyState.Clean), ("D:", DirtyState.Unknown)]).Status);
    }

    [Fact]
    public void JudgeBootReadings_RecentReadingsAreJudgedLikeAnyOther()
    {
        var now = new DateTime(2026, 12, 10);
        var result = BootRules.JudgeBootReadings([new BootTimeReading(now.AddDays(-2), 90), new BootTimeReading(now.AddDays(-5), 100)], now);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("95 seconds", result.ResultText);
    }

    [Fact]
    public void JudgeBootReadings_OldReadingsAreHistoryNotACurrentJudgement()
    {
        var now = new DateTime(2026, 12, 10);
        var result = BootRules.JudgeBootReadings([new BootTimeReading(new DateTime(2025, 7, 17), 150)], now);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("hasn't timed a start-up since 17 Jul 2025", result.ResultText);
        Assert.Contains("took 150 seconds", result.ResultText);
    }

    [Fact]
    public void JudgeBootReadings_NoReadingsSaysWindowsIsntRecording() =>
        Assert.Contains("isn't recording", BootRules.JudgeBootReadings([], new DateTime(2026, 12, 10)).ResultText);
}
