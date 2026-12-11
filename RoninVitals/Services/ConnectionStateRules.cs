using System.Text.Json;
using RoninVitals.Models;
using static RoninVitals.Services.CheckText;

namespace RoninVitals.Services;

/// <summary>The proxy settings that apply to this PC. Empty or null means that kind of proxy isn't set.</summary>
public sealed record ProxySettings(bool ProxyEnabled, string? ProxyServer, string? AutoConfigUrl, string? WinHttpProxy);

/// <summary>Windows' own view of a connection (the one behind the "No Internet" warning on the taskbar).</summary>
public sealed record ConnectionProfile(string Adapter, string Category, string IPv4, string IPv6);

/// <summary>
/// Judges the proxy settings and what Windows itself says about the connection, with no machine access so it can be tested
/// with sample data. A forgotten proxy, or a connection Windows has marked as having no internet, explains a lot of "it's
/// online but nothing works".
/// </summary>
public static class ConnectionStateRules
{
    private const string DirectAccessText = "Direct access";
    private const string WinHttpServerLabel = "Proxy Server(s)";

    // ── Proxy ────────────────────────────────────────────────────────────────────────────────

    /// <summary>The proxy <c>netsh winhttp show proxy</c> reports for Windows' background services, or null for "Direct access".</summary>
    public static string? ParseWinHttpProxy(string netshOutput)
    {
        if (netshOutput.Contains(DirectAccessText, StringComparison.OrdinalIgnoreCase)) return null;

        foreach (var line in netshOutput.Split('\n'))
        {
            var separator = line.IndexOf(':');
            if (separator < 1 || !line[..separator].Trim().StartsWith(WinHttpServerLabel, StringComparison.OrdinalIgnoreCase)) continue;

            var server = line[(separator + 1)..].Trim();
            if (server.Length > 0) return server;
        }
        return null;
    }

    public static CheckResult JudgeProxy(ProxySettings settings)
    {
        var problems = new List<string>();

        if (settings.ProxyEnabled)
            problems.Add(string.IsNullOrEmpty(settings.ProxyServer)
                ? "A proxy server is configured for your connection - this can slow things down significantly if it wasn't set up intentionally."
                : $"A proxy server ({settings.ProxyServer}) is configured for your connection - this can slow things down significantly if it wasn't set up intentionally.");

        if (!string.IsNullOrWhiteSpace(settings.AutoConfigUrl))
            problems.Add("Your PC is set to fetch its proxy settings from a script, which sends some or all of your traffic through a proxy. If that script's address stops working, sites fail.");

        if (!string.IsNullOrWhiteSpace(settings.WinHttpProxy))
            problems.Add($"Windows' background services (updates, the Microsoft Store, Defender) are set to use a proxy ({settings.WinHttpProxy}), even if your own settings say none. If it's gone, they can't get online.");

        return problems.Count == 0
            ? new CheckResult(CheckStatus.Pass, "No proxy server is configured - your connection goes straight out.")
            : new CheckResult(CheckStatus.Warn, string.Join(" ", problems));
    }

    public static IReadOnlyList<ReportTable> BuildProxyTables(ProxySettings settings)
    {
        var rows = new List<ReportRow>();
        if (settings.ProxyEnabled) rows.Add(new ReportRow(["Proxy server (your settings)", string.IsNullOrEmpty(settings.ProxyServer) ? "On, with no address" : settings.ProxyServer], ReportRowEmphasis.Notable));
        if (!string.IsNullOrWhiteSpace(settings.AutoConfigUrl)) rows.Add(new ReportRow(["Proxy script", settings.AutoConfigUrl], ReportRowEmphasis.Notable));
        if (!string.IsNullOrWhiteSpace(settings.WinHttpProxy)) rows.Add(new ReportRow(["Proxy for Windows' background services", settings.WinHttpProxy], ReportRowEmphasis.Notable));

        return rows.Count == 0
            ? []
            : [new ReportTable("Proxy settings found", ["Setting", "Value"], rows,
                Note: "Work and school PCs often use a proxy on purpose. Leave it alone there and ask whoever manages the PC.")];
    }

    public static string DescribeProxy(ProxySettings settings) =>
        $"ProxyEnable = {(settings.ProxyEnabled ? 1 : 0)}, ProxyServer = {(string.IsNullOrEmpty(settings.ProxyServer) ? "(empty)" : settings.ProxyServer)}, " +
        $"AutoConfigURL = {(string.IsNullOrWhiteSpace(settings.AutoConfigUrl) ? "(none)" : settings.AutoConfigUrl)}, WinHTTP proxy = {settings.WinHttpProxy ?? "direct"}";

