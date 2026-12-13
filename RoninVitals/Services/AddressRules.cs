using System.Globalization;
using System.Net;
using System.Net.Sockets;
using RoninVitals.Models;
using static RoninVitals.Services.CheckText;

namespace RoninVitals.Services;

/// <summary>
/// How the active adapter got its address, router and DNS servers. <see cref="ManualDnsServers"/> are the DNS servers someone
/// typed in; empty means they come from the router.
/// </summary>
public sealed record AddressSettings(
    string AdapterName,
    string? Address,
    string? SubnetMask,
    string? Gateway,
    bool UsesDhcp,
    IReadOnlyList<string> ManualDnsServers);

public enum Ipv6Reachability
{
    NotTested,
    Connected,
    Failed,
}

/// <summary>Whether this PC has an internet-facing IPv6 address and whether it could use it to reach a site.</summary>
public sealed record Ipv6Facts(bool HasGlobalAddress, Ipv6Reachability Reachability);

/// <summary>
/// Judges how this PC's address is set up and whether IPv6 and address conflicts are getting in the way, with no machine
/// access so it can be tested with sample data.
/// </summary>
public static class AddressRules
{
    public const int ConflictLookbackDays = 30;
    private const int RepeatedConflicts = 3;

    /// <summary>Public DNS services people choose on purpose; a PC set to one of these is fine.</summary>
    private static readonly HashSet<string> WellKnownPublicDns =
    [
        "1.1.1.1", "1.0.0.1", "8.8.8.8", "8.8.4.4", "9.9.9.9", "149.112.112.112", "208.67.222.222", "208.67.220.220",
        "94.140.14.14", "94.140.15.15", "2606:4700:4700::1111", "2001:4860:4860::8888",
    ];

    // ── Automatic or set by hand ─────────────────────────────────────────────────────────────

    /// <summary>True when the router's address is inside the network the mask describes. Anything that doesn't parse as IPv4 counts as not on the network.</summary>
    public static bool IsOnSameNetwork(string address, string subnetMask, string gateway)
    {
        if (!IPAddress.TryParse(address, out var addressValue) || !IPAddress.TryParse(subnetMask, out var maskValue) || !IPAddress.TryParse(gateway, out var gatewayValue))
            return false;
        if (addressValue.AddressFamily != AddressFamily.InterNetwork || maskValue.AddressFamily != AddressFamily.InterNetwork || gatewayValue.AddressFamily != AddressFamily.InterNetwork)
            return false;

        var addressBytes = addressValue.GetAddressBytes();
        var maskBytes = maskValue.GetAddressBytes();
        var gatewayBytes = gatewayValue.GetAddressBytes();
        return addressBytes.Select((value, index) => (value & maskBytes[index]) == (gatewayBytes[index] & maskBytes[index])).All(matches => matches);
    }

    /// <summary>The DNS servers typed in for an adapter. Windows stores them in one text value separated by commas or spaces.</summary>
    public static IReadOnlyList<string> ParseNameServers(string? stored) =>
        (stored ?? string.Empty).Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static CheckResult JudgeSettings(AddressSettings? settings)
    {
        if (settings is null) return new CheckResult(CheckStatus.Warn, "There's no active adapter to check the address settings of.");
        if (settings.Address is null) return new CheckResult(CheckStatus.Pass, "This adapter has no IPv4 address yet, so there are no settings to check. The address check says why.");

        if (settings.Gateway is not null && settings.SubnetMask is not null && !IsOnSameNetwork(settings.Address, settings.SubnetMask, settings.Gateway))
            return new CheckResult(CheckStatus.Bad,
                "This PC's address and its router are on different networks, so traffic can't reach the router. That usually comes from leftover settings typed in by hand.");

        if (!settings.UsesDhcp)
            return new CheckResult(CheckStatus.Warn,
                "This PC's address was set by hand (a static address) instead of coming from the router. A static address that is out of date or wrong stops the connection working after the router changes or on another network.");

        var unusualDns = settings.ManualDnsServers.Where(server => !WellKnownPublicDns.Contains(server)).ToList();
        if (unusualDns.Count > 0)
            return new CheckResult(CheckStatus.Warn,
                $"This PC uses DNS servers that were set by hand ({string.Join(", ", unusualDns)}). If one of them is gone or wrong, websites stop loading even though the connection is fine.");

        return settings.ManualDnsServers.Count > 0
            ? new CheckResult(CheckStatus.Pass, $"This PC gets its address from the router and uses a public DNS you chose ({string.Join(", ", settings.ManualDnsServers)}), which is fine.")
            : new CheckResult(CheckStatus.Pass, "This PC gets its address and DNS servers automatically from your router.");
    }

