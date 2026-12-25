using System.Globalization;
using RoninVitals.Models;
using static RoninVitals.Services.CheckText;

namespace RoninVitals.Services;

/// <summary>One time Windows logged a Wi-Fi disconnect (event 8003) or a failed connection attempt (8002).</summary>
public sealed record WifiDisconnectEvent(DateTime Time, string Adapter, bool WasFailedConnect, int ReasonCode);

/// <summary>Why a Wi-Fi connection ended, in the groups that matter for "is my Wi-Fi dropping?".</summary>
public enum DisconnectCause
{
    /// <summary>You, or a program you used, disconnected it.</summary>
    ChosenByYou,

    /// <summary>Windows ended it on purpose, usually because a cable took over.</summary>
    WindowsPolicy,

    /// <summary>The Wi-Fi driver ended it. Normal around sleep and the radio switching off; a pattern points at the driver.</summary>
    Driver,

    /// <summary>The connection was lost.</summary>
    Dropped,

    /// <summary>Windows tried to connect and couldn't.</summary>
    ConnectFailed,
}

/// <summary>
/// Judges Wi-Fi readings (signal, band, speed, security, crowding and the disconnect history), with no machine access so it
/// can be tested with sample data. The text that gets the readings lives in <see cref="WifiDiagnosticsService"/>.
/// </summary>
public static class WifiRules
{
    /// <summary>
    /// A Wi-Fi setting worth changing isn't a problem today on a PC using a cable: it is still said, without the warning. The
    /// checks still run there, as that PC's Wi-Fi may be why it is on a cable.
    /// </summary>
    public static CheckResult SoftenOnCable(CheckResult result, bool onCable) => onCable && result.Status == CheckStatus.Warn
        ? result with { Status = CheckStatus.Pass, ResultText = $"You're on a cable, so this isn't affecting you now. If you use Wi-Fi on this PC: {result.ResultText}" }
        : result;

    public const int StrongSignalPercent = 70;
    public const int WeakSignalPercent = 40;

    /// <summary>A link slower than this is noticeable for anything beyond browsing.</summary>
    public const int LowLinkRateMegabits = 50;
    public const int VeryLowLinkRateMegabits = 20;

    /// <summary>Networks fainter than this barely reach this PC, so they don't crowd its channel.</summary>
    private const int FaintSignalPercent = 20;
    private const int CrowdedChannelCount = 3;
    private const int Channel24Overlap = 4;
    private const int AltBandSignalPercent = 40;
    private const string NoWifiAdapterMessage = "No Wi-Fi adapter found on this system - nothing to check here.";
    private const string NotConnectedMessage = "Not currently connected to a Wi-Fi network.";

    // For checks that only describe a live connection. The signal check already raises the "not connected" warning, so
    // these say so without repeating it as another warning (and without showing advice that has nothing to do with it).
    private const string NothingToJudgeMessage = "Not connected to Wi-Fi right now, so there's no connection to look at. Connect and run this again.";

    private static readonly int[] NonOverlapping24Channels = [1, 6, 11];
    private static readonly string[] LegacyRadioTypes = ["802.11a", "802.11b", "802.11g"];

    // ── When Windows won't say ───────────────────────────────────────────────────────────────

    /// <summary>The result for a Wi-Fi check that can't run, or null when <c>netsh</c> did answer.</summary>
    public static CheckResult? ExplainUnavailable(WlanAccess access, string whatWasNeeded) => access switch
    {
        WlanAccess.NoWirelessAdapter => new CheckResult(CheckStatus.Pass, NoWifiAdapterMessage),
        WlanAccess.NeedsLocation => new CheckResult(CheckStatus.Warn,
            $"Windows is hiding nearby Wi-Fi details from programs because Location is switched off, so {whatWasNeeded} can't be read. " +
            "Turn on Settings > Privacy & security > Location (and \"Let desktop apps access your location\"), then run this again."),
        WlanAccess.NeedsAdministrator => new CheckResult(CheckStatus.Warn,
            $"Windows only lets an administrator read {whatWasNeeded}, so it couldn't be checked. Run Ronin Vitals as administrator and try again."),
        _ => null,
    };

    // ── Signal ───────────────────────────────────────────────────────────────────────────────