    // ── What Windows thinks of the connection ────────────────────────────────────────────────

    /// <summary>Reads the JSON the PowerShell query prints: one entry or a list, each with Adapter, Category, IPv4 and IPv6.</summary>
    public static List<ConnectionProfile> ParseProfiles(string json)
    {
        using var document = JsonDocument.Parse(json);
        var entries = document.RootElement.ValueKind == JsonValueKind.Array
            ? document.RootElement.EnumerateArray().ToList()
            : [document.RootElement];

        string Read(JsonElement entry, string name) =>
            entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

        return entries
            .Where(entry => entry.ValueKind == JsonValueKind.Object)
            .Select(entry => new ConnectionProfile(Read(entry, "Adapter"), Read(entry, "Category"), Read(entry, "IPv4"), Read(entry, "IPv6")))
            .ToList();
    }

    private static bool HasInternet(ConnectionProfile profile) =>
        profile.IPv4.Equals("Internet", StringComparison.OrdinalIgnoreCase) || profile.IPv6.Equals("Internet", StringComparison.OrdinalIgnoreCase);

    public static CheckResult JudgeProfiles(IReadOnlyList<ConnectionProfile> profiles)
    {
        if (profiles.Count == 0)
            return new CheckResult(CheckStatus.Warn, "Windows doesn't list any connected network, so it has nothing to say about internet access.");

        var online = profiles.FirstOrDefault(HasInternet);
        if (online is not null)
            return new CheckResult(CheckStatus.Pass, $"Windows reports that {DescribeAdapter(online)} has internet access.");

        var local = profiles.FirstOrDefault(profile => profile.IPv4.Equals("LocalNetwork", StringComparison.OrdinalIgnoreCase) || profile.IPv4.Equals("Subnet", StringComparison.OrdinalIgnoreCase));
        if (local is not null)
            return new CheckResult(CheckStatus.Warn,
                $"Windows says {DescribeAdapter(local)} reaches your own network but not the internet. That is what the \"No Internet\" warning on the taskbar means.");

        var silent = profiles.FirstOrDefault(profile => profile.IPv4.Equals("NoTraffic", StringComparison.OrdinalIgnoreCase));
        return silent is not null
            ? new CheckResult(CheckStatus.Warn, $"Windows sees no traffic on {DescribeAdapter(silent)}, so it can't tell whether the internet is reachable.")
            : new CheckResult(CheckStatus.Bad, "Windows says this PC is not connected to any network.");
    }

    private static string DescribeAdapter(ConnectionProfile profile) => profile.Adapter.Length > 0 ? profile.Adapter : "the connection";

    public static IReadOnlyList<ReportTable> BuildProfileTables(IReadOnlyList<ConnectionProfile> profiles)
    {
        if (profiles.Count == 0) return [];

        var rows = profiles.Select(profile => new ReportRow(
            [DescribeAdapter(profile), DescribeConnectivity(profile.IPv4), DescribeConnectivity(profile.IPv6), DescribeCategory(profile.Category)],
            HasInternet(profile) ? ReportRowEmphasis.Normal : ReportRowEmphasis.Notable)).ToList();

        return [new ReportTable("What Windows says about each connection", ["Connection", "IPv4", "IPv6", "Network type"], rows,
            Note: "Windows decides this by trying to reach a Microsoft test page. A connection can work and still be marked limited if that page is blocked, for example by a firewall or a VPN.")];
    }

    private static string DescribeConnectivity(string value) => value switch
    {
        "Internet" => "Internet access",
        "LocalNetwork" or "Subnet" => "Local network only",
        "NoTraffic" => "No traffic seen",
        "Disconnected" => "Disconnected",
        "" => "-",
        _ => value,
    };

    private static string DescribeCategory(string category) => category switch
    {
        "Public" => "Public (visible to fewer devices)",
        "Private" => "Private (home or work)",
        "DomainAuthenticated" => "Work domain",
        "" => "-",
        _ => category,
    };

    public static string DescribeProfiles(IReadOnlyList<ConnectionProfile> profiles) =>
        profiles.Count == 0
            ? "No connection profiles returned."
            : string.Join("; ", profiles.Select(profile => $"{profile.Adapter}: IPv4 {profile.IPv4}, IPv6 {profile.IPv6}, {profile.Category}"));
}
