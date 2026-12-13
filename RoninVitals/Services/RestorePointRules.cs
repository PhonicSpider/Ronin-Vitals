using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>A restore point Windows lists: what it was called and when it was made.</summary>
public sealed record RestorePointRecord(string Description, DateTime CreatedUtc);

/// <summary>Decides, from what Windows lists afterwards, whether a restore point was really made.</summary>
public static class RestorePointRules
{
    /// <summary>Windows makes at most one restore point per day unless the person changed that setting.</summary>
    public static readonly TimeSpan DefaultMinimumGap = TimeSpan.FromMinutes(1440);

    /// <summary>Leeway for the clock stamps Windows puts on a point that was just made.</summary>
    private static readonly TimeSpan CreationLeeway = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Windows answers "success" even when it skips a restore point because one was made recently, so the answer
    /// alone proves nothing. A point with our name, made since the call began, is the only proof.
    /// </summary>
    public static RestorePointOutcome Classify(
        IReadOnlyList<RestorePointRecord> points,
        string description,
        DateTime startedUtc,
        DateTime nowUtc,
        TimeSpan minimumGap)
    {
        var made = points.Any(point =>
            string.Equals(point.Description, description, StringComparison.OrdinalIgnoreCase)
            && point.CreatedUtc >= startedUtc - CreationLeeway);
        if (made) return RestorePointOutcome.Created;

        var madeRecently = minimumGap > TimeSpan.Zero && points.Any(point => nowUtc - point.CreatedUtc < minimumGap);
        return madeRecently ? RestorePointOutcome.Throttled : RestorePointOutcome.Failed;
    }

    /// <summary>
    /// What to tell the person before they approve a change: when Windows made its last restore point is too recent for
    /// it to make a new one, so the change relies on that earlier point. Null when a new point can be made.
    /// </summary>
    public static string? EarlierPointNotice(IReadOnlyList<RestorePointRecord> points, DateTime nowUtc, TimeSpan minimumGap, TimeZoneInfo zone)
    {
        if (minimumGap <= TimeSpan.Zero || points.Count == 0) return null;

        var latest = points.MaxBy(point => point.CreatedUtc)!;
        var age = nowUtc - latest.CreatedUtc;
        if (age >= minimumGap) return null;

        var nowLocal = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone);
        var madeAt = TimeZoneInfo.ConvertTimeFromUtc(latest.CreatedUtc, zone);
        var nextAt = TimeZoneInfo.ConvertTimeFromUtc(latest.CreatedUtc + minimumGap, zone);

        return $"Windows' last restore point was made {DescribeAge(age)} ({DescribeMoment(madeAt, nowLocal)}). " +
               $"It makes only one new restore point every {DescribeGap(minimumGap)}, so no new one will be made now; the next can be made after {DescribeMoment(nextAt, nowLocal)}. " +
               "If you go ahead, this change relies on that earlier point. Restoring to it would also undo anything else that changed on this PC since then, such as new programs, drivers and Windows updates, but never your own files.";
    }

    private static string DescribeAge(TimeSpan age) => age.TotalMinutes switch
    {
        < 2 => "a minute ago",
        < 90 => $"{(int)age.TotalMinutes} minutes ago",
        _ => $"about {(int)Math.Round(age.TotalHours)} hours ago",
    };

    private static string DescribeGap(TimeSpan gap) =>
        gap.TotalHours >= 24 && gap.TotalHours % 24 == 0 ? (gap.TotalDays == 1 ? "day" : $"{(int)gap.TotalDays} days")
        : gap.TotalMinutes >= 120 && gap.TotalMinutes % 60 == 0 ? $"{(int)gap.TotalHours} hours"
        : $"{(int)gap.TotalMinutes} minutes";

    private static string DescribeMoment(DateTime moment, DateTime nowLocal)
    {
        var time = moment.ToString("t", System.Globalization.CultureInfo.CurrentCulture);
        var dayOffset = (moment.Date - nowLocal.Date).Days;
        return dayOffset switch
        {
            0 => $"{time} today",
            1 => $"{time} tomorrow",
            -1 => $"{time} yesterday",
            _ => $"{moment.ToString("d MMM", System.Globalization.CultureInfo.CurrentCulture)} at {time}",
        };
    }

    /// <summary>The gap Windows enforces, from its registry value in minutes. Missing or unreadable means the one-day default.</summary>
    public static TimeSpan MinimumGapFrom(object? registryMinutes) =>
        registryMinutes is int minutes && minutes >= 0 ? TimeSpan.FromMinutes(minutes) : DefaultMinimumGap;
}