    public static CheckResult JudgeSignal(WifiLink? link)
    {
        if (link is null || !link.IsConnected) return new CheckResult(CheckStatus.Warn, NotConnectedMessage);
        if (link.SignalPercent is not { } signal) return new CheckResult(CheckStatus.NotChecked, "Couldn't read Wi-Fi signal strength.");

        return signal switch
        {
            >= StrongSignalPercent => new CheckResult(CheckStatus.Pass, $"Signal is strong ({signal}%)."),
            >= WeakSignalPercent => new CheckResult(CheckStatus.Warn, $"Signal is weaker than expected for this room ({signal}%)."),
            _ => new CheckResult(CheckStatus.Bad, $"Signal is very weak ({signal}%) - move closer to the router."),
        };
    }

    // ── The Wi-Fi switch ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Whether the Wi-Fi radio is on. A radio that's off only matters when nothing else is connected, so
    /// <paramref name="hasOtherConnection"/> says whether another adapter is carrying traffic.
    /// </summary>
    public static CheckResult JudgeRadio(WifiLink link, bool hasOtherConnection)
    {
        var hardwareOff = link.RadioHardwareOn == false;
        var softwareOff = link.RadioSoftwareOn == false;
        if (!hardwareOff && !softwareOff)
            return new CheckResult(CheckStatus.Pass, "The Wi-Fi radio is switched on.");

        var how = hardwareOff
            ? "with the PC's own Wi-Fi switch or key (on a laptop, often Fn plus a key with an antenna on it)"
            : "in Windows (Airplane mode, or the Wi-Fi tile in the taskbar's quick settings)";
        return hasOtherConnection
            ? new CheckResult(CheckStatus.Pass, $"Wi-Fi is switched off {how}, but this PC is connected another way, so nothing is missing.")
            : new CheckResult(CheckStatus.Bad, $"Wi-Fi is switched off {how}, and nothing else is connected. Switch it back on to get online.");
    }

    // ── Band, standard and speed ─────────────────────────────────────────────────────────────

    public static CheckResult JudgeLinkQuality(WifiLink? link, IReadOnlyList<NearbyNetwork> nearby)
    {
        if (link is null || !link.IsConnected) return new CheckResult(CheckStatus.Pass, NothingToJudgeMessage);

        var description = DescribeConnection(link);
        var rate = link.SlowestRateMegabits;

        if (link.RadioType is { } radioType && LegacyRadioTypes.Contains(radioType, StringComparer.OrdinalIgnoreCase))
            return new CheckResult(CheckStatus.Warn,
                $"This PC is connected using the old {radioType} standard ({description}), which tops out at 54 Mbps and is slow and easily disturbed. Your router or this PC's Wi-Fi adapter is the limit.");

        if (rate is { } slowest and < LowLinkRateMegabits)
            return new CheckResult(slowest < VeryLowLinkRateMegabits ? CheckStatus.Bad : CheckStatus.Warn,
                $"The link between this PC and your router is only running at {slowest} Mbps ({description}). That is slow enough to hold back streaming and downloads, whatever your internet plan is.");

        if (link.Band == WlanOutput.Band24 && FindOwnNetworkOnFasterBand(link, nearby) is { } fasterBand)
            return new CheckResult(CheckStatus.Warn,
                $"This PC is on the slower, more crowded {WlanOutput.Band24} band, and your router also offers {fasterBand}. If you're in the same room or one away, switching to {fasterBand} is usually faster and steadier.");

        var speed = rate is { } known ? $" at {known} Mbps" : string.Empty;
        var bandNote = link.Band == WlanOutput.Band24 ? $" The {WlanOutput.Band24} band reaches further but is slower and more crowded than 5 GHz." : string.Empty;
        return new CheckResult(CheckStatus.Pass, $"Connected on {description}{speed}.{bandNote}");
    }

    private static string DescribeConnection(WifiLink link)
    {
        var parts = new List<string>();
        if (link.Band is not null) parts.Add(link.Band);
        if (link.Channel is { } channel) parts.Add($"channel {channel}");
        if (link.RadioType is not null) parts.Add(link.RadioType);
        return parts.Count == 0 ? "Wi-Fi" : string.Join(", ", parts);
    }

    /// <summary>The faster band the same network name is also broadcast on, when it is strong enough here to be worth using.</summary>
    private static string? FindOwnNetworkOnFasterBand(WifiLink link, IReadOnlyList<NearbyNetwork> nearby)
    {
        if (link.Ssid is null) return null;
        return nearby
            .Where(network => network.Ssid.Equals(link.Ssid, StringComparison.OrdinalIgnoreCase)
                              && network.Band != WlanOutput.Band24
                              && network.SignalPercent >= AltBandSignalPercent)
            .OrderByDescending(network => network.SignalPercent)
            .Select(network => network.Band)
            .FirstOrDefault();
    }

    // ── Security ─────────────────────────────────────────────────────────────────────────────

