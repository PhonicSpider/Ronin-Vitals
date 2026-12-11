using System.Globalization;
using RoninVitals.Models;
using static RoninVitals.Services.CheckText;

namespace RoninVitals.Services;

/// <summary>
/// Judges how often Windows made a full start (Kernel-General event 12), so a restart loop shows up. Fast Startup resumes
/// don't log this event, so these are genuine restarts and cold starts. Pure, so it can be tested with sample times.
/// </summary>
public static class StartHistoryRules
{
    public const int LookbackDays = 30;
    public const int RapidRestartCount = 4;
    public const int RestartLoopCount = 6;
    private const int TableRowLimit = 20;
    private static readonly TimeSpan RapidRestartWindow = TimeSpan.FromHours(1);

    public static string BuildQuery() =>
        $"*[System[Provider[@Name='Microsoft-Windows-Kernel-General'] and EventID=12 and {EventLogDiagnosticsService.WithinDays(LookbackDays)}]]";

    /// <summary>The most starts that fall inside any one hour, and when that hour began.</summary>
    public static (int Count, DateTime Began) FindBusiestHour(IReadOnlyList<DateTime> starts)
    {
        var ordered = starts.OrderBy(time => time).ToList();
        var best = (Count: 0, Began: DateTime.MinValue);
        var first = 0;
        for (var last = 0; last < ordered.Count; last++)
        {
            while (ordered[last] - ordered[first] > RapidRestartWindow) first++;
            var count = last - first + 1;
            if (count > best.Count) best = (count, ordered[first]);
        }
        return best;
    }

    public static CheckResult Judge(IReadOnlyList<DateTime> starts)
    {
        if (starts.Count == 0)
            return new CheckResult(CheckStatus.Pass, $"Windows hasn't logged a full start in the last {LookbackDays} days. It has been running since before then, or Windows hasn't recorded its starts.");

        var busiest = FindBusiestHour(starts);
        if (busiest.Count >= RapidRestartCount)
        {
            var status = busiest.Count >= RestartLoopCount ? CheckStatus.Bad : CheckStatus.Warn;
            return new CheckResult(status,
                $"Windows started {busiest.Count} times within an hour on {busiest.Began.ToString("d MMM", CultureInfo.InvariantCulture)}, which looks like a restart loop or repeated freezing. " +
                $"In all it made {starts.Count} full {Plural(starts.Count, "start", "starts")} in the last {LookbackDays} days.");
        }

        var latest = starts.Max().ToString("d MMM", CultureInfo.InvariantCulture);
        return new CheckResult(CheckStatus.Pass, $"Windows made {starts.Count} full {Plural(starts.Count, "start", "starts")} in the last {LookbackDays} days, the latest on {latest}, and none came close together.");
    }

    public static string Describe(IReadOnlyList<DateTime> starts) =>
        starts.Count == 0
            ? "No Kernel-General event 12 entries."
            : string.Join("; ", starts.OrderByDescending(time => time).Take(8).Select(time => time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));

    /// <summary>Each full start with the time since the one before it. A short gap is worth a look.</summary>
    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<DateTime> starts)
    {
        if (starts.Count == 0) return [];

        var ordered = starts.OrderBy(time => time).ToList();
        var rows = ordered
            .Select((time, index) =>
            {
                var gap = index == 0 ? (TimeSpan?)null : time - ordered[index - 1];
                var rapid = gap is { } span && span <= RapidRestartWindow;
                return new ReportRow([time.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture), gap is { } known ? DescribeGap(known) : "Earliest in this list"], rapid ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal);
            })
            .Reverse()
            .Take(TableRowLimit)
            .ToList();

        return [new ReportTable($"Full starts of Windows in the last {LookbackDays} days", ["Started", "Time since the start before"], rows,
            Note: "A full start is a restart or a start from fully off. A normal Shut down followed by switching on uses Fast Startup and isn't listed here. Several starts within the hour mean Windows was failing to stay up.")];
    }

    private static string DescribeGap(TimeSpan gap) =>
        gap.TotalHours >= 48 ? $"{(int)gap.TotalDays} days" :
        gap.TotalHours >= 1 ? $"{(int)gap.TotalHours} hours" :
        $"{(int)gap.TotalMinutes} minutes";
}
