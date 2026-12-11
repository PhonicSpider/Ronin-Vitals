using RoninVitals.Services;

namespace RoninVitals.Tests;

/// <summary>Reads sample <c>netsh wlan</c> text in the shape Windows 11 prints it.</summary>
public class WlanOutputTests
{
    private const string ConnectedInterface = """
        There is 1 interface on the system:

            Name                   : Wi-Fi
            Description            : Intel(R) Wi-Fi 6 AX200 160MHz
            GUID                   : 11111111-2222-3333-4444-555555555555
            Physical address       : aa:bb:cc:dd:ee:ff
            Interface type         : Primary
            State                  : connected
            SSID                   : HomeNet
            AP BSSID               : 11:22:33:44:55:66
            Band                   : 5 GHz
            Channel                : 44
            Network type           : Infrastructure
            Radio type             : 802.11ac
            Authentication         : WPA2-Personal
            Cipher                 : CCMP
            Connection mode        : Auto Connect
            Receive rate (Mbps)    : 866.7
            Transmit rate (Mbps)   : 780
            Signal                 : 82%
            Profile                : HomeNet
            Radio status           : Hardware On
                                     Software On
        """;

    private const string DisconnectedInterface = """
        There is 1 interface on the system:

            Name                   : Wi-Fi
            Description            : Intel(R) Wi-Fi 6 AX200 160MHz
            State                  : disconnected
            Radio status           : Hardware On
                                     Software Off
        """;

    private const string TwoAdapters = """
        There are 2 interfaces on the system:

            Name                   : Wi-Fi 2
            Description            : Spare USB Wi-Fi adapter
            State                  : disconnected
            Radio status           : Hardware On
                                     Software On

            Name                   : Wi-Fi
            Description            : Intel(R) Wi-Fi 6 AX200 160MHz
            State                  : connected
            SSID                   : HomeNet
            Channel                : 6
            Signal                 : 61%
        """;

    private const string Scan = """
        Interface name : Wi-Fi
        There are 3 networks currently visible.

        SSID 1 : HomeNet
            Network type            : Infrastructure
            Authentication          : WPA2-Personal
            Encryption              : CCMP
            BSSID 1                 : 11:22:33:44:55:66
                 Signal             : 88%
                 Radio type         : 802.11ac
                 Band               : 5 GHz
                 Channel            : 44
            BSSID 2                 : 11:22:33:44:55:67
                 Signal             : 70%
                 Radio type         : 802.11n
                 Band               : 2.4 GHz
                 Channel            : 6

        SSID 2 : Neighbour
            Network type            : Infrastructure
            BSSID 1                 : de:ad:be:ef:00:01
                 Signal             : 45%
                 Radio type         : 802.11n
                 Channel            : 6

        SSID 3 :
            Network type            : Infrastructure
            BSSID 1                 : de:ad:be:ef:00:02
                 Signal             : 12%
                 Radio type         : 802.11g
                 Band               : 2.4 GHz
        """;

    // ── Whether Windows answered ─────────────────────────────────────────────

    [Fact]
    public void ClassifyAccess_NormalOutputIsAvailable() =>
        Assert.Equal(WlanAccess.Available, WlanOutput.ClassifyAccess(ConnectedInterface));

    [Fact]
    public void ClassifyAccess_NoWirelessInterfaceMeansNoAdapter() =>
        Assert.Equal(WlanAccess.NoWirelessAdapter, WlanOutput.ClassifyAccess("There is no wireless interface on the system."));

    [Fact]
    public void ClassifyAccess_TheLocationMessageIsRecognisedEvenWhenElevationIsAlsoMentioned()
    {
        const string blocked = "Network shell commands need location permission to access WLAN information.\r\nTurn on Location.\r\nThe requested operation requires elevation (Run as administrator).";

        Assert.Equal(WlanAccess.NeedsLocation, WlanOutput.ClassifyAccess(blocked));
    }

    [Fact]
    public void ClassifyAccess_ElevationAloneMeansAnAdministratorIsNeeded() =>
        Assert.Equal(WlanAccess.NeedsAdministrator, WlanOutput.ClassifyAccess("The requested operation requires elevation (Run as administrator)."));

    // ── The adapter's link ───────────────────────────────────────────────────

