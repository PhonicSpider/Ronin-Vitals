using System.Net;
using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.Tests;

public class AddressRulesTests
{
    private static AddressSettings Settings(
        string? address = "192.168.1.20", string? mask = "255.255.255.0", string? gateway = "192.168.1.1", bool dhcp = true, string[]? manualDns = null) =>
        new("Ethernet 2", address, mask, gateway, dhcp, manualDns ?? []);

    // ── Is the router on this PC's network? ──────────────────────────────────

    [Theory]
    [InlineData("192.168.1.20", "255.255.255.0", "192.168.1.1", true)]
    [InlineData("192.168.1.20", "255.255.255.0", "192.168.2.1", false)]
    [InlineData("10.0.5.9", "255.255.0.0", "10.0.200.1", true)]
    [InlineData("10.0.5.9", "255.255.255.0", "10.0.200.1", false)]
    [InlineData("not an address", "255.255.255.0", "192.168.1.1", false)]
    [InlineData("fe80::1", "255.255.255.0", "192.168.1.1", false)]
    public void IsOnSameNetwork_ComparesTheNetworkPartOfBothAddresses(string address, string mask, string gateway, bool expected) =>
        Assert.Equal(expected, AddressRules.IsOnSameNetwork(address, mask, gateway));

    [Fact]
    public void ParseNameServers_ReadsCommaAndSpaceSeparatedValues()
    {
        Assert.Equal(["1.1.1.1", "8.8.8.8"], AddressRules.ParseNameServers("1.1.1.1,8.8.8.8"));
        Assert.Equal(["1.1.1.1", "8.8.8.8"], AddressRules.ParseNameServers("1.1.1.1 8.8.8.8"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ParseNameServers_NothingTypedInMeansTheRouterSuppliesThem(string? stored) =>
        Assert.Empty(AddressRules.ParseNameServers(stored));

    // ── Judging the settings ─────────────────────────────────────────────────

    [Fact]
    public void JudgeSettings_AutomaticSettingsAreFine()
    {
        var result = AddressRules.JudgeSettings(Settings());

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("automatically", result.ResultText);
    }

    [Fact]
    public void JudgeSettings_ACommonPublicDnsChosenOnPurposeIsFine()
    {
        var result = AddressRules.JudgeSettings(Settings(manualDns: ["1.1.1.1", "8.8.8.8"]));

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("public DNS you chose", result.ResultText);
    }

    [Fact]
    public void JudgeSettings_AHandTypedDnsServerNobodyRecognisesIsWarnedAbout()
    {
        var result = AddressRules.JudgeSettings(Settings(manualDns: ["192.168.0.77"]));

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("192.168.0.77", result.ResultText);
    }

    [Fact]
    public void JudgeSettings_AStaticAddressIsWarnedAbout()
    {
        var result = AddressRules.JudgeSettings(Settings(dhcp: false));

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("static", result.ResultText);
    }

    [Fact]
    public void JudgeSettings_ARouterOnAnotherNetworkIsAProblem()
    {
        var result = AddressRules.JudgeSettings(Settings(gateway: "10.0.0.1", dhcp: false));

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("different networks", result.ResultText);
    }

    [Fact]
    public void JudgeSettings_NoAddressYetIsLeftToTheAddressCheck() =>
        Assert.Equal(CheckStatus.Pass, AddressRules.JudgeSettings(Settings(address: null, gateway: null)).Status);

    [Fact]
    public void JudgeSettings_NoActiveAdapterIsSaidPlainly() =>
        Assert.Equal(CheckStatus.Warn, AddressRules.JudgeSettings(null).Status);

    [Fact]
    public void BuildSettingsTables_ShowsTheAddressSettingsAndSaysWhereDnsComesFrom()
    {
        var table = Assert.Single(AddressRules.BuildSettingsTables(Settings(manualDns: ["1.1.1.1"])));

        Assert.Contains(table.Rows, row => row.Cells[0] == "IP address" && row.Cells[1] == "192.168.1.20");
        Assert.Contains(table.Rows, row => row.Cells[0] == "DNS servers" && row.Cells[1].StartsWith("Set by hand"));
    }

    // ── IPv6 ─────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("2603:6010:1234::5", true)]
    [InlineData("fd00::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("::1", false)]
    [InlineData("192.168.1.20", false)]
    public void IsGlobalIPv6_OnlyAddressesTheInternetCanReachCount(string address, bool expected) =>
        Assert.Equal(expected, AddressRules.IsGlobalIPv6(IPAddress.Parse(address)));

    [Fact]
    public void JudgeIpv6_NoGlobalAddressIsFine() =>
        Assert.Equal(CheckStatus.Pass, AddressRules.JudgeIpv6(new Ipv6Facts(false, Ipv6Reachability.NotTested)).Status);

    [Fact]
    public void JudgeIpv6_AnAddressThatLeadsNowhereIsWarnedAbout()
    {
        var result = AddressRules.JudgeIpv6(new Ipv6Facts(true, Ipv6Reachability.Failed));

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("IPv4", result.ResultText);
    }

    [Fact]
    public void JudgeIpv6_AWorkingAddressIsFine() =>
        Assert.Equal(CheckStatus.Pass, AddressRules.JudgeIpv6(new Ipv6Facts(true, Ipv6Reachability.Connected)).Status);

    // ── Address clashes ──────────────────────────────────────────────────────

    private static readonly DateTime FifthOfDecember = new(2026, 12, 5, 9, 0, 0);

    [Fact]
    public void JudgeConflicts_NoneIsFine() =>
        Assert.Equal(CheckStatus.Pass, AddressRules.JudgeConflicts([]).Status);

    [Fact]
    public void JudgeConflicts_OneOrTwoAreWarnedAboutAndRepeatedOnesAreAProblem()
    {
        Assert.Equal(CheckStatus.Warn, AddressRules.JudgeConflicts([FifthOfDecember]).Status);
        Assert.Equal(CheckStatus.Warn, AddressRules.JudgeConflicts([FifthOfDecember, FifthOfDecember.AddDays(-1)]).Status);
        Assert.Equal(CheckStatus.Bad, AddressRules.JudgeConflicts([FifthOfDecember, FifthOfDecember.AddDays(-1), FifthOfDecember.AddDays(-2)]).Status);
    }

    [Fact]
    public void JudgeConflicts_NamesTheLatestDay() =>
        Assert.Contains("5 Dec", AddressRules.JudgeConflicts([FifthOfDecember.AddDays(-3), FifthOfDecember]).ResultText);

    [Fact]
    public void BuildConflictTables_CountsClashesPerDayNewestFirst()
    {
        var times = new[] { FifthOfDecember, FifthOfDecember.AddHours(2), FifthOfDecember.AddDays(-2) };

        var table = Assert.Single(AddressRules.BuildConflictTables(times));

        Assert.Equal(["5 Dec 2026", "2"], table.Rows[0].Cells);
        Assert.Equal(["3 Dec 2026", "1"], table.Rows[1].Cells);
    }

    [Fact]
    public void BuildConflictQuery_AsksForTcpipEvent4199OverThirtyDays()
    {
        var query = AddressRules.BuildConflictQuery();

        Assert.Contains("EventID=4199", query);
        Assert.Contains("Tcpip", query);
        Assert.Contains((30 * 86_400_000L).ToString(), query);
    }
}
