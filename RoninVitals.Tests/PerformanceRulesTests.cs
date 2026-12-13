using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class PerformanceRulesTests
{
    [Theory]
    [InlineData(0, CheckStatus.Pass)]
    [InlineData(6, CheckStatus.Pass)]
    [InlineData(7, CheckStatus.Warn)]
    [InlineData(20, CheckStatus.Warn)]
    [InlineData(21, CheckStatus.Bad)]
    [InlineData(90, CheckStatus.Bad)]
    public void JudgeTimeSinceRestart_UsesSevenAndTwentyOneDayThresholds(int days, CheckStatus expected) =>
        Assert.Equal(expected, PerformanceRules.JudgeTimeSinceRestart(TimeSpan.FromDays(days)).Status);

    [Fact]
    public void JudgeTimeSinceRestart_SaysHowLong() =>
        Assert.Contains("12 days", PerformanceRules.JudgeTimeSinceRestart(TimeSpan.FromDays(12.5)).ResultText);

    [Fact]
    public void Memory_NormalUsageWithPlentyInstalled_Passes()
    {
        var result = PerformanceRules.JudgeMemory(percentUsed: 50, usableGigabytes: 15.8);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Equal("RAM usage is normal (50%).", result.ResultText);
    }

    [Theory]
    [InlineData(80, CheckStatus.Warn)]
    [InlineData(91, CheckStatus.Warn)]
    [InlineData(92, CheckStatus.Bad)]
    public void Memory_HighUsage_StillWarnsOrFails(uint percent, CheckStatus expected) =>
        Assert.Equal(expected, PerformanceRules.JudgeMemory(percent, usableGigabytes: 31.8).Status);

    [Fact]
    public void Memory_ANormalReadingOnATinyInstall_IsStillAWarning()
    {
        var result = PerformanceRules.JudgeMemory(percentUsed: 70, usableGigabytes: 3.8);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("about 4 GB", result.ResultText);
    }

    [Fact]
    public void Memory_AnEightGigabytePc_IsNotFlaggedForItsSize() =>
        Assert.Equal(CheckStatus.Pass, PerformanceRules.JudgeMemory(percentUsed: 60, usableGigabytes: 7.4).Status);

    [Fact]
    public void Memory_HighUsageOnASmallInstall_SaysMoreMemoryWouldHelp()
    {
        var result = PerformanceRules.JudgeMemory(percentUsed: 85, usableGigabytes: 3.8);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("about 4 GB", result.ResultText);
    }

    [Fact]
    public void Disk_NoReadings_AreNotChecked() =>
        Assert.Equal(CheckStatus.NotChecked, PerformanceRules.JudgeDiskActivity([]).Status);

    [Theory]
    [InlineData(10, CheckStatus.Pass)]
    [InlineData(79, CheckStatus.Pass)]
    [InlineData(80, CheckStatus.Warn)]
    [InlineData(94, CheckStatus.Warn)]
    [InlineData(95, CheckStatus.Bad)]
    public void Disk_TheBusiestDriveDecidesTheStatus(double busiest, CheckStatus expected) =>
        Assert.Equal(expected, PerformanceRules.JudgeDiskActivity([new("0 C:", 5), new("1 D:", busiest)]).Status);

    [Fact]
    public void Disk_AHighReadingNamesTheBusyDrive_WhenThereIsMoreThanOne()
    {
        var result = PerformanceRules.JudgeDiskActivity([new("0 C:", 5), new("1 D:", 97)]);

        Assert.Contains("97%", result.ResultText);
        Assert.Contains("1 D:", result.ResultText);
    }

    [Fact]
    public void Disk_ASingleDriveIsNotNamed() =>
        Assert.DoesNotContain("on disk", PerformanceRules.JudgeDiskActivity([new("0 C:", 90)]).ResultText);

    private static readonly DriveInventoryEntry SolidState = new("Samsung SSD 980", DriveMediaType.Ssd, ["C:"]);
    private static readonly DriveInventoryEntry HardDrive = new("WDC Blue 1TB", DriveMediaType.Hdd, ["D:", "E:"]);

    [Fact]
    public void SystemDrive_OnASolidStateDrive_Passes()
    {
        var result = PerformanceRules.JudgeSystemDrive("C:", [SolidState, HardDrive]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("Samsung SSD 980", result.ResultText);
    }

    [Fact]
    public void SystemDrive_OnAHardDrive_WarnsAndNamesIt()
    {
        var result = PerformanceRules.JudgeSystemDrive("e:", [SolidState, HardDrive]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("WDC Blue 1TB", result.ResultText);
    }

    [Fact]
    public void SystemDrive_OfAnUnknownType_IsNotBlamed()
    {
        var result = PerformanceRules.JudgeSystemDrive("C:", [new("Some NVMe", DriveMediaType.Unspecified, ["C:"])]);

        Assert.Equal(CheckStatus.NotChecked, result.Status);
        Assert.Contains("Some NVMe", result.ResultText);
    }

    [Fact]
    public void SystemDrive_NotFoundInTheInventory_SaysItCouldntTell()
    {
        Assert.Equal(CheckStatus.NotChecked, PerformanceRules.JudgeSystemDrive("C:", [HardDrive]).Status);
        Assert.Equal(CheckStatus.NotChecked, PerformanceRules.JudgeSystemDrive("C:", []).Status);
    }
}
