using System.Globalization;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>A graphics adapter and the driver it is using. A date Windows doesn't report is null.</summary>
public sealed record GraphicsAdapterInfo(string Name, string DriverVersion, DateTime? DriverDate);

/// <summary>What the PC is made of, as Windows lists it. Anything Windows doesn't report is empty or null.</summary>
public sealed record HardwareSummary(
    string ComputerMaker,
    string ComputerModel,
    string Processor,
    int ProcessorCores,
    int ProcessorThreads,
    long UsableMemoryBytes,
    IReadOnlyList<GraphicsAdapterInfo> Graphics,
    string BoardMaker,
    string BoardModel,
    string BiosVersion,
    DateTime? BiosDate);

/// <summary>
/// Describes the PC's parts as one short sentence and a table, with no machine access so it can be tested with sample data.
/// It never raises a problem: it exists so the report starts by saying what was checked.
/// </summary>
public static class HardwareSummaryRules
{
    private const string NotReported = "Not reported";

    /// <summary>"Intel(R) Core(TM) i7-10700K CPU @ 3.80GHz" without the (R), (TM) and CPU clutter.</summary>
    public static string TidyProcessorName(string name) =>
        string.Join(' ', name.Replace("(R)", "").Replace("(TM)", "").Replace(" CPU ", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <summary>Text a PC maker leaves in when a field was never filled in. It says nothing, so it is left out of the report.</summary>
    private static readonly string[] PlaceholderText =
        ["To be filled", "System Product Name", "System manufacturer", "System Version", "Default string", "O.E.M."];

    public static bool IsPlaceholder(string text) =>
        PlaceholderText.Any(placeholder => text.Contains(placeholder, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] VirtualAdapterMarkers = ["Remote Display", "Virtual", "Indirect Display", "Basic Render"];

    /// <summary>Remote-desktop, remote-support and virtual-reality drivers add display adapters that aren't graphics cards.</summary>
    public static bool IsVirtualAdapter(string name) =>
        VirtualAdapterMarkers.Any(marker => name.Contains(marker, StringComparison.OrdinalIgnoreCase));

    public static CheckResult Judge(HardwareSummary summary)
    {
        var parts = new List<string>();
        if (summary.Processor.Length > 0) parts.Add(TidyProcessorName(summary.Processor));
        if (summary.UsableMemoryBytes > 0) parts.Add($"{MemoryRules.DescribeSize(summary.UsableMemoryBytes)} of memory");
        parts.AddRange(summary.Graphics.Select(adapter => adapter.Name).Distinct());

        return parts.Count == 0
            ? new CheckResult(CheckStatus.Pass, "Windows didn't list this PC's parts, so the report below shows only what each check found.")
            : new CheckResult(CheckStatus.Pass, $"{string.Join(", ", parts)}.");
    }

    /// <summary>How old a date is, in whole years once it is a year or more, so a BIOS from 2020 reads "6 years old".</summary>
    public static string DescribeAge(DateTime date, DateTime now)
    {
        var years = now.Year - date.Year - (now.DayOfYear < date.DayOfYear ? 1 : 0);
        if (years >= 1) return $"{years} {CheckText.Plural(years, "year", "years")} old";

        var months = (now.Year - date.Year) * 12 + now.Month - date.Month;
        return months >= 1 ? $"{months} {CheckText.Plural(months, "month", "months")} old" : "under a month old";
    }

    public static IReadOnlyList<ReportTable> BuildTables(HardwareSummary summary, DateTime now)
    {
        var rows = new List<ReportRow>();
        AddRow(rows, "Computer", Join(summary.ComputerMaker, summary.ComputerModel));
        AddRow(rows, "Processor", DescribeProcessor(summary));
        AddRow(rows, "Memory", summary.UsableMemoryBytes > 0 ? $"{MemoryRules.DescribeSize(summary.UsableMemoryBytes)} usable" : string.Empty);
        foreach (var adapter in summary.Graphics)
            AddRow(rows, "Graphics", DescribeAdapter(adapter));
        AddRow(rows, "Motherboard", Join(summary.BoardMaker, summary.BoardModel));
        AddRow(rows, "BIOS", DescribeBios(summary, now));

        if (rows.Count == 0) return [];
        return [new ReportTable("What this PC is made of", ["Part", "Details"], rows,
            Note: "A newer BIOS can fix hardware bugs, but only update it when the PC's maker lists a fix for a problem you have, because a failed update can stop the PC starting.")];
    }

    private static void AddRow(List<ReportRow> rows, string part, string details)
    {
        if (details.Length > 0) rows.Add(new ReportRow([part, details]));
    }

    private static string Join(string first, string second) =>
        string.Join(' ', new[] { first, second }.Where(text => text.Length > 0 && !IsPlaceholder(text)));

    private static string DescribeProcessor(HardwareSummary summary)
    {
        if (summary.Processor.Length == 0) return string.Empty;
        var layout = summary.ProcessorCores > 0
            ? $" ({summary.ProcessorCores} {CheckText.Plural(summary.ProcessorCores, "core", "cores")}, {summary.ProcessorThreads} threads)"
            : string.Empty;
        return TidyProcessorName(summary.Processor) + layout;
    }

    private static string DescribeAdapter(GraphicsAdapterInfo adapter)
    {
        var driver = adapter.DriverVersion.Length == 0 ? NotReported : adapter.DriverVersion;
        var date = adapter.DriverDate is { } driverDate ? $", dated {driverDate.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}" : string.Empty;
        return $"{adapter.Name} (driver {driver}{date})";
    }

    private static string DescribeBios(HardwareSummary summary, DateTime now)
    {
        if (summary.BiosVersion.Length == 0 && summary.BiosDate is null) return string.Empty;
        var date = summary.BiosDate is { } biosDate
            ? $"{biosDate.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}, {DescribeAge(biosDate, now)}"
            : string.Empty;
        return string.Join(", ", new[] { summary.BiosVersion, date }.Where(text => text.Length > 0));
    }
}
