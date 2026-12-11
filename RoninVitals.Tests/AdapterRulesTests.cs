using System.Net.NetworkInformation;
using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.Tests;

public class AdapterRulesTests
{
    private const long GigabitPerSecond = 1_000_000_000;

    private static AdapterInfo Adapter(
        string name = "Ethernet 2", string description = "Realtek PCIe 2.5GbE Family Controller", AdapterKind kind = AdapterKind.Ethernet,
        bool isUp = true, long speed = GigabitPerSecond, bool isActive = false, string? address = "192.168.1.20", string? gateway = "192.168.1.1",
        string[]? dns = null) =>
        new(name, description, kind, isUp, speed, isActive, address, gateway, dns ?? ["192.168.1.1"]);

    private static AdapterTraffic Traffic(long received = 100_000, long sent = 50_000, long receiveErrors = 0, long sendErrors = 0) =>
        new("Ethernet 2", received, sent, receiveErrors, sendErrors, 0, 0);

    // ── Naming the kind of adapter ───────────────────────────────────────────

    [Theory]
    [InlineData(NetworkInterfaceType.Ethernet, "Realtek PCIe 2.5GbE Family Controller", AdapterKind.Ethernet)]
    [InlineData(NetworkInterfaceType.GigabitEthernet, "Intel(R) Ethernet Connection", AdapterKind.Ethernet)]
    [InlineData(NetworkInterfaceType.Wireless80211, "Intel(R) Wi-Fi 6 AX200 160MHz", AdapterKind.WiFi)]
    [InlineData(NetworkInterfaceType.Ethernet, "Hyper-V Virtual Ethernet Adapter", AdapterKind.Virtual)]
    [InlineData(NetworkInterfaceType.Ethernet, "Bluetooth Device (Personal Area Network)", AdapterKind.Virtual)]
    [InlineData(NetworkInterfaceType.Wireless80211, "Microsoft Wi-Fi Direct Virtual Adapter #2", AdapterKind.Virtual)]
    [InlineData(NetworkInterfaceType.Tunnel, "Teredo Tunneling Pseudo-Interface", AdapterKind.Virtual)]
    [InlineData(NetworkInterfaceType.Ethernet, "Wintun Userspace Tunnel", AdapterKind.Vpn)]
    [InlineData(NetworkInterfaceType.Ethernet, "NordLynx Tunnel", AdapterKind.Vpn)]
    [InlineData(NetworkInterfaceType.Ethernet, "TAP-Windows Adapter V9", AdapterKind.Vpn)]
    [InlineData(NetworkInterfaceType.Ppp, "WAN Miniport (PPPoE)", AdapterKind.Other)]
    [InlineData(NetworkInterfaceType.Ppp, "WAN Miniport (SSTP)", AdapterKind.Vpn)]
    [InlineData(NetworkInterfaceType.Wwanpp, "Mobile Broadband Adapter", AdapterKind.Mobile)]
    public void ClassifyKind_NamesTheAdapterFromItsTypeAndDescription(NetworkInterfaceType type, string description, AdapterKind expected) =>
        Assert.Equal(expected, AdapterRules.ClassifyKind(type, description));

    [Theory]
    [InlineData(1_000_000_000L, "1 Gbps")]
    [InlineData(2_500_000_000L, "2.5 Gbps")]
    [InlineData(866_000_000L, "866 Mbps")]
    [InlineData(0L, "-")]
    public void DescribeSpeed_UsesTheUnitThatReadsBest(long bitsPerSecond, string expected) =>
        Assert.Equal(expected, AdapterRules.DescribeSpeed(bitsPerSecond));

    // ── The summary ──────────────────────────────────────────────────────────

