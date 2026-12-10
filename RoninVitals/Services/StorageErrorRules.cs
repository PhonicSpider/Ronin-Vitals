using System.Globalization;
using System.Text.RegularExpressions;
using RoninVitals.Models;
using static RoninVitals.Services.CheckText;

namespace RoninVitals.Services;

/// <summary>The kinds of drive trouble Windows writes to the System log.</summary>
public enum StorageEventKind
{
    PredictedFailure,
    BadBlock,
    FileSystemDamage,
    HardwareError,
    ControllerError,
    NotReady,
    PagingError,
    RetriedRequest,
    ResetToDevice,
    Disconnected,
}

/// <summary>One drive problem Windows logged. <see cref="DiskNumber"/> is the "Disk 2" number when the entry names a drive.</summary>
public sealed record StorageEvent(DateTime Time, StorageEventKind Kind, int? DiskNumber);

/// <summary>
/// Knows which System log entries mean drive trouble and judges them, with no machine access so it can be tested with sample data.
/// The list of entries lives in one place, <see cref="KnownEvents"/>, and the log query is built from it so the two never drift apart.
/// </summary>
public static partial class StorageErrorRules
{
    public const int LookbackDays = 30;

    /// <summary>Retried or reset requests are common enough that a handful is a warning; this many is a problem.</summary>
    public const int RepeatedProblems = 5;

    private sealed record KnownEvent(string Provider, int Id, StorageEventKind Kind);

    private static readonly KnownEvent[] KnownEvents =
    [
        new("disk", 7, StorageEventKind.BadBlock),
        new("disk", 11, StorageEventKind.ControllerError),
        new("disk", 15, StorageEventKind.NotReady),
        new("disk", 51, StorageEventKind.PagingError),
        new("disk", 52, StorageEventKind.PredictedFailure),
        new("disk", 153, StorageEventKind.RetriedRequest),
        new("disk", 154, StorageEventKind.HardwareError),
        new("disk", 157, StorageEventKind.Disconnected),
        new("Ntfs", 55, StorageEventKind.FileSystemDamage),
        new("Microsoft-Windows-Ntfs", 55, StorageEventKind.FileSystemDamage),
        new("Ntfs", 140, StorageEventKind.FileSystemDamage),
        new("Microsoft-Windows-Ntfs", 140, StorageEventKind.FileSystemDamage),
        new("stornvme", 129, StorageEventKind.ResetToDevice),
        new("storahci", 129, StorageEventKind.ResetToDevice),
    ];

    /// <summary>The Event Log query for every known entry in the last <see cref="LookbackDays"/> days.</summary>
    public static string BuildQuery()
    {
        const long millisecondsPerDay = 86_400_000;
        var matches = string.Join(" or ", KnownEvents.Select(known => $"(Provider[@Name='{known.Provider}'] and EventID={known.Id})"));
        return $"*[System[({matches}) and TimeCreated[timediff(@SystemTime) <= {LookbackDays * millisecondsPerDay}]]]";
    }

    /// <summary>Which kind of trouble this entry records, or null for entries from the same sources that don't mean drive trouble.</summary>
    public static StorageEventKind? Classify(string provider, int eventId) =>
        KnownEvents.FirstOrDefault(known => known.Id == eventId && string.Equals(known.Provider, provider, StringComparison.OrdinalIgnoreCase))?.Kind;

    /// <summary>Finds the drive number in text such as "\Device\Harddisk2\DR2", which is how most entries name the drive.</summary>
    public static int? FindDiskNumber(IEnumerable<string> eventFields)
    {
        foreach (var field in eventFields)
        {
            var match = HarddiskPattern().Match(field);
            if (match.Success) return int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        }
        return null;
    }

