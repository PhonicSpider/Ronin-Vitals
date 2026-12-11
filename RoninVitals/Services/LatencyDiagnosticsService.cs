using System.Net.NetworkInformation;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// Read-only timing checks: how quickly and steadily the router and the internet answer, and how big a packet can travel
/// to the internet whole. How the readings are judged lives in <see cref="LatencyRules"/>.
/// </summary>
public static class LatencyDiagnosticsService
{
    private const string InternetHost = "1.1.1.1"; // Cloudflare's public resolver
    private const string InternetName = "The internet (1.1.1.1)";
    private const int PingCount = 10;
    private const int PingTimeoutMilliseconds = 1000;
    private const int PingPauseMilliseconds = 100;

    private static LatencyReading ToReading(string target, IReadOnlyList<long?> roundTrips) =>
        new(target, roundTrips.Count, roundTrips.OfType<long>().ToList());

    /// <summary>Pings the router and the internet the same number of times and reports how fast and how steady the replies are.</summary>
    public static CheckResult CheckResponseTime()
    {
        var adapter = ActiveAdapter.Find();
        var gateway = ActiveAdapter.FindIPv4Gateway(adapter);
        var techCommand = $"Test-Connection {gateway?.ToString() ?? "<router>"} -Count {PingCount}; Test-Connection {InternetHost} -Count {PingCount}";

        var router = gateway is null
            ? new LatencyReading("Your router", 0, [])
            : ToReading("Your router", PingProbe.Sample(gateway.ToString(), PingCount, PingTimeoutMilliseconds, PingPauseMilliseconds));
        var internet = ToReading(InternetName, PingProbe.Sample(InternetHost, PingCount, PingTimeoutMilliseconds, PingPauseMilliseconds));

        var readings = router.Sent == 0 ? [internet] : new List<LatencyReading> { router, internet };
        var isWireless = adapter?.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
        return LatencyRules.JudgeResponseTime(router, internet, isWireless) with
        {
            TechCommand = techCommand,
            TechDetail = LatencyRules.DescribeReadings(readings),
            Tables = LatencyRules.BuildTables(readings),
        };
    }

    /// <summary>Finds the biggest packet that reaches the internet without being split. A path that quietly shrinks packets makes some sites and games hang.</summary>
    public static CheckResult CheckPathSize()
    {
        const string techCommand = $"ping -f -l 1472 {InternetHost}  (then smaller sizes until one gets through)";
        var plainPingWorks = PingProbe.MeasureMilliseconds(InternetHost, PingTimeoutMilliseconds) is not null;
        if (!plainPingWorks)
            return LatencyRules.JudgePathSize(largestPayload: 0, plainPingWorks: false) with { TechCommand = techCommand, TechDetail = $"No plain reply from {InternetHost}." };

        var largestPayload = LatencyRules.FindLargestPayload(
            payload => PingProbe.CanSendUnsplit(InternetHost, payload, PingTimeoutMilliseconds),
            LatencyRules.SmallestPayloadTested,
            LatencyRules.FullPacketPayload);

        return LatencyRules.JudgePathSize(largestPayload, plainPingWorks: true) with
        {
            TechCommand = techCommand,
            TechDetail = largestPayload == 0 ? $"No unsplit ping of {LatencyRules.SmallestPayloadTested} bytes or more was answered." : $"Largest unsplit ping payload that was answered: {largestPayload} bytes.",
            Tables = LatencyRules.BuildPathSizeTables(largestPayload),
        };
    }
}
