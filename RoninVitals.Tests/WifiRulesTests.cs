using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.Tests;

public class WifiRulesTests
{
    private static readonly DateTime ThirdOfDecember = new(2026, 12, 3, 20, 0, 0);
    private const string RealAdapter = "Intel(R) Wi-Fi 6 AX200 160MHz";
    private const string VirtualAdapter = "Microsoft Wi-Fi Direct Virtual Adapter #2";

    private static WifiLink Link(
        string band = WlanOutput.Band5, int channel = 44, string radioType = "802.11ac", string authentication = "WPA2-Personal", string cipher = "CCMP",
        int receive = 866, int transmit = 780, int signal = 82, string state = "connected", string ssid = "HomeNet",
        bool? hardwareOn = true, bool? softwareOn = true) =>
        new(RealAdapter, state, ssid, band, channel, radioType, authentication, cipher, receive, transmit, signal, hardwareOn, softwareOn);

    private static NearbyNetwork Nearby(string ssid, int channel, int signal = 60, string band = WlanOutput.Band24) =>
        new(ssid, signal, band, channel, "802.11n");

    private static WifiDisconnectEvent Disconnect(int reasonCode, double hoursAgo = 2, string adapter = RealAdapter, bool failedConnect = false) =>
        new(ThirdOfDecember.AddHours(-hoursAgo), adapter, failedConnect, reasonCode);

    // ── When Windows won't say ───────────────────────────────────────────────

    [Fact]
    public void ExplainUnavailable_AnAnsweringWindowsNeedsNoExplanation() =>
        Assert.Null(WifiRules.ExplainUnavailable(WlanAccess.Available, "the signal"));

    [Fact]
    public void ExplainUnavailable_BlockedByLocationTellsThePersonWhereToSwitchItOn()
    {
        var result = WifiRules.ExplainUnavailable(WlanAccess.NeedsLocation, "the nearby Wi-Fi networks")!;

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("Location", result.ResultText);
        Assert.Contains("nearby Wi-Fi networks", result.ResultText);
    }

    [Fact]
    public void ExplainUnavailable_NoWifiAdapterIsNotAProblem() =>
        Assert.Equal(CheckStatus.Pass, WifiRules.ExplainUnavailable(WlanAccess.NoWirelessAdapter, "the signal")!.Status);

    // ── Signal ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(82, CheckStatus.Pass)]
    [InlineData(70, CheckStatus.Pass)]
    [InlineData(55, CheckStatus.Warn)]
    [InlineData(40, CheckStatus.Warn)]
    [InlineData(25, CheckStatus.Bad)]
    public void JudgeSignal_StrongIsFineAndWeakAsksYouToMoveCloser(int signal, CheckStatus expected) =>
        Assert.Equal(expected, WifiRules.JudgeSignal(Link(signal: signal)).Status);

    [Fact]
    public void JudgeSignal_NotConnectedIsSaidPlainly()
    {
        var result = WifiRules.JudgeSignal(Link(state: "disconnected"));

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("Not currently connected", result.ResultText);
    }

    // ── Band, standard and speed ─────────────────────────────────────────────

    [Fact]
    public void JudgeLinkQuality_AFastFiveGigahertzLinkIsFine()
    {
        var result = WifiRules.JudgeLinkQuality(Link(), []);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("5 GHz", result.ResultText);
        Assert.Contains("780 Mbps", result.ResultText);
    }

    [Theory]
    [InlineData("802.11a")]
    [InlineData("802.11b")]
    [InlineData("802.11g")]
    public void JudgeLinkQuality_AnOldStandardIsWarnedAbout(string radioType) =>
        Assert.Equal(CheckStatus.Warn, WifiRules.JudgeLinkQuality(Link(radioType: radioType), []).Status);

    [Theory]
    [InlineData(40, CheckStatus.Warn)]
    [InlineData(15, CheckStatus.Bad)]
    public void JudgeLinkQuality_ASlowLinkIsWarnedAboutAndAVerySlowOneIsAProblem(int rate, CheckStatus expected) =>
        Assert.Equal(expected, WifiRules.JudgeLinkQuality(Link(receive: rate, transmit: rate), []).Status);

    [Fact]
    public void JudgeLinkQuality_OnTheSlowBandWhileTheRouterAlsoOffersTheFastOneIsWarned()
    {
        var link = Link(band: WlanOutput.Band24, channel: 6, radioType: "802.11n");
        var nearby = new[] { new NearbyNetwork("HomeNet", 75, WlanOutput.Band5, 44, "802.11ac") };

        var result = WifiRules.JudgeLinkQuality(link, nearby);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("5 GHz", result.ResultText);
    }