    public static CheckResult JudgeSecurity(WifiLink? link)
    {
        if (link is null || !link.IsConnected) return new CheckResult(CheckStatus.Pass, NothingToJudgeMessage);

        var authentication = link.Authentication ?? string.Empty;
        var cipher = link.Cipher ?? string.Empty;
        if (authentication.Length == 0) return new CheckResult(CheckStatus.NotChecked, "Couldn't read how this Wi-Fi network is secured.");

        if (authentication.Equals("Open", StringComparison.OrdinalIgnoreCase) && cipher.Equals("None", StringComparison.OrdinalIgnoreCase))
            return new CheckResult(CheckStatus.Warn,
                "This Wi-Fi network is open (no password), so anyone nearby can see what you send over it. Open networks, such as guest and hotspot networks, are also often slower and drop people.");

        if (cipher.Contains("WEP", StringComparison.OrdinalIgnoreCase) || authentication.Equals("Shared", StringComparison.OrdinalIgnoreCase))
            return new CheckResult(CheckStatus.Bad, "This Wi-Fi network uses WEP, an old kind of security that can be broken in minutes and holds speeds down. The router should be changed to WPA2 or WPA3.");

        var isOldWpa = authentication.StartsWith("WPA", StringComparison.OrdinalIgnoreCase)
                       && !authentication.StartsWith("WPA2", StringComparison.OrdinalIgnoreCase)
                       && !authentication.StartsWith("WPA3", StringComparison.OrdinalIgnoreCase);
        if (isOldWpa || cipher.Equals("TKIP", StringComparison.OrdinalIgnoreCase))
            return new CheckResult(CheckStatus.Warn,
                $"This Wi-Fi network uses older security ({authentication}{(cipher.Length > 0 ? ", " + cipher : "")}), which limits Wi-Fi to about 54 Mbps and can make connections unstable. The router should be set to WPA2 (AES) or WPA3.");

        var cipherNote = cipher.Length > 0 ? $", {cipher}" : string.Empty;
        return new CheckResult(CheckStatus.Pass, $"This Wi-Fi network is secured with {authentication}{cipherNote}.");
    }

    // ── Crowded channels ─────────────────────────────────────────────────────────────────────

    private sealed record ChannelCounts(int SameChannel, int Overlapping);

    private static ChannelCounts CountCompetitors(WifiLink link, IReadOnlyList<NearbyNetwork> nearby)
    {
        var others = nearby
            .Where(network => network.SignalPercent >= FaintSignalPercent
                              && network.Band == link.Band
                              && !network.Ssid.Equals(link.Ssid, StringComparison.OrdinalIgnoreCase)) // your own router's other radios aren't interference
            .ToList();

        var same = others.Count(network => network.Channel == link.Channel);
        var overlapping = link.Band == WlanOutput.Band24
            ? others.Count(network => network.Channel != link.Channel && Math.Abs(network.Channel - link.Channel!.Value) <= Channel24Overlap)
            : 0;
        return new ChannelCounts(same, overlapping);
    }

    public static CheckResult JudgeInterference(WifiLink? link, IReadOnlyList<NearbyNetwork> nearby)
    {
        if (link is null || !link.IsConnected)
            return new CheckResult(CheckStatus.Warn, "Not connected to Wi-Fi right now, so there's no channel to check for interference.");
        if (link.Channel is not { } ownChannel)
            return new CheckResult(CheckStatus.NotChecked, "Couldn't determine which Wi-Fi channel you're on.");
        if (nearby.Count == 0)
            return new CheckResult(CheckStatus.NotChecked, "Windows didn't list any Wi-Fi networks in its scan, so crowding on your channel couldn't be judged.");

        var counts = CountCompetitors(link, nearby);
        var competitors = counts.SameChannel + counts.Overlapping;
        var offChannel = link.Band == WlanOutput.Band24 && !NonOverlapping24Channels.Contains(ownChannel);

        if (competitors >= CrowdedChannelCount)
            return new CheckResult(CheckStatus.Warn,
                $"{DescribeCompetitors(counts)} - that can cause interference and slow or dropped connections.");

        if (offChannel && competitors >= 1)
            return new CheckResult(CheckStatus.Warn,
                $"Your router is on {WlanOutput.Band24} channel {ownChannel}, which overlaps the channels beside it, and {DescribeCompetitors(counts).ToLowerInvariant()}. Channels 1, 6 and 11 are the ones that don't overlap.");

        return competitors == 0
            ? new CheckResult(CheckStatus.Pass, "No other networks are sharing or overlapping your Wi-Fi channel.")
            : new CheckResult(CheckStatus.Pass, $"{competitors} nearby {Plural(competitors, "network", "networks")} share or overlap your channel - not enough to worry about.");
    }

