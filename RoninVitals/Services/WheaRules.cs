using System.Globalization;
using RoninVitals.Models;
using static RoninVitals.Services.CheckText;

namespace RoninVitals.Services;

/// <summary>
/// One hardware error Windows logged (WHEA). A corrected error was fixed by the hardware itself; an uncorrected one was not.
/// </summary>
public sealed record HardwareErrorEvent(DateTime Time, int EventId, bool WasCorrected);

/// <summary>
/// Judges the hardware errors the processor, memory and PCI Express devices report through Windows (the WHEA log), with no machine
/// access so it can be tested with sample data. These come from the hardware's own error checking, which makes them hard evidence.
/// </summary>
public static class WheaRules
{
    public const string Provider = "Microsoft-Windows-WHEA-Logger";
    public const int LookbackDays = 30;

    /// <summary>Corrected errors are fixed by the hardware, so a few are normal; this many in the window point at something unstable.</summary>
    public const int RepeatedCorrectedErrors = 10;

    /// <summary>Memory rarely needs correcting on a healthy PC, so fewer repeats are worth a warning.</summary>
    public const int RepeatedCorrectedMemoryErrors = 3;

    private const int FatalLevel = 2;
    private const int CorrectedLevel = 3;

    /// <summary>The Event Log query for fatal (error level) and corrected (warning level) entries in the last <see cref="LookbackDays"/> days.</summary>
    public static string BuildQuery()
    {
        const long millisecondsPerDay = 86_400_000;
        return $"*[System[Provider[@Name='{Provider}'] and (Level={FatalLevel} or Level={CorrectedLevel}) and TimeCreated[timediff(@SystemTime) <= {LookbackDays * millisecondsPerDay}]]]";
    }

    public static HardwareErrorEvent ToEvent(DateTime time, int eventId, int logLevel) =>
        new(time, eventId, WasCorrected: logLevel != FatalLevel);

    /// <summary>Which part reported it, from Microsoft's description of each event number.</summary>
    public static string DescribeComponent(int eventId) => eventId switch
    {
        18 or 19 or 28 or 29 => "the processor",
        20 or 21 => "the AMD northbridge",
        22 or 23 or 46 or 47 or 48 or 49 => "memory",
        16 or 17 or 24 or 25 or 42 or 43 => "a PCI or PCI Express bus",
        26 or 27 or 44 or 45 => "a PCI or PCI Express device",
        _ => "a hardware component",
    };

    public static CheckResult Judge(IReadOnlyList<HardwareErrorEvent> events)
    {
        var fatal = events.Where(logged => !logged.WasCorrected).ToList();
        var corrected = events.Where(logged => logged.WasCorrected).ToList();

        if (fatal.Count > 0)
        {
            var sources = Examples(fatal.Select(logged => DescribeComponent(logged.EventId)));
            return new CheckResult(CheckStatus.Bad,
                $"Windows logged {fatal.Count} fatal hardware {Plural(fatal.Count, "error", "errors")} in the last {LookbackDays} days, reported by {sources}. " +
                "A fatal error is one the hardware couldn't fix, and it usually ends in a blue screen or a sudden restart.");
        }

        var correctedMemory = corrected.Count(logged => DescribeComponent(logged.EventId) == "memory");
        if (corrected.Count >= RepeatedCorrectedErrors || correctedMemory >= RepeatedCorrectedMemoryErrors)
        {
            var memoryNote = correctedMemory > 0 ? $" {correctedMemory} of them came from memory." : string.Empty;
            return new CheckResult(CheckStatus.Warn,
                $"Windows logged {corrected.Count} corrected hardware errors in the last {LookbackDays} days.{memoryNote} " +
                "The hardware fixed each one itself, but this many can mean unstable memory, an overclock, or a part that is starting to fail.");
        }

        if (corrected.Count > 0)
        {
            return new CheckResult(CheckStatus.Pass,
                $"Windows logged {corrected.Count} corrected hardware {Plural(corrected.Count, "error", "errors")} in the last {LookbackDays} days. " +
                "The hardware fixed each one itself, and a few are normal.");
        }

        return new CheckResult(CheckStatus.Pass, $"Windows hasn't logged any hardware errors in the last {LookbackDays} days.");
    }

    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<HardwareErrorEvent> events)
    {
        if (events.Count == 0) return [];

        var rows = events
            .GroupBy(logged => (Component: DescribeComponent(logged.EventId), logged.WasCorrected))
            .OrderBy(group => group.Key.WasCorrected).ThenByDescending(group => group.Count())
            .Select(group => new ReportRow(
                [
                    Capitalize(group.Key.Component),
                    group.Key.WasCorrected ? "Fixed by the hardware" : "Not fixed (fatal)",
                    group.Count().ToString(CultureInfo.InvariantCulture),
                    group.Max(logged => logged.Time).ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture),
                ],
                group.Key.WasCorrected ? ReportRowEmphasis.Normal : ReportRowEmphasis.Notable))
            .ToList();

        return [new ReportTable($"Hardware errors Windows logged in the last {LookbackDays} days", ["Reported by", "What happened", "Times", "Latest"], rows,
            Note: "These come from the hardware's own error checking. A corrected error was handled without you noticing; a fatal one was not.")];
    }

    public static string DescribeEvents(IReadOnlyList<HardwareErrorEvent> events) =>
        events.Count == 0
            ? "No WHEA-Logger entries."
            : string.Join("; ", events.GroupBy(logged => logged.EventId).OrderBy(group => group.Key).Select(group => $"event {group.Key} x{group.Count()}"));

    private static string Capitalize(string text) => char.ToUpperInvariant(text[0]) + text[1..];
}
