using RoninVitals.Models;

namespace RoninVitals.Services;

public sealed record WakeEvent(DateTime Time, string Cause);

public static class SleepRules
{
    public const int WakeLookbackDays = 14;
    private static readonly string[] NetworkWakers = ["Ethernet", "Network", "Wi-Fi", "Wireless", "LAN"];

    // Reads "powercfg /requests": entries start with a [KIND] tag, under section headings.
    public static IReadOnlyList<string> ParseRequests(string output) =>
        output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.StartsWith('[') && line.Contains(']'))
            .Select(line =>
            {
                var end = line.IndexOf(']');
                var kind = line[1..end];
                var name = line[(end + 1)..].Trim();
                var bracket = name.LastIndexOf(" (", StringComparison.Ordinal);
                if (kind != "PROCESS" && bracket > 0) name = name[..bracket];
                return kind == "PROCESS" ? name[(name.LastIndexOf('\\') + 1)..] : name;
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static CheckResult JudgeRequests(IReadOnlyList<string> blockers) =>
        blockers.Count == 0
            ? new CheckResult(CheckStatus.Pass, "Nothing is asking Windows to stay awake right now.")
            : new CheckResult(CheckStatus.Warn, $"Something is keeping the PC or screen awake right now: {CheckText.Examples(blockers)}.");

    public static IReadOnlyList<string> ParseWakeDevices(string output) =>
        output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(line => !line.Equals("NONE", StringComparison.OrdinalIgnoreCase))
            .ToList();

    public static CheckResult JudgeWakeDevices(IReadOnlyList<string> devices)
    {
        if (devices.Count == 0) return new CheckResult(CheckStatus.Pass, "No device is allowed to wake this PC.");

        var suspects = devices.Where(device => NetworkWakers.Any(word => device.Contains(word, StringComparison.OrdinalIgnoreCase))).ToList();
        return suspects.Count > 0
            ? new CheckResult(CheckStatus.Warn, $"These can wake the PC on their own: {CheckText.Examples(suspects)}. If it wakes when you don't want it to, turn that off in Device Manager under the device's Power Management tab.")
            : new CheckResult(CheckStatus.Pass, $"Devices allowed to wake this PC: {CheckText.Examples(devices)}.");
    }

    public static CheckResult JudgeWakes(IReadOnlyList<WakeEvent> wakes)
    {
        if (wakes.Count == 0)
            return new CheckResult(CheckStatus.Pass, $"Windows hasn't recorded waking from sleep in the last {WakeLookbackDays} days.");

        var count = $"Woke from sleep {wakes.Count} {CheckText.Plural(wakes.Count, "time", "times")} in the last {WakeLookbackDays} days";
        var common = wakes.Where(wake => wake.Cause.Length > 0).GroupBy(wake => wake.Cause).OrderByDescending(group => group.Count()).FirstOrDefault();
        return new CheckResult(CheckStatus.Pass, common is null
            ? $"{count}. Windows didn't record what woke it."
            : $"{count}. The cause recorded most often: {common.Key}.");
    }

    public static IReadOnlyList<ReportTable> BuildWakeTables(IReadOnlyList<WakeEvent> wakes) => wakes.Count == 0 ? [] :
    [
        new ReportTable("Times the PC woke from sleep", ["When", "Cause"],
            wakes.Select(wake => new ReportRow([wake.Time.ToString("yyyy-MM-dd HH:mm"), wake.Cause.Length > 0 ? wake.Cause : "Not recorded"])).ToList()),
    ];
}