    [Fact]
    public void JudgeLinkQuality_TheFastBandIsIgnoredWhenItIsTooWeakToUse()
    {
        var link = Link(band: WlanOutput.Band24, channel: 6, radioType: "802.11n");
        var nearby = new[] { new NearbyNetwork("HomeNet", 15, WlanOutput.Band5, 44, "802.11ac") };

        Assert.Equal(CheckStatus.Pass, WifiRules.JudgeLinkQuality(link, nearby).Status);
    }

    [Fact]
    public void JudgeLinkQuality_AnotherNetworksFastBandIsNotYourRoutersBand()
    {
        var link = Link(band: WlanOutput.Band24, channel: 6, radioType: "802.11n");
        var nearby = new[] { new NearbyNetwork("Neighbour", 90, WlanOutput.Band5, 149, "802.11ac") };

        Assert.Equal(CheckStatus.Pass, WifiRules.JudgeLinkQuality(link, nearby).Status);
    }

    // ── Security ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("WPA2-Personal", "CCMP", CheckStatus.Pass)]
    [InlineData("WPA3-Personal", "CCMP", CheckStatus.Pass)]
    [InlineData("WPA2-Enterprise", "CCMP", CheckStatus.Pass)]
    [InlineData("WPA-Personal", "TKIP", CheckStatus.Warn)]
    [InlineData("WPA2-Personal", "TKIP", CheckStatus.Warn)]
    [InlineData("Open", "None", CheckStatus.Warn)]
    [InlineData("Open", "WEP", CheckStatus.Bad)]
    [InlineData("Shared", "WEP", CheckStatus.Bad)]
    public void JudgeSecurity_SortsGoodFromWeakFromBroken(string authentication, string cipher, CheckStatus expected) =>
        Assert.Equal(expected, WifiRules.JudgeSecurity(Link(authentication: authentication, cipher: cipher)).Status);

    // ── Crowded channels ─────────────────────────────────────────────────────

