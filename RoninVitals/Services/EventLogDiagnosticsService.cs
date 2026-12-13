using System.Diagnostics.Eventing.Reader;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// Real checks backed by the Windows Event Log (System/Application logs). Read-only -
/// EventLogReader only queries existing entries, never writes, clears, or configures logging.
/// </summary>
public static class EventLogDiagnosticsService
{
    /// <summary>
    /// Direct evidence of Wi-Fi drops: Windows logs every disconnect (event 8003) and failed connection attempt (8002) to the
    /// WLAN AutoConfig log. The reason code on each entry tells a real drop from a disconnect you or Windows chose, and the
    /// virtual Wi-Fi Direct adapter is left out (see <see cref="WifiRules"/>).
    /// </summary>
    public static CheckResult CheckWifiDisconnects()
    {
        const string techCommand = "Get-WinEvent -LogName 'Microsoft-Windows-WLAN-AutoConfig/Operational' | Where-Object Id -in 8002,8003";
        try
        {
            var events = ReadEvents(WifiRules.LogName, WifiRules.BuildQuery(), includeNamedData: true)
                .Select(ToWifiDisconnect)
                .ToList();
            return WifiRules.JudgeDisconnects(events, DateTime.Now) with
            {
                TechCommand = techCommand,
                TechDetail = WifiRules.DescribeDisconnects(events),
                Tables = WifiRules.BuildDisconnectTables(events),
            };
        }
        catch (EventLogNotFoundException)
        {
            return new CheckResult(CheckStatus.NotChecked, "No Wi-Fi connection history is recorded on this PC, so there was nothing to check.", techCommand, $"Log '{WifiRules.LogName}' not found.");
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read your Wi-Fi connection history.", techCommand, CheckText.DescribeException(exception));
        }
    }

    private const int WifiConnectFailedEventId = 8002;

    private static WifiDisconnectEvent ToWifiDisconnect(LoggedEvent logged)
    {
        var adapter = logged.NamedData.GetValueOrDefault("InterfaceDescription") ?? string.Empty;
        var reasonCode = int.TryParse(logged.NamedData.GetValueOrDefault("ReasonCode"), out var code) ? code : -1;
        return new WifiDisconnectEvent(logged.Time, adapter, logged.Id == WifiConnectFailedEventId, reasonCode);
    }

    /// <summary>Times Windows found another device using this PC's address (Tcpip event 4199), which knocks one of the two offline.</summary>
    public static CheckResult CheckAddressConflicts()
    {
        const string techCommand = "Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Tcpip';Id=4199;StartTime=(Get-Date).AddDays(-30)}";
        try
        {
            var times = ReadEvents("System", AddressRules.BuildConflictQuery()).Select(logged => logged.Time).ToList();
            return AddressRules.JudgeConflicts(times) with
            {
                TechCommand = techCommand,
                TechDetail = AddressRules.DescribeConflicts(times),
                Tables = AddressRules.BuildConflictTables(times),
            };
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the network address history.", techCommand, CheckText.DescribeException(exception));
        }
    }

    /// <summary>
    /// Times Windows found the PC had stopped without shutting down cleanly (Kernel-Power event 41) in the last
    /// <see cref="ShutdownRules.LookbackDays"/> days, told apart as lost power, a blue screen or a held power button.
    /// </summary>
    public static CheckResult CheckUnexpectedShutdowns()
    {
        try
        {
            var shutdowns = ReadUnexpectedShutdowns();
            return ShutdownRules.Judge(shutdowns) with { TechCommand = KernelPowerCommand, TechDetail = DescribeShutdowns(shutdowns), Tables = ShutdownRules.BuildTables(shutdowns) };
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't check the PC's shutdown history.", KernelPowerCommand, CheckText.DescribeException(exception));
        }
    }

