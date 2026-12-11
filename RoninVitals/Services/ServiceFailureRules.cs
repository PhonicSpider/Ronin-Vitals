using System.Globalization;
using RoninVitals.Models;
using static RoninVitals.Services.CheckText;

namespace RoninVitals.Services;

/// <summary>One Windows service or driver that failed to start or stopped, from the Service Control Manager's log entries.</summary>
public sealed record ServiceFailure(DateTime Time, int EventId, string Name);

/// <summary>
/// Judges the services and drivers Windows logged as failing (Service Control Manager events), kept apart from the code that
/// reads the log so it can be tested with sample entries.
/// </summary>
public static class ServiceFailureRules
{
    public const int LookbackDays = 7;
    public const int ManyFailingServices = 20;
    private const int TableRowLimit = 15;
    private const int FirstField = 0;

    private static readonly Dictionary<int, string> Meanings = new()
    {
        [7000] = "Failed to start",
        [7001] = "Couldn't start because a service it needs failed",
        [7009] = "Took too long to start",
        [7011] = "Stopped answering",
        [7023] = "Stopped with an error",
        [7026] = "A driver didn't load at start-up",
        [7031] = "Stopped unexpectedly",
        [7034] = "Stopped unexpectedly",
    };

    public static string BuildQuery()
    {
        var ids = string.Join(" or ", Meanings.Keys.Select(eventId => $"EventID={eventId}"));
        return $"*[System[Provider[@Name='Service Control Manager'] and ({ids}) and {EventLogDiagnosticsService.WithinDays(LookbackDays)}]]";
    }

    /// <summary>
    /// The services or drivers one log entry names. Most entries name one service first; event 7009 gives the wait time first and
    /// the service second; event 7026 lists every driver that didn't load, one per line.
    /// </summary>
    public static IReadOnlyList<ServiceFailure> ToFailures(int eventId, DateTime time, IReadOnlyList<string> fields)
    {
        if (!Meanings.ContainsKey(eventId)) return [];

        var nameField = eventId == 7009 ? 1 : FirstField;
        var raw = fields.Count > nameField ? fields[nameField] : string.Empty;
        var names = raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return names.Length == 0
            ? [new ServiceFailure(time, eventId, "Unnamed service")]
            : names.Select(name => new ServiceFailure(time, eventId, name)).ToList();
    }

    public static CheckResult Judge(IReadOnlyList<ServiceFailure> failures)
    {
        if (failures.Count == 0)
            return new CheckResult(CheckStatus.Pass, $"No Windows service or driver failed to start in the last {LookbackDays} days.");

        var byName = GroupByName(failures);
        var worst = byName[0];
        var services = byName.Count;
        var text = $"{services} {Plural(services, "service or driver", "services and drivers")} failed to start or stopped unexpectedly in the last {LookbackDays} days. " +
                   $"The most often was \"{worst.Name}\" ({worst.Count} {Plural(worst.Count, "time", "times")}).";
        return new CheckResult(services >= ManyFailingServices ? CheckStatus.Bad : CheckStatus.Warn, text);
    }

    public static string Describe(IReadOnlyList<ServiceFailure> failures) =>
        failures.Count == 0
            ? $"No Service Control Manager failure events in the last {LookbackDays} days."
            : string.Join("; ", GroupByName(failures).Take(6).Select(group => $"{group.Name} x{group.Count} (event {group.LatestEventId})"));

    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<ServiceFailure> failures)
    {
        if (failures.Count == 0) return [];

        var rows = GroupByName(failures)
            .Take(TableRowLimit)
            .Select(group => new ReportRow(
                [group.Name, Meanings[group.LatestEventId], group.Count.ToString(CultureInfo.InvariantCulture), group.Latest.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture)],
                group.Count >= RepeatedFailures ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal))
            .ToList();

        return [new ReportTable($"Services and drivers that failed in the last {LookbackDays} days", ["Name", "What happened", "Times", "Latest"], rows,
            Note: "Many of these are leftovers: a service whose program was removed, or a driver Windows doesn't need on this PC. One that fails every time points to a file that is missing or damaged.")];
    }

    private const int RepeatedFailures = 5;

    private sealed record FailureGroup(string Name, int Count, DateTime Latest, int LatestEventId);

    private static List<FailureGroup> GroupByName(IReadOnlyList<ServiceFailure> failures) =>
        failures
            .GroupBy(failure => failure.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var latest = group.OrderByDescending(failure => failure.Time).First();
                return new FailureGroup(group.Key, group.Count(), latest.Time, latest.EventId);
            })
            .OrderByDescending(group => group.Count)
            .ThenBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
}