    private static string DescribeCompetitors(ChannelCounts counts)
    {
        var shared = $"{counts.SameChannel} nearby {Plural(counts.SameChannel, "network shares", "networks share")} your Wi-Fi channel";
        return counts.Overlapping == 0
            ? shared
            : $"{shared} and {counts.Overlapping} more {Plural(counts.Overlapping, "overlaps", "overlap")} it";
    }

    /// <summary>How many networks are on each channel nearby. Other networks' names are left out: they belong to the neighbours.</summary>
    public static IReadOnlyList<ReportTable> BuildChannelTables(WifiLink? link, IReadOnlyList<NearbyNetwork> nearby)
    {
        if (link is null || nearby.Count == 0) return [];

        var rows = nearby
            .GroupBy(network => (network.Band, network.Channel))
            .OrderBy(group => BandOrder(group.Key.Band))
            .ThenBy(group => group.Key.Channel)
            .Select(group =>
            {
                var isOwn = group.Key.Band == link.Band && group.Key.Channel == link.Channel;
                var strongest = group.Max(network => network.SignalPercent);
                var crowded = group.Count() >= CrowdedChannelCount;
                return new ReportRow(
                    [
                        group.Key.Band,
                        isOwn ? $"{group.Key.Channel} (yours)" : group.Key.Channel.ToString(CultureInfo.InvariantCulture),
                        group.Count().ToString(CultureInfo.InvariantCulture),
                        $"{strongest}%",
                    ],
                    isOwn || crowded ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal);
            })
            .ToList();

        return [new ReportTable("Wi-Fi networks nearby, by channel", ["Band", "Channel", "Networks", "Strongest signal"], rows,
            Note: "Each network counts once per access point, so one router with two bands shows up twice. Networks that share a channel take turns, which slows all of them.")];
    }

    private static int BandOrder(string band) => band switch { WlanOutput.Band24 => 0, WlanOutput.Band5 => 1, _ => 2 };

    /// <summary>Your connection's details as a short table, for the report.</summary>
    public static IReadOnlyList<ReportTable> BuildLinkTables(WifiLink? link)
    {
        if (link is null || !link.IsConnected) return [];

        var rows = new List<ReportRow>();
        void Add(string setting, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) rows.Add(new ReportRow([setting, value]));
        }

        Add("Adapter", link.AdapterName);
        Add("Band", link.Band);
        Add("Channel", link.Channel?.ToString(CultureInfo.InvariantCulture));
        Add("Standard", link.RadioType);
        Add("Signal", link.SignalPercent is { } signal ? $"{signal}%" : null);
        Add("Speed to the router", FormatRates(link));
        Add("Security", string.Join(", ", new[] { link.Authentication, link.Cipher }.Where(text => !string.IsNullOrWhiteSpace(text))));