    /// <summary>The blue screens in the same shutdown history whose stop code points at a drive, its cable or its file system.</summary>
    public static CheckResult CheckStorageCrashes()
    {
        try
        {
            var shutdowns = ReadUnexpectedShutdowns();
            return ShutdownRules.JudgeStorageCrashes(shutdowns) with { TechCommand = KernelPowerCommand, TechDetail = DescribeShutdowns(shutdowns), Tables = ShutdownRules.BuildStorageCrashTables(shutdowns) };
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't check the PC's crash history.", KernelPowerCommand, CheckText.DescribeException(exception));
        }
    }

    private const string KernelPowerCommand = "Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-Kernel-Power';Id=41}";

    private static IReadOnlyList<UnexpectedShutdown> ReadUnexpectedShutdowns()
    {
        const long millisecondsPerDay = 86_400_000;
        var query = $"*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41 and TimeCreated[timediff(@SystemTime) <= {ShutdownRules.LookbackDays * millisecondsPerDay}]]]";
        return ReadEvents("System", query, includeNamedData: true)
            .Select(logged => ShutdownRules.Classify(logged.Time, logged.NamedData))
            .ToList();
    }

    private static string DescribeShutdowns(IReadOnlyList<UnexpectedShutdown> shutdowns) =>
        shutdowns.Count == 0
            ? "No Kernel-Power event 41 entries."
            : string.Join("; ", shutdowns.Select(shutdown => $"{shutdown.Time:yyyy-MM-dd HH:mm} {shutdown.Cause}{(shutdown.StopCode is null ? "" : " " + shutdown.StopCode)}"));

    /// <summary>One entry read from an event log, newest first. <see cref="Fields"/> are the event's data values in order.</summary>
    internal sealed record LoggedEvent(int Id, string Provider, DateTime Time, IReadOnlyList<string> Fields)
    {
        /// <summary>The event's data values by name, filled only when asked for (see <see cref="ReadEvents"/>).</summary>
        public IReadOnlyDictionary<string, string> NamedData { get; init; } = new Dictionary<string, string>();

        /// <summary>How serious the entry is: 1 critical, 2 error, 3 warning, 4 information.</summary>
        public int Level { get; init; }
    }

    /// <summary>
    /// Reads up to <paramref name="maxEvents"/> matching events, newest first. Throws the same exceptions as <see cref="EventLogReader"/>.
    /// Pass <paramref name="includeNamedData"/> to read values by name, which is safer than by position but slower.
    /// </summary>
    internal static IReadOnlyList<LoggedEvent> ReadEvents(string logName, string xpathQuery, int maxEvents = 500, bool includeNamedData = false)
    {
        var query = new EventLogQuery(logName, PathType.LogName, xpathQuery) { ReverseDirection = true };
        using var reader = new EventLogReader(query);

        var events = new List<LoggedEvent>();
        EventRecord? record;
        while (events.Count < maxEvents && (record = reader.ReadEvent()) is not null)
        {
            using (record)
            {
                var fields = record.Properties.Select(property => property.Value?.ToString() ?? string.Empty).ToList();
                events.Add(new LoggedEvent(record.Id, record.ProviderName ?? string.Empty, record.TimeCreated ?? DateTime.MinValue, fields)
                {
                    NamedData = includeNamedData ? ReadNamedData(record) : new Dictionary<string, string>(),
                    Level = record.Level ?? 0,
                });
            }
        }
        return events;
    }

    private static Dictionary<string, string> ReadNamedData(EventRecord record)
    {
        var data = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var document = System.Xml.Linq.XDocument.Parse(record.ToXml());
        foreach (var element in document.Descendants().Where(element => element.Name.LocalName == "Data"))
        {
            var name = element.Attribute("Name")?.Value;
            if (name is not null) data[name] = element.Value;
        }
        return data;
    }

