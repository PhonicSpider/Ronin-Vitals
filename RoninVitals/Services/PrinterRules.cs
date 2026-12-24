using RoninVitals.Models;

namespace RoninVitals.Services;

// ErrorState is Win32_Printer.DetectedErrorState.
public sealed record PrinterState(string Name, bool IsDefault, bool IsOffline, int ErrorState);

public static class PrinterRules
{
    private const int StuckAfterMinutes = 10;
    private static readonly string[] FileOnlyPrinterWords = ["PDF", "XPS", "OneNote", "Fax"];

    /// <summary>Marks the default from one person's "Device" setting ("name,driver,port") in place of the running account's.</summary>
    public static List<PrinterState> WithDefault(IEnumerable<PrinterState> printers, string? deviceSetting)
    {
        var name = deviceSetting?.Split(',')[0];
        return printers.Select(printer => printer with { IsDefault = printer.Name.Equals(name, StringComparison.OrdinalIgnoreCase) }).ToList();
    }

    private static string? DescribeFault(int errorState) => errorState switch
    {
        4 => "is out of paper",
        6 => "is out of toner or ink",
        7 => "has a door or cover open",
        8 => "has a paper jam",
        9 => "is offline",
        10 => "is asking for service",
        11 => "has a full output tray",
        _ => null,
    };

    private static string? DescribeLow(int errorState) => errorState switch
    {
        3 => "is low on paper",
        5 => "is low on toner or ink",
        _ => null,
    };

    public static CheckResult JudgePrinters(IReadOnlyList<PrinterState> printers)
    {
        if (printers.Count == 0)
            return new CheckResult(CheckStatus.Bad, "No printer is installed on this PC. Add one in Settings, under Bluetooth & devices, Printers & scanners.");

        var main = printers.FirstOrDefault(printer => printer.IsDefault);
        if (main is null)
            return new CheckResult(CheckStatus.Warn, "No default printer is set, so programs may send your pages somewhere you don't expect.");
        if (FileOnlyPrinterWords.Any(word => main.Name.Contains(word, StringComparison.OrdinalIgnoreCase)))
            return new CheckResult(CheckStatus.Warn, $"Your default printer is \"{main.Name}\", which saves to a file and never prints on paper.");
        if (main.IsOffline)
            return new CheckResult(CheckStatus.Bad, $"Windows shows your default printer \"{main.Name}\" as offline. Check it's switched on and connected.");
        if (DescribeFault(main.ErrorState) is { } fault)
            return new CheckResult(CheckStatus.Bad, $"Your default printer \"{main.Name}\" {fault}.");
        if (DescribeLow(main.ErrorState) is { } low)
            return new CheckResult(CheckStatus.Warn, $"Your default printer \"{main.Name}\" {low}.");

        return new CheckResult(CheckStatus.Pass, $"Windows reports no problem with your default printer \"{main.Name}\".");
    }

    public static CheckResult JudgeQueue(IReadOnlyList<DateTime> submitted, DateTime now)
    {
        if (submitted.Count == 0) return new CheckResult(CheckStatus.Pass, "No print jobs are waiting.");

        var oldestMinutes = (now - submitted.Min()).TotalMinutes;
        var jobs = $"{submitted.Count} print {CheckText.Plural(submitted.Count, "job", "jobs")}";
        return oldestMinutes < StuckAfterMinutes
            ? new CheckResult(CheckStatus.Pass, $"{jobs} in the queue, sent within the last {StuckAfterMinutes} minutes.")
            : new CheckResult(CheckStatus.Warn, $"{jobs} {CheckText.Plural(submitted.Count, "has", "have")} been waiting, the oldest for {oldestMinutes:0} minutes. A stuck job holds up everything behind it.");
    }

    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<PrinterState> printers) => printers.Count == 0 ? [] :
    [
        new ReportTable("Printers", ["Printer", "Default", "State"],
            printers.Select(printer => new ReportRow(
                [printer.Name, printer.IsDefault ? "Yes" : "", printer.IsOffline ? "Offline" : DescribeFault(printer.ErrorState) ?? DescribeLow(printer.ErrorState) ?? "No problem reported"],
                printer.IsDefault ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal)).ToList()),
    ];
}
