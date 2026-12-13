using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class StartConfigurationRulesTests
{
    private static StartConfiguration Configuration(
        bool fastStartup = false, bool safeModeNow = false, bool? safeModeNext = false, int daysSinceRestart = 1, bool? secureBoot = true) =>
        new(IsUefi: true, secureBoot, fastStartup, safeModeNow, safeModeNext, TimeSpan.FromDays(daysSinceRestart));

    [Fact]
    public void Judge_ANormalConfigurationIsAPass() =>
        Assert.Equal(CheckStatus.Pass, StartConfigurationRules.Judge(Configuration()).Status);

    [Fact]
    public void Judge_RunningInSafeModeIsBad()
    {
        var result = StartConfigurationRules.Judge(Configuration(safeModeNow: true));

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("Safe Mode right now", result.ResultText);
    }

    [Fact]
    public void Judge_SetToStartInSafeModeIsBad() =>
        Assert.Contains("every time", StartConfigurationRules.Judge(Configuration(safeModeNext: true)).ResultText);

    [Theory]
    [InlineData(6, CheckStatus.Pass)]
    [InlineData(7, CheckStatus.Warn)]
    [InlineData(40, CheckStatus.Warn)]
    public void Judge_FastStartupWithNoFullRestartForAWeekIsAWarning(int days, CheckStatus expected) =>
        Assert.Equal(expected, StartConfigurationRules.Judge(Configuration(fastStartup: true, daysSinceRestart: days)).Status);

    [Fact]
    public void Judge_LongUptimeWithFastStartupOffIsFine() =>
        Assert.Equal(CheckStatus.Pass, StartConfigurationRules.Judge(Configuration(fastStartup: false, daysSinceRestart: 90)).Status);

    [Fact]
    public void Judge_AnUnreadableSafeModeSettingIsSaidSoRatherThanAssumed() =>
        Assert.Contains("administrator rights", StartConfigurationRules.Judge(Configuration(safeModeNext: null)).ResultText);

    [Fact]
    public void BuildTables_ListsEverySettingAndMarksSafeMode()
    {
        var table = Assert.Single(StartConfigurationRules.BuildTables(Configuration(safeModeNow: true, secureBoot: null)));

        Assert.Equal("Not available on this PC", table.Rows.Single(row => row.Cells[0] == "Secure Boot").Cells[1]);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows.Single(row => row.Cells[0] == "Running in Safe Mode now").Emphasis);
    }

    [Theory]
    [InlineData(1, 1, "1 day, 1 hour")]
    [InlineData(3, 0, "3 days, 0 hours")]
    [InlineData(0, 2, "0 days, 2 hours")]
    public void BuildTables_TimeSinceARestartUsesSingularAndPluralWording(int days, int hours, string expected)
    {
        var configuration = Configuration() with { SinceFullRestart = new TimeSpan(days, hours, 0, 0) };

        var table = Assert.Single(StartConfigurationRules.BuildTables(configuration));

        Assert.Equal(expected, table.Rows.Single(row => row.Cells[0] == "Time since a full restart").Cells[1]);
    }

    [Theory]
    [InlineData("Windows Boot Loader\n---\nidentifier   {current}\nsafeboot                Minimal\n", true)]
    [InlineData("Windows Boot Loader\n---\nidentifier   {current}\ndevice  partition=C:\n", false)]
    [InlineData("", false)]
    public void IsSafeBootSet_FindsOnlyARealSafeBootLine(string output, bool expected) =>
        Assert.Equal(expected, StartConfigurationRules.IsSafeBootSet(output));

    private const string RepairLog =
        "Startup Repair diagnosis and repair log\r\n---------------------------\r\nLast successful boot time: 1/2/2026 (GMT)\r\nNumber of repair attempts: 2\r\n\r\n" +
        "Root cause found: \r\n---------------------------\r\nBoot critical file c:\\windows\\system32\\drivers\\vsock.sys is corrupt.\r\n\r\n" +
        "Repair action: File repair\r\nResult: Failed. Error code = 0x2\r\nTime taken = 15 ms\r\n";

    [Fact]
    public void ParseStartupRepairLog_ReadsAttemptsRootCauseAndOutcome()
    {
        var written = new DateTime(2026, 11, 3, 8, 0, 0);

        var log = StartConfigurationRules.ParseStartupRepairLog(RepairLog, written);

        Assert.NotNull(log);
        Assert.Equal(2, log.Attempts);
        Assert.Contains("vsock.sys is corrupt", log.RootCause);
        Assert.Equal("The repair did not work.", log.RepairOutcome);
        Assert.Equal(written, log.WrittenOn);
    }

    [Fact]
    public void ParseStartupRepairLog_TextThatIsNotARepairLogGivesNothing() =>
        Assert.Null(StartConfigurationRules.ParseStartupRepairLog("hello", DateTime.Now));

    [Fact]
    public void JudgeStartupRepair_NoLogIsAPass_ALogIsAWarningThatNamesTheCause()
    {
        Assert.Equal(CheckStatus.Pass, StartConfigurationRules.JudgeStartupRepair(null).Status);

        var warning = StartConfigurationRules.JudgeStartupRepair(StartConfigurationRules.ParseStartupRepairLog(RepairLog, new DateTime(2026, 11, 3)));

        Assert.Equal(CheckStatus.Warn, warning.Status);
        Assert.Contains("3 Nov 2026", warning.ResultText);
        Assert.Contains("vsock.sys", warning.ResultText);
    }

    [Fact]
    public void BuildStartupRepairTables_OnlyWhenThereIsALog()
    {
        Assert.Empty(StartConfigurationRules.BuildStartupRepairTables(null));
        Assert.Single(StartConfigurationRules.BuildStartupRepairTables(StartConfigurationRules.ParseStartupRepairLog(RepairLog, DateTime.Now)));
    }
}
