using System.Management;
using RoninVitals.Models;

namespace RoninVitals.Services;

public static class PrinterDiagnosticsService
{
    public static CheckResult CheckPrinters()
    {
        const string techCommand = "Get-CimInstance Win32_Printer | Select Name,Default,WorkOffline,DetectedErrorState";
        try
        {
            var printers = new List<PrinterState>();
            using var searcher = new ManagementObjectSearcher("SELECT Name, Default, WorkOffline, DetectedErrorState FROM Win32_Printer");
            foreach (ManagementObject printer in searcher.Get())
            {
                printers.Add(new PrinterState(
                    printer["Name"] as string ?? "Printer",
                    printer["Default"] is true,
                    printer["WorkOffline"] is true,
                    printer["DetectedErrorState"] is ushort state ? state : 0));
            }

            // Windows answers with the running account's default. Someone else at the desktop has their own.
            using (var user = UserLocations.Resolve())
            {
                if (user is null) return UserLocations.Unavailable(techCommand);
                if (!user.IsRunningAccount)
                {
                    using var windows = user.Hive.OpenSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\Windows");
                    printers = PrinterRules.WithDefault(printers, windows?.GetValue("Device") as string);
                }
            }

            var detail = printers.Count == 0 ? "No printers listed." : string.Join("; ", printers.Select(printer => $"{printer.Name}: default={printer.IsDefault}, offline={printer.IsOffline}, error={printer.ErrorState}"));
            return PrinterRules.JudgePrinters(printers) with { TechCommand = techCommand, TechDetail = detail, Tables = PrinterRules.BuildTables(printers) };
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the printers. The Print Spooler may be stopped.", techCommand, CheckText.DescribeException(exception));
        }
    }

    public static CheckResult CheckPrintQueue()
    {
        // Document names are never read: only when each job was sent.
        const string techCommand = "Get-CimInstance Win32_PrintJob | Select TimeSubmitted";
        try
        {
            var submitted = new List<DateTime>();
            using var searcher = new ManagementObjectSearcher("SELECT TimeSubmitted FROM Win32_PrintJob");
            foreach (ManagementObject job in searcher.Get())
            {
                if (job["TimeSubmitted"] is string time) submitted.Add(ManagementDateTimeConverter.ToDateTime(time));
            }

            return PrinterRules.JudgeQueue(submitted, DateTime.Now) with { TechCommand = techCommand, TechDetail = $"{submitted.Count} job(s) in the queue." };
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the print queue. The Print Spooler may be stopped.", techCommand, CheckText.DescribeException(exception));
        }
    }
}