    /// <summary>Names the program that crashed or froze most often in the last week, so "a program keeps crashing" gets an answer.</summary>
    public static CheckResult CheckRecentCrashes()
    {
        const string techCommand = "Get-WinEvent -LogName Application | Where-Object { $_.Id -in 1000,1002 } | Group-Object { $_.Properties[0].Value } | Sort-Object Count -Descending";

        try
        {
            var events = ReadCrashEvents(CrashRules.WindowDays);
            return CrashRules.Summarize(events) with { TechCommand = techCommand, TechDetail = CrashRules.DescribeEvents(events), Tables = CrashRules.BuildTables(events) };
        }
        catch (EventLogException exception)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the Application event log.", techCommand, CheckText.DescribeException(exception));
        }
        catch (UnauthorizedAccessException exception)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the Application event log (access denied).", techCommand, CheckText.DescribeException(exception));
        }
    }

    /// <summary>Application Error (1000) and Application Hang (1002) entries, newest first. A crash lists the failing file and Windows' error code; a freeze lists neither.</summary>
    private static IReadOnlyList<CrashEvent> ReadCrashEvents(int days)
    {
        const int failingModuleField = 3;
        const int exceptionCodeField = 6;
        var query = $"*[System[Provider[@Name='Application Error' or @Name='Application Hang'] and (EventID=1000 or EventID=1002) and {WithinDays(days)}]]";
        return ReadEvents("Application", query)
            .Select(logged => new CrashEvent(
                Program: logged.Fields.Count > 0 ? logged.Fields[0] : "unknown program",
                FaultingModule: logged.Id == 1000 && logged.Fields.Count > failingModuleField ? logged.Fields[failingModuleField] : "unknown",
                WasFreeze: logged.Id == 1002,
                Time: logged.Time,
                ExceptionCode: logged.Id == 1000 && logged.Fields.Count > exceptionCodeField ? logged.Fields[exceptionCodeField] : string.Empty))
            .ToList();
    }

    /// <summary>Crashes of Windows' own desktop, Start menu, search and Settings programs over the last month.</summary>
    public static CheckResult CheckWindowsShellCrashes()
    {
        const string techCommand = "Get-WinEvent -FilterHashtable @{LogName='Application';Id=1000,1002;StartTime=(Get-Date).AddDays(-30)} | Where-Object { $_.Properties[0].Value -in 'explorer.exe','SystemSettings.exe','ShellExperienceHost.exe','StartMenuExperienceHost.exe' }";
        try
        {
            var shellEvents = ReadCrashEvents(CrashRules.ShellWindowDays).Where(crash => CrashRules.IsWindowsShellProgram(crash.Program)).ToList();
            return CrashRules.SummarizeWindowsShell(shellEvents) with
            {
                TechCommand = techCommand,
                TechDetail = shellEvents.Count == 0 ? "No crash or hang entries for Windows' shell programs." : CrashRules.DescribeEvents(shellEvents),
                Tables = CrashRules.BuildTables(shellEvents, CrashRules.ShellWindowDays),
            };
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the Application event log.", techCommand, CheckText.DescribeException(exception));
        }
    }

    private const int MillisecondsPerDay = 86_400_000;

    /// <summary>The XPath test for an entry newer than this many days, to put inside a query's [System[...]] part.</summary>
    internal static string WithinDays(int days) => $"TimeCreated[timediff(@SystemTime) <= {days * (long)MillisecondsPerDay}]";

    /// <summary>Errors from the last 24 hours, with Microsoft's documented harmless DistributedCOM noise set aside and the biggest real source named.</summary>
    public static CheckResult CheckRecentSystemErrors()
    {
        const string techCommand = "Get-WinEvent -FilterHashtable @{LogName='System';Level=2;StartTime=(Get-Date).AddDays(-1)} | Group-Object ProviderName,Id | Sort-Object Count -Descending";
        try
        {
            var errors = ReadEvents("System", $"*[System[(Level=2) and TimeCreated[timediff(@SystemTime) <= {MillisecondsPerDay}]]]", maxEvents: 2000)
                .Select(logged => new LoggedError(logged.Provider, logged.Id))
                .ToList();

            return ErrorRules.SummarizeSystemErrors(errors) with { TechCommand = techCommand, TechDetail = ErrorRules.DescribeSources(errors), Tables = ErrorRules.BuildTables(errors) };
        }
        catch (EventLogException exception)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the System event log.", techCommand, CheckText.DescribeException(exception));
        }
        catch (UnauthorizedAccessException exception)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the System event log (access denied).", techCommand, CheckText.DescribeException(exception));
        }
    }

    /// <summary>Errors the processor, memory and PCI Express devices reported through Windows (WHEA), split into fixed-by-the-hardware and fatal.</summary>
    public static CheckResult CheckHardwareErrors()
    {
        const string techCommand = "Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-WHEA-Logger';Level=2,3;StartTime=(Get-Date).AddDays(-30)}";
        try
        {
            var events = ReadEvents("System", WheaRules.BuildQuery())
                .Select(logged => WheaRules.ToEvent(logged.Time, logged.Id, logged.Level))
                .ToList();
            return WheaRules.Judge(events) with { TechCommand = techCommand, TechDetail = WheaRules.DescribeEvents(events), Tables = WheaRules.BuildTables(events) };
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the hardware error log.", techCommand, CheckText.DescribeException(exception));
        }
    }

    /// <summary>Every time Windows Memory Diagnostic ran and what it found. Windows only runs it when someone starts it.</summary>
    public static CheckResult CheckMemoryTestResults()
    {
        const string techCommand = "Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-MemoryDiagnostics-Results'}";
        try
        {
            var runs = ReadEvents("System", MemoryRules.BuildTestQuery())
                .Select(logged => (logged.Time, Outcome: MemoryRules.ClassifyTest(logged.Id)))
                .Where(run => run.Outcome is not null)
                .Select(run => new MemoryTestRun(run.Time, run.Outcome!.Value))
                .ToList();
            return MemoryRules.JudgeTests(runs) with { TechCommand = techCommand, TechDetail = MemoryRules.DescribeTests(runs), Tables = MemoryRules.BuildTestTables(runs) };
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the memory test history.", techCommand, CheckText.DescribeException(exception));
        }
    }

    /// <summary>Times Windows stopped the graphics driver because it wasn't answering and started it again (Display event 4101).</summary>
    public static CheckResult CheckGraphicsResets()
    {
        const string techCommand = "Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Display';Id=4101;StartTime=(Get-Date).AddDays(-30)}";
        try
        {
            var resets = ReadEvents("System", GraphicsResetRules.BuildQuery())
                .Select(logged => GraphicsResetRules.ToReset(logged.Time, logged.Fields))
                .ToList();
            return GraphicsResetRules.Judge(resets) with { TechCommand = techCommand, TechDetail = GraphicsResetRules.DescribeResets(resets), Tables = GraphicsResetRules.BuildTables(resets) };
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the graphics driver history.", techCommand, CheckText.DescribeException(exception));
        }
    }

    /// <summary>
    /// Every entry Windows logs when a drive fails a read or write, is retried, resets or reports damage (see <see cref="StorageErrorRules"/>),
    /// with the drive named where the entry says which one.
    /// </summary>
    public static CheckResult CheckDiskErrors()
    {
        const string techCommand = "Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='disk','Ntfs','stornvme','storahci';StartTime=(Get-Date).AddDays(-30)}";
        try
        {
            var events = ReadEvents("System", StorageErrorRules.BuildQuery())
                .Select(logged => (logged, Kind: StorageErrorRules.Classify(logged.Provider, logged.Id)))
                .Where(entry => entry.Kind is not null)
                .Select(entry => new StorageEvent(entry.logged.Time, entry.Kind!.Value, StorageErrorRules.FindDiskNumber(entry.logged.Fields)))
                .ToList();
            var driveNames = DriveRules.NameDrivesByDiskNumber(EnvironmentInfoService.GatherDriveInventory());

            return StorageErrorRules.Judge(events) with
            {
                TechCommand = techCommand,
                TechDetail = StorageErrorRules.DescribeEvents(events),
                Tables = StorageErrorRules.BuildTables(events, driveNames),
            };
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the System event log for drive errors.", techCommand, CheckText.DescribeException(exception));
        }
    }
}
