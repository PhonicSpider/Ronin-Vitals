using System.Globalization;
using System.Net.NetworkInformation;
using RoninVitals.Models;
using static RoninVitals.Services.CheckText;

namespace RoninVitals.Services;

public enum AdapterKind
{
    Ethernet,
    WiFi,
    Mobile,
    Vpn,
    Virtual,
    Other,
}

/// <summary>One network adapter as Windows lists it. An address, router or speed Windows doesn't report is null or zero.</summary>
public sealed record AdapterInfo(
    string Name,
    string Description,
    AdapterKind Kind,
    bool IsUp,
    long SpeedBitsPerSecond,
    bool IsActive,
    string? Address,
    string? Gateway,
    IReadOnlyList<string> DnsServers);

/// <summary>How much an adapter has sent and received since the PC started, and how many packets were damaged or thrown away.</summary>
public sealed record AdapterTraffic(
    string AdapterName,
    long PacketsReceived,
    long PacketsSent,
    long ReceiveErrors,
    long SendErrors,
    long ReceiveDiscards,
    long SendDiscards);

/// <summary>
/// Names and judges the PC's network adapters (which one carries the traffic, whether a VPN is in the way, whether the
/// adapter is damaging packets), with no machine access so it can be tested with sample data.
/// </summary>
public static class AdapterRules
{
    /// <summary>Fewer packets than this since startup says too little about an adapter to judge its error rate.</summary>
    public const long MinimumPacketsToJudge = 10_000;

    private const long WarnErrorCount = 100;
    private const double WarnErrorRatio = 0.001;
    private const long BadErrorCount = 1000;
    private const double BadErrorRatio = 0.01;
    private const long BitsPerMegabit = 1_000_000;
    private const long BitsPerGigabit = 1_000_000_000;
    private const string NotAvailable = "-";

    // Software that adds an adapter for a VPN. Tailscale and ZeroTier are left out on purpose: they join PCs together
    // and don't normally carry a PC's ordinary internet traffic.
    private static readonly string[] VpnKeywords =
    [
        "VPN", "WireGuard", "Wintun", "TAP-Windows", "OpenVPN", "NordLynx", "AnyConnect", "Fortinet", "SonicWall",
        "GlobalProtect", "Pulse Secure", "Proton", "Mullvad", "Surfshark", "WARP", "IKEv2", "L2TP", "SSTP", "PPTP",
    ];

    private static readonly string[] VirtualKeywords =
        ["Virtual", "Hyper-V", "VMware", "VirtualBox", "vEthernet", "Bluetooth", "Wi-Fi Direct", "Tailscale", "ZeroTier", "Npcap", "Loopback"];

    /// <summary>Windows' own tunnels for IPv6; they are on all the time and aren't a VPN.</summary>
    private static readonly string[] BuiltInTunnels = ["Teredo", "ISATAP", "6to4", "IP-HTTPS"];

    public static AdapterKind ClassifyKind(NetworkInterfaceType type, string description)
    {
        if (BuiltInTunnels.Any(tunnel => description.Contains(tunnel, StringComparison.OrdinalIgnoreCase))) return AdapterKind.Virtual;
        if (VpnKeywords.Any(keyword => description.Contains(keyword, StringComparison.OrdinalIgnoreCase))) return AdapterKind.Vpn;
        if (VirtualKeywords.Any(keyword => description.Contains(keyword, StringComparison.OrdinalIgnoreCase))) return AdapterKind.Virtual;

        return type switch
        {
            NetworkInterfaceType.Wireless80211 => AdapterKind.WiFi,
            NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx => AdapterKind.Ethernet,
            NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2 => AdapterKind.Mobile,
            NetworkInterfaceType.Tunnel => AdapterKind.Vpn,
            NetworkInterfaceType.Ppp => description.Contains("PPPoE", StringComparison.OrdinalIgnoreCase) ? AdapterKind.Other : AdapterKind.Vpn,
            _ => AdapterKind.Other,
        };
    }