    [Fact]
    public void JudgeSummary_SaysWhichConnectionCarriesTheTraffic()
    {
        var result = AdapterRules.JudgeSummary([Adapter(isActive: true)]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("Ethernet 2", result.ResultText);
        Assert.Contains("1 Gbps", result.ResultText);
    }

    [Fact]
    public void JudgeSummary_KeepsAddressesOutOfTheFriendlyText()
    {
        var result = AdapterRules.JudgeSummary([Adapter(isActive: true)]);

        Assert.DoesNotContain("192.168", result.ResultText);
    }

    [Fact]
    public void JudgeSummary_NoActiveConnectionSaysSoWithoutRaisingAProblem()
    {
        var result = AdapterRules.JudgeSummary([Adapter(isUp: false)]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("no active network connection", result.ResultText);
    }

    [Fact]
    public void BuildSummaryTables_ListsTheActiveAdapterFirstWithItsAddresses()
    {
        var adapters = new[]
        {
            Adapter(name: "Wi-Fi", kind: AdapterKind.WiFi, isUp: false, address: null, gateway: null, dns: []),
            Adapter(isActive: true),
        };

        var table = Assert.Single(AdapterRules.BuildSummaryTables(adapters));

        Assert.Equal("Ethernet 2", table.Rows[0].Cells[0]);
        Assert.Equal("In use", table.Rows[0].Cells[2]);
        Assert.Equal("192.168.1.20", table.Rows[0].Cells[4]);
        Assert.Equal("Not connected", table.Rows[1].Cells[2]);
    }

    [Fact]
    public void BuildSummaryTables_LeavesOutIdleVirtualAdapters()
    {
        var adapters = new[]
        {
            Adapter(isActive: true),
            Adapter(name: "Bluetooth Network Connection", kind: AdapterKind.Virtual, isUp: false),
            Adapter(name: "vEthernet (Default Switch)", kind: AdapterKind.Virtual, isUp: true),
        };

        var table = Assert.Single(AdapterRules.BuildSummaryTables(adapters));

        Assert.Equal(2, table.Rows.Count);
        Assert.DoesNotContain(table.Rows, row => row.Cells[0].StartsWith("Bluetooth"));
    }

    // ── VPN ──────────────────────────────────────────────────────────────────

    [Fact]
    public void JudgeVpn_NoVpnAdapterIsFine() =>
        Assert.Equal(CheckStatus.Pass, AdapterRules.JudgeVpn([Adapter(isActive: true)]).Status);

    [Fact]
    public void JudgeVpn_AnActiveVpnAdapterIsWarnedAbout()
    {
        var vpn = Adapter(name: "Proton", description: "WireGuard Tunnel", kind: AdapterKind.Vpn);

        var result = AdapterRules.JudgeVpn([Adapter(isActive: true), vpn]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("WireGuard Tunnel", result.ResultText);
    }

    [Fact]
    public void JudgeVpn_AVpnAdapterThatIsNotConnectedIsNotAProblem()
    {
        var idleVpn = Adapter(description: "WireGuard Tunnel", kind: AdapterKind.Vpn, isUp: false);

        Assert.Equal(CheckStatus.Pass, AdapterRules.JudgeVpn([idleVpn]).Status);
    }

    // ── Damaged packets ──────────────────────────────────────────────────────

    [Fact]
    public void JudgeTraffic_NoActiveAdapterIsSaidPlainly() =>
        Assert.Equal(CheckStatus.Warn, AdapterRules.JudgeTraffic(null).Status);

    [Fact]
    public void JudgeTraffic_TooLittleTrafficToJudgeIsNotBlamedOnTheAdapter()
    {
        var result = AdapterRules.JudgeTraffic(Traffic(received: 3000, sent: 2000, receiveErrors: 500));

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("enough traffic", result.ResultText);
    }

    [Fact]
    public void JudgeTraffic_NoDamagedPacketsIsFine() =>
        Assert.Contains("hasn't damaged any", AdapterRules.JudgeTraffic(Traffic()).ResultText);

    [Fact]
    public void JudgeTraffic_AFewDamagedPacketsAreNormal()
    {
        var result = AdapterRules.JudgeTraffic(Traffic(receiveErrors: 5));

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("normal", result.ResultText);
    }

    [Fact]
    public void JudgeTraffic_ManyAreWarnedAbout() =>
        Assert.Equal(CheckStatus.Warn, AdapterRules.JudgeTraffic(Traffic(receiveErrors: 200)).Status);

    [Fact]
    public void JudgeTraffic_ALargeShareIsAProblem() =>
        Assert.Equal(CheckStatus.Bad, AdapterRules.JudgeTraffic(Traffic(receiveErrors: 1500, sendErrors: 700)).Status);

    [Fact]
    public void JudgeTraffic_ManyErrorsOnAHugeAmountOfTrafficAreStillAHealthyRate() =>
        Assert.Equal(CheckStatus.Pass, AdapterRules.JudgeTraffic(Traffic(received: 900_000_000, sent: 100_000_000, receiveErrors: 150)).Status);

    [Fact]
    public void BuildTrafficTables_FlagsDamagedPacketsOnlyWhenThereAreSome()
    {
        var table = Assert.Single(AdapterRules.BuildTrafficTables(Traffic(receiveErrors: 12)));

        Assert.Equal(ReportRowEmphasis.Notable, table.Rows.Single(row => row.Cells[0] == "Received damaged").Emphasis);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows.Single(row => row.Cells[0] == "Sent damaged").Emphasis);
    }

    [Fact]
    public void BuildTrafficTables_NoAdapterGivesNoTable() =>
        Assert.Empty(AdapterRules.BuildTrafficTables(null));
}
