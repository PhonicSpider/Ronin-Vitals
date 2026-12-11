using System.Globalization;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>One logged error, reduced to who reported it and which event it was.</summary>
public sealed record LoggedError(string Source, int EventId);

public static class ErrorRules
{
    public const int WarnUpToCount = 10;

    /// <summary>Microsoft documents these as harmless noise on healthy PCs (DistributedCOM permission and registration timeouts).</summary>
    private static readonly HashSet<(string Source, int EventId)> RoutineErrors =
    [
        ("Microsoft-Windows-DistributedCOM", 10016),
        ("Microsoft-Windows-DistributedCOM", 10010),
    ];

    private static readonly Dictionary<int, string> ServiceControlManagerMeanings = new()
    {
        [7000] = "a service failed to start",
        [7001] = "a service couldn't start because another one it needs failed",
        [7009] = "a service took too long to start",
        [7011] = "a service stopped answering",
        [7023] = "a service stopped with an error",
        [7031] = "a service crashed",
        [7034] = "a service crashed",
    };

    /// <summary>Other frequent error sources whose event ids have a well-known meaning, so the table can say more than a number.</summary>
    private static readonly Dictionary<(string Source, int EventId), string> OtherKnownErrors = new()
    {
        [("disk", 7)] = "a drive reported a bad block",
        [("disk", 11)] = "a drive's controller reported an error",
        [("disk", 51)] = "a drive reported an error while Windows was using it as memory",
        [("disk", 153)] = "a read or write to a drive had to be retried",
        [("Ntfs", 55)] = "a drive's file structure is damaged",
        [("EventLog", 6008)] = "the last shutdown wasn't a clean one",
        [("Microsoft-Windows-WindowsUpdateClient", 20)] = "a Windows update failed to install",
        [("Microsoft-Windows-WindowsUpdateClient", 31)] = "a Windows update failed to download",
    };

    private const int TableRowLimit = 12;

    public static bool IsRoutine(LoggedError error) => RoutineErrors.Contains((error.Source, error.EventId));

    public static CheckResult SummarizeSystemErrors(IReadOnlyList<LoggedError> errors)
    {
        var meaningful = errors.Where(error => !IsRoutine(error)).ToList();
        var setAside = errors.Count - meaningful.Count;
        var setAsideNote = setAside > 0 ? $" ({setAside} routine {CheckText.Plural(setAside, "message was", "messages were")} set aside)" : "";

        if (meaningful.Count == 0)
            return new CheckResult(CheckStatus.Pass, $"No system errors worth worrying about in the last 24 hours{setAsideNote}.");

        var top = meaningful.GroupBy(error => (error.Source, error.EventId)).OrderByDescending(group => group.Count()).First();
        var meaning = top.Key.Source == "Service Control Manager" && ServiceControlManagerMeanings.TryGetValue(top.Key.EventId, out var description) ? $": {description}" : "";
        var summary = $"{meaningful.Count} system {CheckText.Plural(meaningful.Count, "error", "errors")} in the last 24 hours, most from {top.Key.Source} (event {top.Key.EventId}{meaning}){setAsideNote}.";

        return new CheckResult(meaningful.Count <= WarnUpToCount ? CheckStatus.Warn : CheckStatus.Bad, summary);
    }

    /// <summary>What an error source and event id usually mean, or null when it isn't one Vitals recognises.</summary>
    public static string? DescribeError(string source, int eventId)
    {
        if (source == "Service Control Manager" && ServiceControlManagerMeanings.TryGetValue(eventId, out var service)) return Capitalize(service);
        return OtherKnownErrors.TryGetValue((source, eventId), out var other) ? Capitalize(other) : null;
    }

    /// <summary>Each source and event that logged an error, most often first, with routine noise shown muted.</summary>
    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<LoggedError> errors)
    {
        if (errors.Count == 0) return [];

        var rows = errors
            .GroupBy(error => (error.Source, error.EventId))
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key.Source, StringComparer.OrdinalIgnoreCase)
            .Take(TableRowLimit)
            .Select(group =>
            {
                var routine = RoutineErrors.Contains(group.Key);
                var meaning = routine ? "Harmless noise Microsoft documents as safe to ignore" : DescribeError(group.Key.Source, group.Key.EventId) ?? "Not one Vitals can explain. Search the source and event number";
                return new ReportRow([group.Key.Source, group.Key.EventId.ToString(CultureInfo.InvariantCulture), meaning, group.Count().ToString(CultureInfo.InvariantCulture)],
                    routine ? ReportRowEmphasis.Muted : group.Count() >= 5 ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal);
            })
            .ToList();
        return [new ReportTable("Errors in the System log in the last 24 hours", ["Reported by", "Event", "What it usually means", "Times"], rows,
            Note: "A few errors a day are normal on any PC. Look at the ones that repeat, or that match something you've noticed.")];
    }

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    public static string DescribeSources(IReadOnlyList<LoggedError> errors) =>
        errors.Count == 0
            ? "No error events (level 2) in the last 24 hours."
            : string.Join("; ", errors
                .GroupBy(error => (error.Source, error.EventId))
                .OrderByDescending(group => group.Count())
                .Take(5)
                .Select(group => $"{group.Key.Source} {group.Key.EventId} x{group.Count()}{(RoutineErrors.Contains(group.Key) ? " (routine)" : "")}"));
}
