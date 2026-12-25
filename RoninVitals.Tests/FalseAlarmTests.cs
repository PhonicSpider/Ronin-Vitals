using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class FalseAlarmTests
{
    private static readonly CheckResult Warning = new(CheckStatus.Warn, "Signal is weak.", "netsh", "detail");

    [Fact]
    public void OnACableAWifiWarningIsStillSaidButNotWarnedAbout()
    {
        var shown = WifiRules.SoftenOnCable(Warning, onCable: true);

        Assert.Equal(CheckStatus.Pass, shown.Status);
        Assert.Equal("You're on a cable, so this isn't affecting you now. If you use Wi-Fi on this PC: Signal is weak.", shown.ResultText);
        Assert.Equal("detail", shown.TechDetail);
    }

    [Theory]
    [InlineData(CheckStatus.Warn, false)]
    [InlineData(CheckStatus.Bad, true)]
    [InlineData(CheckStatus.NotChecked, true)]
    public void EverythingElseIsLeftAlone(CheckStatus status, bool onCable) =>
        Assert.Equal(Warning with { Status = status }, WifiRules.SoftenOnCable(Warning with { Status = status }, onCable));

    [Fact]
    public void NamesAPrivateNetworkToolAddedAreNotCounted() =>
        Assert.Empty(WebAccessRules.ParseHostsFile("100.101.102.103 laptop.tail1234.ts.net"));

    [Theory]
    [InlineData("0.0.0.0 laptop.tail1234.ts.net")]  // blocked, not the tool's doing
    [InlineData("93.184.216.34 bank.ts.net")]       // sent to a public address
    [InlineData("100.101.102.103 example.com")]     // some other name
    public void AnythingElseStillCounts(string line) => Assert.Single(WebAccessRules.ParseHostsFile(line));
}