        return rows.Count == 0 ? [] : [new ReportTable("This PC's Wi-Fi connection", ["Setting", "Value"], rows)];
    }

    private static string? FormatRates(WifiLink link) =>
        link.ReceiveMegabits is { } receive && link.TransmitMegabits is { } transmit
            ? $"{receive} Mbps receiving, {transmit} Mbps sending"
            : link.SlowestRateMegabits is { } single ? $"{single} Mbps" : null;

    // ── The disconnect history ───────────────────────────────────────────────────────────────

    public const int LookbackDays = 7;

    /// <summary>How many drops in the last day count as a real problem. One or two can be sleep or moving networks.</summary>
    public const int ManyDrops = 4;

    /// <summary>The driver ending a connection is normal now and then; this many in a day is a pattern.</summary>
    private const int RepeatedDriverStops = 3;

    private const string WlanOperationalLog = "Microsoft-Windows-WLAN-AutoConfig/Operational";

    public static string LogName => WlanOperationalLog;

    public static string BuildQuery()
    {
        const long millisecondsPerDay = 86_400_000;
        return $"*[System[(EventID=8002 or EventID=8003) and TimeCreated[timediff(@SystemTime) <= {LookbackDays * millisecondsPerDay}]]]";
    }

    /// <summary>Windows also logs the virtual adapter it creates for Wi-Fi Direct and sharing. It isn't the connection you use.</summary>
    public static bool IsRealAdapter(string adapterName) =>
        !adapterName.Contains("Virtual", StringComparison.OrdinalIgnoreCase) && !adapterName.Contains("Wi-Fi Direct", StringComparison.OrdinalIgnoreCase);

    /// <summary>Windows' own reason numbers for a disconnect: 0 the driver, 2 the user, 5 a policy. Anything else is treated as a lost connection.</summary>
    public static DisconnectCause Classify(WifiDisconnectEvent entry) => entry.WasFailedConnect
        ? DisconnectCause.ConnectFailed
        : entry.ReasonCode switch
        {
            2 => DisconnectCause.ChosenByYou,
            5 => DisconnectCause.WindowsPolicy,
            0 => DisconnectCause.Driver,
            _ => DisconnectCause.Dropped,
        };

    public static string DescribeCause(DisconnectCause cause) => cause switch
    {
        DisconnectCause.ChosenByYou => "You or a program disconnected it",
        DisconnectCause.WindowsPolicy => "Windows ended it on purpose, usually because a cable connection took over",
        DisconnectCause.Driver => "The Wi-Fi driver ended it (normal around sleep or the radio switching off)",
        DisconnectCause.ConnectFailed => "Windows tried to connect and couldn't",
        _ => "The connection was lost",
    };

    public static CheckResult JudgeDisconnects(IReadOnlyList<WifiDisconnectEvent> events, DateTime now)
    {
        var recent = events
            .Where(entry => IsRealAdapter(entry.Adapter) && entry.Time >= now.AddDays(-1))
            .Select(Classify)
            .ToList();

        var drops = recent.Count(cause => cause is DisconnectCause.Dropped or DisconnectCause.ConnectFailed);
        var driverStops = recent.Count(cause => cause == DisconnectCause.Driver);

        if (drops >= ManyDrops)
            return new CheckResult(CheckStatus.Bad, $"Windows logged {drops} Wi-Fi drops or failed connections in the last 24 hours - your Wi-Fi really is dropping.");

        if (drops > 0 || driverStops >= RepeatedDriverStops)
        {
            var count = drops + driverStops;
            return new CheckResult(CheckStatus.Warn,
                $"Windows logged {count} Wi-Fi disconnect or failed-connection {Plural(count, "event", "events")} in the last 24 hours - sleeping or switching networks also does this, so it may be normal.");
        }

        return recent.Count == 0
            ? new CheckResult(CheckStatus.Pass, "Windows hasn't logged any Wi-Fi disconnects in the last 24 hours.")
            : new CheckResult(CheckStatus.Pass,
                $"Windows logged {recent.Count} Wi-Fi {Plural(recent.Count, "disconnect", "disconnects")} in the last 24 hours, but you or Windows chose {Plural(recent.Count, "it", "them")} " +
                $"(for example when a cable connection took over), so {Plural(recent.Count, "it wasn't a drop", "none were drops")}.");
    }

    public static IReadOnlyList<ReportTable> BuildDisconnectTables(IReadOnlyList<WifiDisconnectEvent> events)
    {
        const int maxRows = 40;
        var real = events.Where(entry => IsRealAdapter(entry.Adapter)).OrderByDescending(entry => entry.Time).ToList();
        if (real.Count == 0) return [];

        var rows = real.Take(maxRows)
            .Select(entry =>
            {
                var cause = Classify(entry);
                var emphasis = cause switch
                {
                    DisconnectCause.Dropped or DisconnectCause.ConnectFailed => ReportRowEmphasis.Notable,
                    DisconnectCause.Driver => ReportRowEmphasis.Normal,
                    _ => ReportRowEmphasis.Muted,
                };
                return new ReportRow([entry.Time.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture), DescribeCause(cause)], emphasis);
            })
            .ToList();

        var left = events.Count - real.Count;
        var note = left > 0
            ? $"{left} {Plural(left, "entry for", "entries for")} Wi-Fi Direct, a virtual adapter Windows adds for sharing, {Plural(left, "is", "are")} left out because it isn't the connection you use."
            : null;
        return [new ReportTable($"Wi-Fi disconnects in the last {LookbackDays} days", ["When", "What happened"], rows, Note: note)];
    }

    public static string DescribeDisconnects(IReadOnlyList<WifiDisconnectEvent> events) =>
        events.Count == 0
            ? $"No WLAN-AutoConfig events 8002 or 8003 in the last {LookbackDays} days."
            : string.Join("; ", events.OrderByDescending(entry => entry.Time).Take(20).Select(entry =>
                $"{entry.Time:yyyy-MM-dd HH:mm} {(entry.WasFailedConnect ? "8002" : "8003")} code {entry.ReasonCode} on {entry.Adapter}"));
}