    [Fact]
    public void JudgeInterference_NobodyElseOnYourChannelIsFine()
    {
        var result = WifiRules.JudgeInterference(Link(band: WlanOutput.Band24, channel: 6), [Nearby("Far", 11)]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("No other networks", result.ResultText);
    }

    [Fact]
    public void JudgeInterference_ThreeNetworksSharingTheChannelIsCrowded()
    {
        var link = Link(band: WlanOutput.Band24, channel: 6);
        var nearby = new[] { Nearby("A", 6), Nearby("B", 6), Nearby("C", 6) };

        var result = WifiRules.JudgeInterference(link, nearby);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("3 nearby networks share", result.ResultText);
    }

    [Fact]
    public void JudgeInterference_YourOwnRoutersOtherBandsAreNotInterference()
    {
        var link = Link(band: WlanOutput.Band24, channel: 6);
        var nearby = new[] { Nearby("HomeNet", 6), Nearby("HomeNet", 6), Nearby("HomeNet", 6) };

        Assert.Equal(CheckStatus.Pass, WifiRules.JudgeInterference(link, nearby).Status);
    }

    [Fact]
    public void JudgeInterference_NetworksTooFaintToReachThisPcAreIgnored()
    {
        var link = Link(band: WlanOutput.Band24, channel: 6);
        var nearby = new[] { Nearby("A", 6, signal: 10), Nearby("B", 6, signal: 12), Nearby("C", 6, signal: 5) };

        Assert.Equal(CheckStatus.Pass, WifiRules.JudgeInterference(link, nearby).Status);
    }

    [Fact]
    public void JudgeInterference_NetworksOnTheOtherBandDoNotCount()
    {
        var link = Link(band: WlanOutput.Band5, channel: 44);
        var nearby = new[] { Nearby("A", 44, band: WlanOutput.Band24), Nearby("B", 44, band: WlanOutput.Band24), Nearby("C", 44, band: WlanOutput.Band24) };

        Assert.Equal(CheckStatus.Pass, WifiRules.JudgeInterference(link, nearby).Status);
    }

    [Fact]
    public void JudgeInterference_AnOverlappingChannelOnTwoPointFourIsWarnedAboutWhenItClashesWithAnotherNetwork()
    {
        var link = Link(band: WlanOutput.Band24, channel: 4);

        var result = WifiRules.JudgeInterference(link, [Nearby("Neighbour", 6)]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("1, 6 and 11", result.ResultText);
    }

    [Fact]
    public void JudgeInterference_AnOddChannelWithNobodyNearIsLeftAlone()
    {
        var link = Link(band: WlanOutput.Band24, channel: 3);

        Assert.Equal(CheckStatus.Pass, WifiRules.JudgeInterference(link, [Nearby("Far", 11)]).Status);
    }

    [Fact]
    public void JudgeInterference_AnEmptyScanIsSaidPlainlyInsteadOfPassing()
    {
        var result = WifiRules.JudgeInterference(Link(), []);

        Assert.Equal(CheckStatus.NotChecked, result.Status);
        Assert.Contains("didn't list any", result.ResultText);
    }

    [Fact]
    public void JudgeInterference_NotConnectedIsSaidPlainly() =>
        Assert.Equal(CheckStatus.Warn, WifiRules.JudgeInterference(Link(state: "disconnected"), [Nearby("A", 6)]).Status);

    [Fact]
    public void BuildChannelTables_MarksYourChannelAndNeverListsNeighboursByName()
    {
        var link = Link(band: WlanOutput.Band24, channel: 6);
        var nearby = new[] { Nearby("Neighbour One", 6), Nearby("Neighbour Two", 11), Nearby("HomeNet", 6) };

        var table = Assert.Single(WifiRules.BuildChannelTables(link, nearby));

        Assert.Contains(table.Rows, row => row.Cells[1] == "6 (yours)" && row.Cells[2] == "2");
        Assert.DoesNotContain(table.Rows, row => row.Cells.Any(cell => cell.Contains("Neighbour")));
    }

    [Fact]
    public void BuildChannelTables_NothingScannedGivesNoTable() =>
        Assert.Empty(WifiRules.BuildChannelTables(Link(), []));

    // ── The Wi-Fi switch ─────────────────────────────────────────────────────

    [Fact]
    public void JudgeRadio_SwitchedOnIsFine() =>
        Assert.Equal(CheckStatus.Pass, WifiRules.JudgeRadio(Link(), hasOtherConnection: false).Status);

    [Fact]
    public void JudgeRadio_SwitchedOffWithNothingElseConnectedIsAProblem()
    {
        var result = WifiRules.JudgeRadio(Link(softwareOn: false), hasOtherConnection: false);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("Airplane mode", result.ResultText);
    }

    [Fact]
    public void JudgeRadio_SwitchedOffWhileACableCarriesTheTrafficIsNotAProblem() =>
        Assert.Equal(CheckStatus.Pass, WifiRules.JudgeRadio(Link(softwareOn: false), hasOtherConnection: true).Status);

    [Fact]
    public void JudgeRadio_ThePhysicalSwitchIsNamedWhenThatIsWhatIsOff() =>
        Assert.Contains("Wi-Fi switch or key", WifiRules.JudgeRadio(Link(hardwareOn: false), hasOtherConnection: false).ResultText);

    // ── Disconnects ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData(2, DisconnectCause.ChosenByYou)]
    [InlineData(5, DisconnectCause.WindowsPolicy)]
    [InlineData(0, DisconnectCause.Driver)]
    [InlineData(7, DisconnectCause.Dropped)]
    [InlineData(-1, DisconnectCause.Dropped)]
    public void Classify_ReadsWindowsReasonNumbers(int reasonCode, DisconnectCause expected) =>
        Assert.Equal(expected, WifiRules.Classify(Disconnect(reasonCode)));

    [Fact]
    public void Classify_AFailedConnectionAttemptIsItsOwnKind() =>
        Assert.Equal(DisconnectCause.ConnectFailed, WifiRules.Classify(Disconnect(0, failedConnect: true)));

    [Theory]
    [InlineData("Microsoft Wi-Fi Direct Virtual Adapter #2", false)]
    [InlineData("Microsoft Hosted Network Virtual Adapter", false)]
    [InlineData("Intel(R) Wi-Fi 6 AX200 160MHz", true)]
    public void IsRealAdapter_LeavesOutTheVirtualAdaptersWindowsAdds(string adapterName, bool expected) =>
        Assert.Equal(expected, WifiRules.IsRealAdapter(adapterName));

    [Fact]
    public void JudgeDisconnects_NothingLoggedIsFine()
    {
        var result = WifiRules.JudgeDisconnects([], ThirdOfDecember);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("hasn't logged any", result.ResultText);
    }

    [Fact]
    public void JudgeDisconnects_ADisconnectYouMadeIsNotADrop()
    {
        var result = WifiRules.JudgeDisconnects([Disconnect(2), Disconnect(2), Disconnect(2), Disconnect(2), Disconnect(2)], ThirdOfDecember);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("you or Windows chose them", result.ResultText);
        Assert.Contains("none were drops", result.ResultText);
    }

    [Fact]
    public void JudgeDisconnects_ASingleChosenDisconnectReadsInTheSingular()
    {
        var result = WifiRules.JudgeDisconnects([Disconnect(5)], ThirdOfDecember);

        Assert.Contains("1 Wi-Fi disconnect in", result.ResultText);
        Assert.Contains("chose it", result.ResultText);
        Assert.Contains("it wasn't a drop", result.ResultText);
    }

    [Fact]
    public void JudgeLinkQualityAndSecurity_NotConnectedLeavesTheWarningToTheSignalCheck()
    {
        var disconnected = Link(state: "disconnected");

        Assert.Equal(CheckStatus.Pass, WifiRules.JudgeLinkQuality(disconnected, []).Status);
        Assert.Equal(CheckStatus.Pass, WifiRules.JudgeSecurity(disconnected).Status);
        Assert.Contains("Connect and run this again", WifiRules.JudgeSecurity(null).ResultText);
    }

    [Fact]
    public void JudgeDisconnects_ACableTakingOverIsNotADrop() =>
        Assert.Equal(CheckStatus.Pass, WifiRules.JudgeDisconnects([Disconnect(5), Disconnect(5)], ThirdOfDecember).Status);

    [Fact]
    public void JudgeDisconnects_TheVirtualAdaptersEventsAreIgnoredEntirely()
    {
        var events = Enumerable.Range(0, 6).Select(_ => Disconnect(7, adapter: VirtualAdapter)).ToList();

        var result = WifiRules.JudgeDisconnects(events, ThirdOfDecember);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("hasn't logged any", result.ResultText);
    }

    [Fact]
    public void JudgeDisconnects_OneRealDropIsOnlyAWarning()
    {
        var result = WifiRules.JudgeDisconnects([Disconnect(7)], ThirdOfDecember);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("may be normal", result.ResultText);
    }

    [Fact]
    public void JudgeDisconnects_FourRealDropsInADayIsAProblem()
    {
        var events = Enumerable.Range(1, 4).Select(index => Disconnect(7, hoursAgo: index)).ToList();

        Assert.Equal(CheckStatus.Bad, WifiRules.JudgeDisconnects(events, ThirdOfDecember).Status);
    }

    [Fact]
    public void JudgeDisconnects_FailedConnectionsCountTowardsDrops()
    {
        var events = Enumerable.Range(1, 4).Select(index => Disconnect(0, hoursAgo: index, failedConnect: true)).ToList();

        Assert.Equal(CheckStatus.Bad, WifiRules.JudgeDisconnects(events, ThirdOfDecember).Status);
    }

    [Fact]
    public void JudgeDisconnects_RepeatedDriverStopsAreAPatternButARareOneIsNot()
    {
        Assert.Equal(CheckStatus.Pass, WifiRules.JudgeDisconnects([Disconnect(0), Disconnect(0)], ThirdOfDecember).Status);
        Assert.Equal(CheckStatus.Warn, WifiRules.JudgeDisconnects([Disconnect(0), Disconnect(0), Disconnect(0)], ThirdOfDecember).Status);
    }

    [Fact]
    public void JudgeDisconnects_OnlyTheLastDayCounts()
    {
        var events = Enumerable.Range(1, 6).Select(index => Disconnect(7, hoursAgo: 24 + index)).ToList();

        Assert.Equal(CheckStatus.Pass, WifiRules.JudgeDisconnects(events, ThirdOfDecember).Status);
    }

    [Fact]
    public void BuildQuery_AsksForBothDisconnectsAndFailedConnectionsOverTheLookbackWindow()
    {
        var query = WifiRules.BuildQuery();

        Assert.Contains("EventID=8002", query);
        Assert.Contains("EventID=8003", query);
        Assert.Contains((7 * 86_400_000L).ToString(), query);
    }

    [Fact]
    public void BuildDisconnectTables_ExplainsEachEntryAndLeavesTheVirtualAdapterOut()
    {
        var events = new[] { Disconnect(7), Disconnect(2, hoursAgo: 5), Disconnect(7, adapter: VirtualAdapter) };

        var table = Assert.Single(WifiRules.BuildDisconnectTables(events));

        Assert.Equal(2, table.Rows.Count);
        Assert.Contains(table.Rows, row => row.Cells[1].Contains("lost") && row.Emphasis == ReportRowEmphasis.Notable);
        Assert.Contains(table.Rows, row => row.Cells[1].Contains("You or a program") && row.Emphasis == ReportRowEmphasis.Muted);
        Assert.Contains("Wi-Fi Direct", table.Note);
    }

    [Fact]
    public void BuildDisconnectTables_NothingRealGivesNoTable() =>
        Assert.Empty(WifiRules.BuildDisconnectTables([Disconnect(7, adapter: VirtualAdapter)]));

    [Fact]
    public void BuildLinkTables_ListsTheConnectionWithoutTheNetworkName()
    {
        var table = Assert.Single(WifiRules.BuildLinkTables(Link()));

        Assert.Contains(table.Rows, row => row.Cells[0] == "Band" && row.Cells[1] == WlanOutput.Band5);
        Assert.DoesNotContain(table.Rows, row => row.Cells.Any(cell => cell.Contains("HomeNet")));
    }
}