    public static IReadOnlyList<ReportTable> BuildSettingsTables(AddressSettings? settings)
    {
        if (settings?.Address is null) return [];

        var rows = new List<ReportRow>
        {
            new(["Address", settings.UsesDhcp ? "Automatic (from the router)" : "Set by hand"]),
            new(["IP address", settings.Address]),
        };
        if (settings.SubnetMask is not null) rows.Add(new ReportRow(["Subnet mask", settings.SubnetMask]));
        if (settings.Gateway is not null) rows.Add(new ReportRow(["Router", settings.Gateway]));
        rows.Add(new ReportRow(["DNS servers", settings.ManualDnsServers.Count == 0 ? "Automatic (from the router)" : "Set by hand: " + string.Join(", ", settings.ManualDnsServers)]));

        return [new ReportTable($"Address settings on {settings.AdapterName}", ["Setting", "Value"], rows)];
    }

    public static string DescribeSettings(AddressSettings? settings) =>
        settings is null
            ? "No active adapter."
            : $"{settings.AdapterName}: address {settings.Address ?? "(none)"}, mask {settings.SubnetMask ?? "(none)"}, router {settings.Gateway ?? "(none)"}, " +
              $"{(settings.UsesDhcp ? "DHCP" : "static")}, manual DNS: {(settings.ManualDnsServers.Count == 0 ? "none" : string.Join(", ", settings.ManualDnsServers))}.";

    // ── IPv6 ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>An address the internet can reach: not this PC's own, not a private network's, not link-only.</summary>
    public static bool IsGlobalIPv6(IPAddress address) =>
        address.AddressFamily == AddressFamily.InterNetworkV6
        && !IPAddress.IsLoopback(address)
        && !address.IsIPv6LinkLocal
        && !address.IsIPv6SiteLocal
        && !address.IsIPv6Multicast
        && !address.IsIPv6UniqueLocal;

    public static CheckResult JudgeIpv6(Ipv6Facts facts)
    {
        if (!facts.HasGlobalAddress)
            return new CheckResult(CheckStatus.Pass, "This connection doesn't use IPv6, so sites are reached over IPv4, which works the same for you.");

        return facts.Reachability switch
        {
            Ipv6Reachability.Connected => new CheckResult(CheckStatus.Pass, "IPv6 is set up and could reach the internet, so sites that use it will load."),
            Ipv6Reachability.Failed => new CheckResult(CheckStatus.Warn,
                "This PC has an IPv6 address but couldn't connect to a site over it. Sites that prefer IPv6 stall for several seconds before falling back to IPv4, so some sites and games load slowly or not at all."),
            _ => new CheckResult(CheckStatus.NotChecked, "This PC has an IPv6 address, but there was nothing to test it against right now."),
        };
    }

    // ── Two devices with one address ─────────────────────────────────────────────────────────

    public static string BuildConflictQuery()
    {
        const long millisecondsPerDay = 86_400_000;
        return $"*[System[Provider[@Name='Tcpip'] and EventID=4199 and TimeCreated[timediff(@SystemTime) <= {ConflictLookbackDays * millisecondsPerDay}]]]";
    }

    public static CheckResult JudgeConflicts(IReadOnlyList<DateTime> times)
    {
        if (times.Count == 0)
            return new CheckResult(CheckStatus.Pass, $"Windows hasn't found two devices sharing an address in the last {ConflictLookbackDays} days.");

        var latest = times.Max().ToString("d MMM", CultureInfo.InvariantCulture);
        var status = times.Count >= RepeatedConflicts ? CheckStatus.Bad : CheckStatus.Warn;
        return new CheckResult(status,
            $"Windows found another device on your network using this PC's address {times.Count} {Plural(times.Count, "time", "times")} in the last {ConflictLookbackDays} days (latest: {latest}). " +
            "Each time, one of the two loses its connection until the clash is sorted out.");
    }

    public static IReadOnlyList<ReportTable> BuildConflictTables(IReadOnlyList<DateTime> times)
    {
        if (times.Count == 0) return [];

        var rows = times
            .GroupBy(time => time.Date)
            .OrderByDescending(day => day.Key)
            .Select(day => new ReportRow([day.Key.ToString("d MMM yyyy", CultureInfo.InvariantCulture), day.Count().ToString(CultureInfo.InvariantCulture)], ReportRowEmphasis.Notable))
            .ToList();
        return [new ReportTable($"Address clashes in the last {ConflictLookbackDays} days", ["Day", "Times"], rows,
            Note: "The other device's hardware address is left out of this list. A router that hands out addresses never gives the same one twice, so a clash usually means a device was set to a fixed address inside the range the router uses.")];
    }

    public static string DescribeConflicts(IReadOnlyList<DateTime> times) =>
        times.Count == 0 ? "No Tcpip event 4199 entries." : string.Join("; ", times.OrderByDescending(time => time).Select(time => $"{time:yyyy-MM-dd HH:mm}"));
}
