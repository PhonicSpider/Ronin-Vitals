using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class UpdatePolicyRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 9, 0, 0);

    [Theory]
    [InlineData("NoAutoUpdate", 1, UpdateSettingImpact.Blocks)]
    [InlineData("DisableWindowsUpdateAccess", 1, UpdateSettingImpact.Blocks)]
    [InlineData("DoNotConnectToWindowsUpdateInternetLocations", 1, UpdateSettingImpact.Blocks)]
    [InlineData("AUOptions", 1, UpdateSettingImpact.Blocks)]
    [InlineData("SetDisableUXWUAccess", 1, UpdateSettingImpact.Delays)]
    [InlineData("DeferFeatureUpdatesPeriodInDays", 30, UpdateSettingImpact.Delays)]
    [InlineData("DeferQualityUpdatesPeriodInDays", 7, UpdateSettingImpact.Delays)]
    public void ToPolicySetting_RecognisesTheSettingsThatChangeUpdates(string name, int value, UpdateSettingImpact expected) =>
        Assert.Equal(expected, UpdatePolicyRules.ToPolicySetting(name, value)?.Impact);

    [Theory]
    [InlineData("NoAutoUpdate", 0)]
    [InlineData("DisableWindowsUpdateAccess", 0)]
    [InlineData("AUOptions", 4)]
    [InlineData("DeferFeatureUpdatesPeriodInDays", 0)]
    [InlineData("SomethingElse", 1)]
    public void ToPolicySetting_ASettingThatIsOffOrUnknownIsNotReported(string name, int value) =>
        Assert.Null(UpdatePolicyRules.ToPolicySetting(name, value));

    [Fact]
    public void ToPolicySetting_ASettingThatIsMissingIsNotReported() =>
        Assert.Null(UpdatePolicyRules.ToPolicySetting("NoAutoUpdate", null));

    [Fact]
    public void ToPolicySetting_AnUpdateServerIsAnUpdateRedirect()
    {
        var setting = UpdatePolicyRules.ToPolicySetting("WUServer", "http://wsus.example.internal");

        Assert.Equal(UpdateSettingImpact.Redirects, setting?.Impact);
        Assert.Contains("wsus.example.internal", setting?.Meaning);
    }

    [Fact]
    public void ToPolicySetting_ALockedVersionNamesTheVersion() =>
        Assert.Contains("23H2", UpdatePolicyRules.ToPolicySetting("TargetReleaseVersionInfo", "23H2")?.Meaning);

    [Fact]
    public void ToPauseSetting_APauseStillAheadIsReportedWithItsDate()
    {
        var setting = UpdatePolicyRules.ToPauseSetting("PauseUpdatesExpiryTime", "2026-12-20T12:00:00Z", Now);

        Assert.Equal("Updates paused", setting?.Name);
        Assert.Equal("Until 20 Dec 2026", setting?.Value);
        Assert.Equal(UpdateSettingImpact.Delays, setting?.Impact);
    }

    [Fact]
    public void ToPauseSetting_FeatureAndMonthlyPausesAreNamedApart()
    {
        Assert.Equal("Feature updates paused", UpdatePolicyRules.ToPauseSetting("PauseFeatureUpdatesEndTime", "2026-12-20T12:00:00Z", Now)?.Name);
        Assert.Equal("Monthly updates paused", UpdatePolicyRules.ToPauseSetting("PauseQualityUpdatesEndTime", "2026-12-20T12:00:00Z", Now)?.Name);
    }

    [Fact]
    public void ToPauseSetting_APauseThatHasEndedOrIsNotADateIsIgnored()
    {
        Assert.Null(UpdatePolicyRules.ToPauseSetting("PauseUpdatesExpiryTime", "2026-11-01T12:00:00Z", Now));
        Assert.Null(UpdatePolicyRules.ToPauseSetting("PauseUpdatesExpiryTime", "not a date", Now));
        Assert.Null(UpdatePolicyRules.ToPauseSetting("PauseUpdatesExpiryTime", null, Now));
    }

    [Fact]
    public void Judge_NothingSetIsAPass() =>
        Assert.Equal(CheckStatus.Pass, UpdatePolicyRules.Judge([]).Status);

    [Fact]
    public void Judge_ABlockIsBadAndPointsAtATweakToolOrOldPolicy()
    {
        var result = UpdatePolicyRules.Judge([UpdatePolicyRules.ToPolicySetting("NoAutoUpdate", 1)!]);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("tweak tool", result.ResultText);
    }

    [Fact]
    public void Judge_APauseIsAWarningThatSaysHowToLiftIt()
    {
        var result = UpdatePolicyRules.Judge([UpdatePolicyRules.ToPauseSetting("PauseUpdatesExpiryTime", "2026-12-20T12:00:00Z", Now)!]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("Resume updates", result.ResultText);
    }

    [Fact]
    public void Judge_AnUpdateServerAloneIsAPass() =>
        Assert.Equal(CheckStatus.Pass, UpdatePolicyRules.Judge([UpdatePolicyRules.ToPolicySetting("WUServer", "http://wsus")!]).Status);

    [Fact]
    public void Judge_ABlockOutranksADelay()
    {
        var result = UpdatePolicyRules.Judge([UpdatePolicyRules.ToPolicySetting("DeferFeatureUpdatesPeriodInDays", 30)!, UpdatePolicyRules.ToPolicySetting("NoAutoUpdate", 1)!]);

        Assert.Equal(CheckStatus.Bad, result.Status);
    }

    [Fact]
    public void BuildTables_ListsBlocksFirst()
    {
        var table = Assert.Single(UpdatePolicyRules.BuildTables([UpdatePolicyRules.ToPolicySetting("WUServer", "http://wsus")!, UpdatePolicyRules.ToPolicySetting("NoAutoUpdate", 1)!]));

        Assert.Equal("Automatic updates", table.Rows[0].Cells[0]);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[1].Emphasis);
        Assert.Empty(UpdatePolicyRules.BuildTables([]));
    }
}