    public static string DescribeKind(AdapterKind kind) => kind switch
    {
        AdapterKind.Ethernet => "Wired (Ethernet)",
        AdapterKind.WiFi => "Wi-Fi",
        AdapterKind.Mobile => "Mobile data",
        AdapterKind.Vpn => "VPN",
        AdapterKind.Virtual => "Virtual",
        _ => "Other",
    };

    /// <summary>"1 Gbps", "866 Mbps", or a dash when the adapter reports no speed.</summary>
    public static string DescribeSpeed(long bitsPerSecond)
    {
        if (bitsPerSecond >= BitsPerGigabit) return $"{(bitsPerSecond / (double)BitsPerGigabit).ToString("0.#", CultureInfo.InvariantCulture)} Gbps";
        if (bitsPerSecond >= BitsPerMegabit) return $"{bitsPerSecond / BitsPerMegabit} Mbps";
        return NotAvailable;
    }

    // ── What this PC is connected through ────────────────────────────────────────────────────

    /// <summary>Opens the report by saying which connection carries the traffic. It never raises a problem; the checks after it do that.</summary>
    public static CheckResult JudgeSummary(IReadOnlyList<AdapterInfo> adapters)
    {
        var active = adapters.FirstOrDefault(adapter => adapter.IsActive);
        if (active is null)
            return new CheckResult(CheckStatus.Pass, "This PC has no active network connection right now, so the checks below look at why.");

        var speed = DescribeSpeed(active.SpeedBitsPerSecond);
        var speedNote = speed == NotAvailable ? string.Empty : $", {speed}";
        return new CheckResult(CheckStatus.Pass, $"Connected through {active.Name}: {DescribeKind(active.Kind)}{speedNote}. The adapters, addresses and DNS servers are listed below.");
    }

    /// <summary>Adapters that are working, plus real wired, Wi-Fi and mobile ones that aren't. Idle virtual and tunnel adapters are noise.</summary>
    public static bool IsWorthListing(AdapterInfo adapter) =>
        adapter.IsUp || adapter.Kind is AdapterKind.Ethernet or AdapterKind.WiFi or AdapterKind.Mobile;

    public static IReadOnlyList<ReportTable> BuildSummaryTables(IReadOnlyList<AdapterInfo> adapters)
    {
        var listed = adapters.Where(IsWorthListing).ToList();
        if (listed.Count == 0) return [];

        var rows = listed
            .OrderByDescending(adapter => adapter.IsActive)
            .ThenByDescending(adapter => adapter.IsUp)
            .ThenBy(adapter => adapter.Kind == AdapterKind.Virtual)
            .Select(adapter => new ReportRow(
                [
                    adapter.Name,
                    DescribeKind(adapter.Kind),
                    adapter.IsActive ? "In use" : adapter.IsUp ? "Connected" : "Not connected",
                    adapter.IsUp ? DescribeSpeed(adapter.SpeedBitsPerSecond) : NotAvailable,
                    adapter.Address ?? NotAvailable,
                    adapter.Gateway ?? NotAvailable,
                    adapter.DnsServers.Count == 0 ? NotAvailable : string.Join(", ", adapter.DnsServers),
                ],
                adapter.IsActive ? ReportRowEmphasis.Normal : ReportRowEmphasis.Muted))
            .ToList();

        return [new ReportTable("Network adapters on this PC", ["Adapter", "Type", "Status", "Speed", "Address", "Router", "DNS servers"], rows,
            Note: "These addresses are private ones used inside your home or office network. Your public address isn't shown.")];
    }

    // ── VPN ──────────────────────────────────────────────────────────────────────────────────

