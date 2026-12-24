using System.Globalization;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// The replies to a run of pings, in the order they came back. <see cref="Target"/> is the plain-language name of what was
/// pinged. Lost pings aren't in <see cref="RoundTrips"/>; <see cref="Sent"/> says how many went out.
/// </summary>
public sealed record LatencyReading(string Target, int Sent, IReadOnlyList<long> RoundTrips)
{
    public int Received => RoundTrips.Count;
    public int Lost => Sent - Received;
    public double Average => RoundTrips.Count == 0 ? 0 : RoundTrips.Average();
    public long Fastest => RoundTrips.Count == 0 ? 0 : RoundTrips.Min();
    public long Slowest => RoundTrips.Count == 0 ? 0 : RoundTrips.Max();

    /// <summary>How much replies differ from one to the next. Steady is low; a choppy call or game shows as high.</summary>
    public double Jitter => RoundTrips.Count < 2
        ? 0
        : RoundTrips.Zip(RoundTrips.Skip(1), (earlier, later) => Math.Abs(later - earlier)).Average();
}

/// <summary>
/// Judges how quickly and steadily the connection answers, how fast it can send, and whether full-size packets get through,
/// with no machine access so it can be tested with sample data.
/// </summary>
public static class LatencyRules
{
    // A reply from the internet takes 10 to 60 ms on most home connections. A game or call feels the lag past 100.
    public const double SlowAverageMilliseconds = 100;
    public const double VerySlowAverageMilliseconds = 250;
    public const double ChoppyJitterMilliseconds = 30;

    // Reaching your own router should be near-instant on a cable and a little slower over Wi-Fi.
    public const double SlowRouterWiredMilliseconds = 15;
    public const double SlowRouterWirelessMilliseconds = 40;

    public const double GoodUploadMegabits = 5;
    public const double UsableUploadMegabits = 1;

    /// <summary>The biggest data a 1500-byte packet carries once its 28 bytes of addressing are taken off.</summary>
    public const int FullPacketPayload = 1472;
    public const int SmallestPayloadTested = 576;
    private const int PacketOverheadBytes = 28;
    private const int NormalReducedPayload = 1400;
    private const int SmallPayload = 1200;

    private const long SmallestMeaningfulLoadBytes = 500_000;

    public static CheckResult JudgeUnderLoad(long idleMilliseconds, long loadedMilliseconds, long bytesDownloaded)
    {
        if (bytesDownloaded < SmallestMeaningfulLoadBytes)
            return new CheckResult(CheckStatus.NotChecked, "The test download didn't get going, so there was no load to measure the delay under.");

        var times = $"{idleMilliseconds} ms idle → {loadedMilliseconds} ms while downloading";
        return (loadedMilliseconds - idleMilliseconds) switch
        {
            < 50 => new CheckResult(CheckStatus.Pass, $"Latency stays steady under load ({idleMilliseconds} ms idle, {loadedMilliseconds} ms while downloading) - no bufferbloat detected."),
            < 150 => new CheckResult(CheckStatus.Warn, $"Latency rises under load ({times}) - this can make video calls or games choppy when your connection is busy."),
            _ => new CheckResult(CheckStatus.Bad, $"Latency spikes heavily under load ({times}) - a classic sign of bufferbloat."),
        };
    }

    public static CheckResult JudgeResponseTime(LatencyReading router, LatencyReading internet, bool isWireless)
    {
        if (internet.Received == 0)
            return new CheckResult(CheckStatus.Warn, "No replies came back from the internet test server, so how quickly it answers couldn't be measured.");

        var average = internet.Average;
        var routerSlowLimit = isWireless ? SlowRouterWirelessMilliseconds : SlowRouterWiredMilliseconds;
        var routerKnown = router.Received > 0;
        var routerText = routerKnown ? $" (your router: {FormatMilliseconds(router.Average)})" : string.Empty;

        if (average >= VerySlowAverageMilliseconds)
            return new CheckResult(CheckStatus.Bad, $"The internet takes {average:0} ms to answer{routerText} - slow enough to make calls, games and page loads feel laggy.");

        if (routerKnown && router.Average > routerSlowLimit)
            return new CheckResult(CheckStatus.Warn,
                $"Your router takes {router.Average:0} ms to answer, which is slow for something in the same building. The delay is between this PC and the router, not your internet provider.");

        if (average >= SlowAverageMilliseconds)
            return new CheckResult(CheckStatus.Warn,
                $"The internet takes {average:0} ms to answer{routerText}. That's slow enough to notice in games and video calls. The delay is beyond your router.");

        if (internet.Jitter >= ChoppyJitterMilliseconds)
            return new CheckResult(CheckStatus.Warn,
                $"The internet answers in {average:0} ms on average, but the time swings by about {internet.Jitter:0} ms from one reply to the next. That makes calls and games choppy.");

        return new CheckResult(CheckStatus.Pass, $"The internet answers in {average:0} ms on average{routerText}, and the replies are steady.");
    }

