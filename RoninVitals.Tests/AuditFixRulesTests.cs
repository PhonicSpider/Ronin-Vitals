using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>Cases where a check used to report a verdict it had no evidence for.</summary>
public class AuditFixRulesTests
{
    private static DriveInventoryEntry Disk(DriveMediaType type, params string[] letters) => new("Disk", type, letters, 0);

    [Fact]
    public void NoGraphicsReader_IsNotCheckedRatherThanPassed() =>
        Assert.Equal(CheckStatus.NotChecked, GpuRules.NoReadingTool().Status);

    [Fact]
    public void Fragmentation_NoDriveList_IsNotChecked() =>
        Assert.Equal(CheckStatus.NotChecked, DriveFragmentationService.ExplainNothingToAnalyze([])!.Status);

    [Fact]
    public void Fragmentation_UnknownDriveType_IsNotCalledSolidState()
    {
        var result = DriveFragmentationService.ExplainNothingToAnalyze([Disk(DriveMediaType.Ssd, "C:"), Disk(DriveMediaType.Unspecified, "E:")])!;

        Assert.Equal(CheckStatus.NotChecked, result.Status);
        Assert.Contains("E:", result.ResultText);
    }

    [Fact]
    public void Fragmentation_AllSolidState_Passes() =>
        Assert.Equal(CheckStatus.Pass, DriveFragmentationService.ExplainNothingToAnalyze([Disk(DriveMediaType.Ssd, "C:")])!.Status);

    [Fact]
    public void Fragmentation_HardDriveWithALetter_GoesOnToAnalyze() =>
        Assert.Null(DriveFragmentationService.ExplainNothingToAnalyze([Disk(DriveMediaType.Hdd, "D:")]));

    [Fact]
    public void Internet_PingBlockedButConnectionWorks_Passes()
    {
        var result = ReachabilityRules.JudgeInternet(pingMilliseconds: null, connectWorked: true);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("ping", result.ResultText);
    }

    [Fact]
    public void Internet_NothingAnswers_IsBad() =>
        Assert.Equal(CheckStatus.Bad, ReachabilityRules.JudgeInternet(null, connectWorked: false).Status);

    [Fact]
    public void Router_IgnoresPingWhileInternetWorks_Passes() =>
        Assert.Equal(CheckStatus.Pass, ReachabilityRules.JudgeRouter(null, internetWorks: true).Status);

    [Fact]
    public void Router_SilentAndNoInternet_IsBad() =>
        Assert.Equal(CheckStatus.Bad, ReachabilityRules.JudgeRouter(null, internetWorks: false).Status);

    [Fact]
    public void PacketLoss_EveryPingLostButConnectionWorks_IsNotChecked() =>
        Assert.Equal(CheckStatus.NotChecked, ReachabilityRules.JudgePacketLoss(sent: 4, received: 0, connectWorked: true).Status);

    [Theory]
    [InlineData(4, CheckStatus.Pass)]
    [InlineData(3, CheckStatus.Warn)]
    [InlineData(2, CheckStatus.Bad)]
    public void PacketLoss_PartialReplies_AreStillJudged(int received, CheckStatus expected) =>
        Assert.Equal(expected, ReachabilityRules.JudgePacketLoss(4, received, connectWorked: true).Status);

    [Fact]
    public void UnderLoad_NothingDownloaded_IsNotChecked() =>
        Assert.Equal(CheckStatus.NotChecked, LatencyRules.JudgeUnderLoad(20, 21, bytesDownloaded: 0).Status);

    [Theory]
    [InlineData(40, CheckStatus.Pass)]
    [InlineData(100, CheckStatus.Warn)]
    [InlineData(300, CheckStatus.Bad)]
    public void UnderLoad_WithRealLoad_JudgesTheRise(long loaded, CheckStatus expected) =>
        Assert.Equal(expected, LatencyRules.JudgeUnderLoad(20, loaded, bytesDownloaded: 5_000_000).Status);

    [Theory]
    [InlineData(0.5, CheckStatus.Pass)]
    [InlineData(2.0, CheckStatus.Pass)]
    [InlineData(8.0, CheckStatus.Warn)]
    public void LeftoverUpdateFiles_SizeAloneIsNeverCalledBroken(double gigabytes, CheckStatus expected) =>
        Assert.Equal(expected, UpdateRules.JudgeLeftoverFiles(gigabytes).Status);
}