    [Fact]
    public void ParseLink_ReadsEveryFieldOfAConnectedAdapter()
    {
        var link = WlanOutput.ParseLink(ConnectedInterface)!;

        Assert.True(link.IsConnected);
        Assert.Equal("Intel(R) Wi-Fi 6 AX200 160MHz", link.AdapterName);
        Assert.Equal("HomeNet", link.Ssid);
        Assert.Equal(WlanOutput.Band5, link.Band);
        Assert.Equal(44, link.Channel);
        Assert.Equal("802.11ac", link.RadioType);
        Assert.Equal("WPA2-Personal", link.Authentication);
        Assert.Equal("CCMP", link.Cipher);
        Assert.Equal(867, link.ReceiveMegabits);
        Assert.Equal(780, link.TransmitMegabits);
        Assert.Equal(82, link.SignalPercent);
    }

    [Fact]
    public void ParseLink_TheSlowerDirectionIsTheOneThatLimitsTheLink() =>
        Assert.Equal(780, WlanOutput.ParseLink(ConnectedInterface)!.SlowestRateMegabits);

    [Fact]
    public void ParseLink_ReadsBothHalvesOfTheTwoLineRadioStatus()
    {
        var link = WlanOutput.ParseLink(ConnectedInterface)!;

        Assert.True(link.RadioHardwareOn);
        Assert.True(link.RadioSoftwareOn);
    }

    [Fact]
    public void ParseLink_ASoftwareOffRadioIsReportedAsOff()
    {
        var link = WlanOutput.ParseLink(DisconnectedInterface)!;

        Assert.False(link.IsConnected);
        Assert.True(link.RadioHardwareOn);
        Assert.False(link.RadioSoftwareOn);
        Assert.Null(link.Ssid);
    }

    [Fact]
    public void ParseLink_PrefersTheAdapterThatIsConnected()
    {
        var link = WlanOutput.ParseLink(TwoAdapters)!;

        Assert.Equal("Intel(R) Wi-Fi 6 AX200 160MHz", link.AdapterName);
        Assert.Equal(WlanOutput.Band24, link.Band); // channel 6, with no Band line, is worked out from the channel
    }

    [Fact]
    public void ParseLink_NothingListedGivesNull() =>
        Assert.Null(WlanOutput.ParseLink("There is no wireless interface on the system."));

    [Theory]
    [InlineData("2.4 GHz", 6, WlanOutput.Band24)]
    [InlineData("5 GHz", 44, WlanOutput.Band5)]
    [InlineData("6 GHz", 37, WlanOutput.Band6)]
    [InlineData(null, 11, WlanOutput.Band24)]
    [InlineData(null, 149, WlanOutput.Band5)]
    public void BandOf_UsesTheNamedBandAndFallsBackToTheChannel(string? bandText, int channel, string expected) =>
        Assert.Equal(expected, WlanOutput.BandOf(bandText, channel));

    // ── The scan of nearby networks ──────────────────────────────────────────

    [Fact]
    public void ParseNearbyNetworks_ReadsEveryAccessPointWithItsNetworkName()
    {
        var networks = WlanOutput.ParseNearbyNetworks(Scan);

        Assert.Equal(3, networks.Count); // the unnamed network's access point reports no channel, so it can't be placed
        Assert.Equal(["HomeNet", "HomeNet", "Neighbour"], networks.Select(network => network.Ssid));
        Assert.Equal([44, 6, 6], networks.Select(network => network.Channel));
        Assert.Equal([88, 70, 45], networks.Select(network => network.SignalPercent));
    }

    [Fact]
    public void ParseNearbyNetworks_WorksOutTheBandWhenTheScanLeavesItOut() =>
        Assert.Equal(WlanOutput.Band24, WlanOutput.ParseNearbyNetworks(Scan)[2].Band);

    [Fact]
    public void ParseNearbyNetworks_ABlockedScanGivesNothing() =>
        Assert.Empty(WlanOutput.ParseNearbyNetworks("Network shell commands need location permission to access WLAN information."));

    [Fact]
    public void DescribeUnreadable_OnEnglishWindowsKeepsTheShortMessage() =>
        Assert.Equal("Couldn't read the Wi-Fi details Windows reports.", WlanOutput.DescribeUnreadable("en"));

    [Theory]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("de")]
    public void DescribeUnreadable_OnOtherLanguagesNamesTheEnglishOnlyReader(string language) =>
        Assert.Contains("English only", WlanOutput.DescribeUnreadable(language));
}