    /// <summary>A ping reports whole milliseconds, so a router on the same cable often reads 0. "Under 1 ms" says what that means.</summary>
    private static string FormatMilliseconds(double milliseconds) => milliseconds < 1 ? "under 1 ms" : $"{milliseconds:0} ms";

    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<LatencyReading> readings)
    {
        if (readings.Count == 0) return [];

        var rows = readings.Select(reading => new ReportRow(
            [
                reading.Target,
                $"{reading.Received} of {reading.Sent}",
                reading.Received == 0 ? "-" : FormatMilliseconds(reading.Fastest),
                reading.Received == 0 ? "-" : FormatMilliseconds(reading.Average),
                reading.Received == 0 ? "-" : FormatMilliseconds(reading.Slowest),
                reading.Received < 2 ? "-" : $"{reading.Jitter:0} ms",
            ],
            reading.Lost > 0 ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal)).ToList();

        return [new ReportTable("Ping tests", ["Target", "Replies", "Fastest", "Average", "Slowest", "Swing"], rows,
            Note: "A ping measures how long a tiny message takes to go there and back. Swing is how much that time changes from one reply to the next.")];
    }

    public static string DescribeReadings(IReadOnlyList<LatencyReading> readings) =>
        string.Join(". ", readings.Select(reading =>
            $"{reading.Target}: {reading.Received}/{reading.Sent} replies, RTTs (ms): {(reading.RoundTrips.Count == 0 ? "none" : string.Join(", ", reading.RoundTrips))}"));

    // ── Upload speed ─────────────────────────────────────────────────────────────────────────

    public static CheckResult JudgeUpload(double megabitsPerSecond) => megabitsPerSecond switch
    {
        >= GoodUploadMegabits => new CheckResult(CheckStatus.Pass, $"Sending at {megabitsPerSecond:0} Mb/s - plenty for video calls, cloud backups and uploads."),
        >= UsableUploadMegabits => new CheckResult(CheckStatus.Warn, $"Sending at {megabitsPerSecond:0.#} Mb/s - enough for a video call, but slow for large uploads, backups and streaming yourself."),
        _ => new CheckResult(CheckStatus.Bad, $"Sending at only {megabitsPerSecond:0.##} Mb/s - too slow for a clear video call or for uploading anything large."),
    };

    // ── Packet size ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The biggest payload <paramref name="canSend"/> says gets through, found by halving the range. Starts by trying the
    /// largest, since on most connections that works and nothing more is needed. Returns 0 when even the smallest fails.
    /// </summary>
    public static int FindLargestPayload(Func<int, bool> canSend, int smallest, int largest)
    {
        if (canSend(largest)) return largest;
        if (!canSend(smallest)) return 0;

        var working = smallest;
        var failing = largest;
        while (failing - working > 1)
        {
            var middle = working + (failing - working) / 2;
            if (canSend(middle)) working = middle;
            else failing = middle;
        }
        return working;
    }

    public static CheckResult JudgePathSize(int largestPayload, bool plainPingWorks)
    {
        if (!plainPingWorks)
            return new CheckResult(CheckStatus.Warn, "No test packets came back at all, so the packet size couldn't be tested.");
        if (largestPayload == 0)
            return new CheckResult(CheckStatus.Warn,
                "Packets that must not be split weren't answered at any size, so the packet size couldn't be measured. Some networks block these tests on purpose.");

        var largestPacket = largestPayload + PacketOverheadBytes;
        if (largestPayload >= FullPacketPayload)
            return new CheckResult(CheckStatus.Pass, "Full-size packets (1500 bytes) get through to the internet, so nothing on the way is cutting them down.");
        if (largestPayload >= NormalReducedPayload)
            return new CheckResult(CheckStatus.Pass,
                $"The biggest packet that fits is {largestPacket} bytes, a little under the usual 1500. That's normal for DSL, VPNs and some fibre connections and doesn't cause trouble.");

        var status = largestPayload >= SmallPayload ? CheckStatus.Warn : CheckStatus.Bad;
        return new CheckResult(status,
            $"The biggest packet that fits is only {largestPacket} bytes, well under the usual 1500. When a connection's packet size is this small and the PC doesn't know, some sites and games hang while others load fine.");
    }

    public static IReadOnlyList<ReportTable> BuildPathSizeTables(int largestPayload)
    {
        if (largestPayload == 0) return [];

        var packet = largestPayload + PacketOverheadBytes;
        return [new ReportTable("Packet size to the internet", ["Measure", "Value"],
            [
                new ReportRow(["Biggest packet that fits", $"{packet.ToString(CultureInfo.InvariantCulture)} bytes"]),
                new ReportRow(["Usual size", "1500 bytes"]),
            ])];
    }
}
