using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.Tests;

public class ConnectionStateRulesTests
{
    private static readonly ProxySettings NoProxy = new(false, null, null, null);

    // ── Reading the background-services proxy ────────────────────────────────

    [Fact]
    public void ParseWinHttpProxy_DirectAccessMeansNone() =>
        Assert.Null(ConnectionStateRules.ParseWinHttpProxy("\r\nCurrent WinHTTP proxy settings:\r\n\r\n    Direct access (no proxy server).\r\n"));

    [Fact]
    public void ParseWinHttpProxy_ReadsTheServerWhenOneIsSet()
    {
        const string output = "\r\nCurrent WinHTTP proxy settings:\r\n\r\n    Proxy Server(s) :  proxy.example.net:8080\r\n    Bypass List     :  (none)\r\n";

        Assert.Equal("proxy.example.net:8080", ConnectionStateRules.ParseWinHttpProxy(output));
    }

    [Fact]
    public void ParseWinHttpProxy_AnEmptyAnswerMeansNone() =>
        Assert.Null(ConnectionStateRules.ParseWinHttpProxy(string.Empty));

    // ── Judging the proxy settings ───────────────────────────────────────────

    [Fact]
    public void JudgeProxy_NothingSetIsFine() =>
        Assert.Equal(CheckStatus.Pass, ConnectionStateRules.JudgeProxy(NoProxy).Status);

    [Fact]
    public void JudgeProxy_AManualProxyIsWarnedAboutAndNamed()
    {
        var result = ConnectionStateRules.JudgeProxy(NoProxy with { ProxyEnabled = true, ProxyServer = "127.0.0.1:8888" });

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("127.0.0.1:8888", result.ResultText);
    }

    [Fact]
    public void JudgeProxy_AProxyScriptIsWarnedAbout()
    {
        var result = ConnectionStateRules.JudgeProxy(NoProxy with { AutoConfigUrl = "http://wpad.example.net/wpad.dat" });

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("script", result.ResultText);
    }

    [Fact]
    public void JudgeProxy_ABackgroundServicesProxyIsWarnedAboutEvenWhenYourOwnSettingsAreEmpty()
    {
        var result = ConnectionStateRules.JudgeProxy(NoProxy with { WinHttpProxy = "proxy.example.net:8080" });

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("background services", result.ResultText);
    }

    [Fact]
    public void JudgeProxy_SeveralProblemsAreAllReported()
    {
        var result = ConnectionStateRules.JudgeProxy(new ProxySettings(true, "a:1", "http://x/wpad.dat", "b:2"));

        Assert.Contains("a:1", result.ResultText);
        Assert.Contains("script", result.ResultText);
        Assert.Contains("b:2", result.ResultText);
    }

    [Fact]
    public void BuildProxyTables_ListsOnlyWhatIsSet()
    {
        var table = Assert.Single(ConnectionStateRules.BuildProxyTables(NoProxy with { ProxyEnabled = true, ProxyServer = "a:1" }));

        Assert.Single(table.Rows);
        Assert.Empty(ConnectionStateRules.BuildProxyTables(NoProxy));
    }

    // ── What Windows says ────────────────────────────────────────────────────

    private const string OneProfile = """{"Adapter":"Ethernet 2","Category":"Private","IPv4":"Internet","IPv6":"Internet"}""";

    [Fact]
    public void ParseProfiles_ReadsASingleObject()
    {
        var profile = Assert.Single(ConnectionStateRules.ParseProfiles(OneProfile));

        Assert.Equal(new ConnectionProfile("Ethernet 2", "Private", "Internet", "Internet"), profile);
    }

    [Fact]
    public void ParseProfiles_ReadsAList()
    {
        var json = "[" + OneProfile + ",{\"Adapter\":\"Wi-Fi\",\"Category\":\"Public\",\"IPv4\":\"LocalNetwork\",\"IPv6\":\"NoTraffic\"}]";

        var profiles = ConnectionStateRules.ParseProfiles(json);

        Assert.Equal(2, profiles.Count);
        Assert.Equal("LocalNetwork", profiles[1].IPv4);
    }

    [Fact]
    public void ParseProfiles_MissingFieldsBecomeEmptyText()
    {
        var profile = Assert.Single(ConnectionStateRules.ParseProfiles("""{"Adapter":"Ethernet 2"}"""));

        Assert.Equal(string.Empty, profile.IPv4);
    }

    [Fact]
    public void ParseProfiles_AnEmptyListGivesNothing() =>
        Assert.Empty(ConnectionStateRules.ParseProfiles("[]"));

    [Fact]
    public void JudgeProfiles_InternetAccessIsFine()
    {
        var result = ConnectionStateRules.JudgeProfiles([new ConnectionProfile("Ethernet 2", "Private", "Internet", "NoTraffic")]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("Ethernet 2", result.ResultText);
    }

    [Fact]
    public void JudgeProfiles_OnlyTheLocalNetworkIsWhatTheNoInternetWarningMeans()
    {
        var result = ConnectionStateRules.JudgeProfiles([new ConnectionProfile("Wi-Fi", "Public", "LocalNetwork", "NoTraffic")]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("No Internet", result.ResultText);
    }

    [Fact]
    public void JudgeProfiles_NoTrafficIsWarnedAbout() =>
        Assert.Equal(CheckStatus.Warn, ConnectionStateRules.JudgeProfiles([new ConnectionProfile("Wi-Fi", "Public", "NoTraffic", "NoTraffic")]).Status);

    [Fact]
    public void JudgeProfiles_DisconnectedIsAProblem() =>
        Assert.Equal(CheckStatus.Bad, ConnectionStateRules.JudgeProfiles([new ConnectionProfile("Wi-Fi", "Public", "Disconnected", "Disconnected")]).Status);

    [Fact]
    public void JudgeProfiles_NoConnectionsAtAllIsSaidPlainly() =>
        Assert.Equal(CheckStatus.Warn, ConnectionStateRules.JudgeProfiles([]).Status);

    [Fact]
    public void JudgeProfiles_NeverShowsTheNetworkName()
    {
        // The profile's own name is the Wi-Fi name, so only the adapter's name is read at all.
        var profile = Assert.Single(ConnectionStateRules.ParseProfiles("""{"Adapter":"Wi-Fi","Name":"MyHomeWifi","Category":"Private","IPv4":"Internet","IPv6":"Internet"}"""));

        Assert.DoesNotContain("MyHomeWifi", ConnectionStateRules.DescribeProfiles([profile]));
        Assert.DoesNotContain("MyHomeWifi", ConnectionStateRules.JudgeProfiles([profile]).ResultText);
    }

    [Fact]
    public void BuildProfileTables_PutsTheProblemConnectionsInEmphasis()
    {
        var profiles = new[]
        {
            new ConnectionProfile("Ethernet 2", "Private", "Internet", "Internet"),
            new ConnectionProfile("Wi-Fi", "Public", "LocalNetwork", "NoTraffic"),
        };

        var table = Assert.Single(ConnectionStateRules.BuildProfileTables(profiles));

        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[1].Emphasis);
        Assert.Equal("Local network only", table.Rows[1].Cells[1]);
    }
}