    public static CheckResult JudgeVpn(IReadOnlyList<AdapterInfo> adapters)
    {
        var vpns = adapters.Where(adapter => adapter.Kind == AdapterKind.Vpn && adapter.IsUp).Select(adapter => adapter.Description).Distinct().ToList();
        if (vpns.Count == 0)
            return new CheckResult(CheckStatus.Pass, "No VPN connection is active, so your traffic goes straight out.");

        return new CheckResult(CheckStatus.Warn,
            $"A VPN is active ({Examples(vpns, 2)}). Your traffic goes through it, which slows the connection and makes some sites and games refuse you. " +
            "If the problem started with it, disconnect the VPN and test again.");
    }

    public static string DescribeAdapters(IReadOnlyList<AdapterInfo> adapters) =>
        adapters.Count == 0
            ? "No adapters returned."
            : string.Join("; ", adapters.Select(adapter =>
                $"{adapter.Name}: {DescribeKind(adapter.Kind)}, {(adapter.IsActive ? "in use" : adapter.IsUp ? "up" : "down")}, {DescribeSpeed(adapter.SpeedBitsPerSecond)}"));

    // ── Packet errors ────────────────────────────────────────────────────────────────────────

    public static CheckResult JudgeTraffic(AdapterTraffic? traffic)
    {
        if (traffic is null) return new CheckResult(CheckStatus.Warn, "There's no active adapter to read packet errors from.");

        var total = traffic.PacketsReceived + traffic.PacketsSent;
        var errors = traffic.ReceiveErrors + traffic.SendErrors;
        if (total < MinimumPacketsToJudge)
            return new CheckResult(CheckStatus.Pass, $"{traffic.AdapterName} hasn't carried enough traffic since the PC started to judge its error rate.");

        var ratio = errors / (double)total;
        var percent = ratio.ToString("P2", CultureInfo.InvariantCulture);
        if (errors >= BadErrorCount && ratio >= BadErrorRatio)
            return new CheckResult(CheckStatus.Bad,
                $"{traffic.AdapterName} has damaged {errors:N0} of {total:N0} packets ({percent}) since the PC started. A bad cable, a loose plug or a failing adapter does this.");
        if (errors >= WarnErrorCount && ratio >= WarnErrorRatio)
            return new CheckResult(CheckStatus.Warn,
                $"{traffic.AdapterName} has damaged {errors:N0} of {total:N0} packets ({percent}) since the PC started - more than a healthy connection should.");

        return errors == 0
            ? new CheckResult(CheckStatus.Pass, $"{traffic.AdapterName} hasn't damaged any of the {total:N0} packets it has carried since the PC started.")
            : new CheckResult(CheckStatus.Pass, $"{traffic.AdapterName} has damaged only {errors:N0} of {total:N0} packets ({percent}) since the PC started, which is normal.");
    }

    public static IReadOnlyList<ReportTable> BuildTrafficTables(AdapterTraffic? traffic)
    {
        if (traffic is null) return [];

        ReportRow Row(string counter, long value, bool isProblem = false) =>
            new([counter, value.ToString("N0", CultureInfo.InvariantCulture)], isProblem && value > 0 ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal);

        return [new ReportTable($"Traffic on {traffic.AdapterName} since the PC started", ["Counter", "Packets"],
            [
                Row("Received", traffic.PacketsReceived),
                Row("Sent", traffic.PacketsSent),
                Row("Received damaged", traffic.ReceiveErrors, isProblem: true),
                Row("Sent damaged", traffic.SendErrors, isProblem: true),
                Row("Received but thrown away", traffic.ReceiveDiscards),
                Row("Sent but thrown away", traffic.SendDiscards),
            ],
            Note: "Packets Windows throws away are usually a firewall or a busy moment, so only the damaged ones are judged.")];
    }

    public static string DescribeTraffic(AdapterTraffic? traffic) =>
        traffic is null
            ? "No active adapter."
            : $"{traffic.AdapterName}: received {traffic.PacketsReceived:N0}, sent {traffic.PacketsSent:N0}, receive errors {traffic.ReceiveErrors:N0}, " +
              $"send errors {traffic.SendErrors:N0}, discarded {traffic.ReceiveDiscards:N0}/{traffic.SendDiscards:N0}.";
}