    [GeneratedRegex(@"Harddisk(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex HarddiskPattern();

    /// <summary>Entries that mean data is at risk or a drive is saying it will fail: one is enough to act on.</summary>
    private static bool IsSerious(StorageEventKind kind) =>
        kind is StorageEventKind.PredictedFailure or StorageEventKind.BadBlock or StorageEventKind.FileSystemDamage or StorageEventKind.HardwareError;

    public static CheckResult Judge(IReadOnlyList<StorageEvent> events)
    {
        var counted = events.Where(logged => logged.Kind != StorageEventKind.Disconnected).ToList();
        var disconnects = events.Count - counted.Count;
        var disconnectNote = disconnects > 0
            ? $" A drive was also disconnected {disconnects} {Plural(disconnects, "time", "times")}, which is normal if you unplug external drives."
            : string.Empty;

        if (counted.Count == 0)
            return new CheckResult(CheckStatus.Pass, $"Windows hasn't logged any drive errors in the last {LookbackDays} days.{disconnectNote}");

        var status = counted.Any(logged => IsSerious(logged.Kind)) || counted.Count >= RepeatedProblems ? CheckStatus.Bad : CheckStatus.Warn;
        var summary = string.Join(", ", counted
            .GroupBy(logged => logged.Kind)
            .OrderByDescending(group => IsSerious(group.Key)).ThenByDescending(group => group.Count())
            .Take(3)
            .Select(group => $"{group.Count()} {Describe(group.Key, group.Count())}"));
        var advice = status == CheckStatus.Bad ? " Back up what matters now." : string.Empty;

        return new CheckResult(status, $"Windows logged {counted.Count} drive {Plural(counted.Count, "problem", "problems")} in the last {LookbackDays} days: {summary}.{advice}{disconnectNote}");
    }

    private static string Describe(StorageEventKind kind, int count) => kind switch
    {
        StorageEventKind.PredictedFailure => Plural(count, "failure warning", "failure warnings"),
        StorageEventKind.BadBlock => Plural(count, "bad block", "bad blocks"),
        StorageEventKind.FileSystemDamage => Plural(count, "report of file system damage", "reports of file system damage"),
        StorageEventKind.HardwareError => Plural(count, "request that failed with a hardware error", "requests that failed with a hardware error"),
        StorageEventKind.ControllerError => Plural(count, "controller error", "controller errors"),
        StorageEventKind.NotReady => Plural(count, "drive-not-ready error", "drive-not-ready errors"),
        StorageEventKind.PagingError => Plural(count, "error while reading memory from a drive", "errors while reading memory from a drive"),
        StorageEventKind.RetriedRequest => Plural(count, "read or write that had to be retried", "reads or writes that had to be retried"),
        StorageEventKind.ResetToDevice => Plural(count, "drive reset", "drive resets"),
        _ => Plural(count, "disconnect", "disconnects"),
    };

    private static string Meaning(StorageEventKind kind) => kind switch
    {
        StorageEventKind.PredictedFailure => "The drive says it expects to fail",
        StorageEventKind.BadBlock => "A spot on the drive couldn't be read",
        StorageEventKind.FileSystemDamage => "Windows found damage in the drive's file system",
        StorageEventKind.HardwareError => "A read or write failed with a hardware error",
        StorageEventKind.ControllerError => "The drive's controller reported an error",
        StorageEventKind.NotReady => "The drive wasn't ready when Windows asked for data",
        StorageEventKind.PagingError => "Windows couldn't read part of its working memory from the drive",
        StorageEventKind.RetriedRequest => "A read or write failed and Windows tried again",
        StorageEventKind.ResetToDevice => "Windows had to reset the drive because it stopped answering",
        _ => "The drive was unplugged or dropped off the connection",
    };

    /// <summary>
    /// Which drive got which problem, how many times and when last. <paramref name="driveNames"/> turns a disk number into a name and
    /// letters; an entry that doesn't name a drive is listed as "Not stated".
    /// </summary>
    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<StorageEvent> events, IReadOnlyDictionary<int, string> driveNames)
    {
        if (events.Count == 0) return [];

        var rows = events
            .GroupBy(logged => (logged.Kind, logged.DiskNumber))
            .OrderByDescending(group => IsSerious(group.Key.Kind)).ThenByDescending(group => group.Count())
            .Select(group => new ReportRow(
                [
                    Meaning(group.Key.Kind),
                    DescribeDrive(group.Key.DiskNumber, driveNames),
                    group.Count().ToString(CultureInfo.InvariantCulture),
                    group.Max(logged => logged.Time).ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture),
                ],
                group.Key.Kind == StorageEventKind.Disconnected ? ReportRowEmphasis.Muted : ReportRowEmphasis.Notable))
            .ToList();

        return [new ReportTable($"Drive problems Windows logged in the last {LookbackDays} days", ["What happened", "Drive", "Times", "Latest"], rows,
            Note: "Windows logs one of these each time a read or write fails or has to be retried. One or two can be a loose cable; repeats on the same drive mean trouble.")];
    }

    private static string DescribeDrive(int? diskNumber, IReadOnlyDictionary<int, string> driveNames) => diskNumber switch
    {
        { } number when driveNames.TryGetValue(number, out var name) => name,
        { } number => $"Disk {number}",
        _ => "Not stated",
    };

    public static string DescribeEvents(IReadOnlyList<StorageEvent> events) =>
        events.Count == 0
            ? "No known drive error entries."
            : string.Join("; ", events.GroupBy(logged => logged.Kind).Select(group => $"{group.Key} x{group.Count()}"));
}
