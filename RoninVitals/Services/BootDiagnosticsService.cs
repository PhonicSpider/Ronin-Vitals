using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using RoninVitals.Models;
using RoninVitals.Services.Admin;

namespace RoninVitals.Services;

/// <summary>Read-only checks about how Windows starts and shuts down.</summary>
public static class BootDiagnosticsService
{
    private const string BootPerformanceLog = "Microsoft-Windows-Diagnostics-Performance/Operational";
    private const int BootsToAverage = 5;
    private const int SlowdownEventsToRead = 300;
    private const int SlowdownLookbackDays = 30;
    private static readonly TimeSpan DiskFlagTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan BootConfigTimeout = TimeSpan.FromSeconds(15);

    [DllImport("kernel32.dll")]
    private static extern bool GetFirmwareType(out int firmwareType);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    private const int FirmwareTypeUefi = 2;
    private const int CleanBootMetric = 67; // 0 = normal start, 1 = Safe Mode, 2 = Safe Mode with networking

    public static CheckResult CheckStartupTime()
    {
        const string techCommand = "Get-WinEvent -LogName 'Microsoft-Windows-Diagnostics-Performance/Operational' | Where-Object Id -in 100,101,102,103";
        try
        {
            var boots = EventLogDiagnosticsService.ReadEvents(BootPerformanceLog, "*[System[(EventID=100)]]", BootsToAverage, includeNamedData: true)
                .Select(boot => (boot.Time, Seconds: ReadBootSeconds(boot.NamedData)))
                .Where(boot => boot.Seconds.HasValue)
                .Select(boot => new BootTimeReading(boot.Time, boot.Seconds!.Value))
                .ToList();
            var slowdowns = ReadSlowdowns();

            var detail = boots.Count == 0 ? "No boot-time (event 100) records found." : $"Recent boot times: {string.Join(", ", boots.Select(boot => $"{boot.Seconds:0}s"))}.";
            return BootRules.JudgeBootReadings(boots, DateTime.Now) with
            {
                TechCommand = techCommand,
                TechDetail = detail,
                Tables = [.. BootRules.BuildBootTimeTables(boots), .. BootRules.BuildSlowdownTables(slowdowns)],
            };
        }
        catch (EventLogNotFoundException)
        {
            return BootRules.JudgeBootTimes([]) with { TechCommand = techCommand, TechDetail = $"Log '{BootPerformanceLog}' not found." };
        }
        catch (UnauthorizedAccessException exception)
        {
            var needsAdmin = new CheckResult(CheckStatus.NotChecked, "Reading Windows' start-up timing log needs administrator rights.", techCommand, CheckText.DescribeException(exception));
            return ElevationService.IsElevated ? needsAdmin : AdminAccess.Check(AdminJobs.StartupTime, needsAdmin);
        }
        catch (EventLogException exception)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read Windows' start-up timing log.", techCommand, CheckText.DescribeException(exception));
        }
    }

    private static double? ReadBootSeconds(IReadOnlyDictionary<string, string> eventData) =>
        eventData.TryGetValue("BootTime", out var milliseconds) && double.TryParse(milliseconds, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value / 1000.0 : null;

    private static List<StartupSlowdown> ReadSlowdowns()
    {
        var query = $"*[System[(EventID=101 or EventID=102 or EventID=103) and {EventLogDiagnosticsService.WithinDays(SlowdownLookbackDays)}]]";
        return EventLogDiagnosticsService.ReadEvents(BootPerformanceLog, query, SlowdownEventsToRead, includeNamedData: true)
            .Select(logged => BootRules.ToSlowdown(logged.Id, logged.NamedData))
            .OfType<StartupSlowdown>()
            .ToList();
    }

    /// <summary>Counts unexpected shutdowns (Kernel-Power 41) and blue screens (BugCheck 1001) from the last 30 days.</summary>
    public static CheckResult CheckUnexpectedShutdowns()
    {
        const string techCommand = "Get-WinEvent -FilterHashtable @{LogName='System';Id=41,1001}";
        var window = EventLogDiagnosticsService.WithinDays(BootRules.ShutdownWindowDays);
        try
        {
            var unexpected = EventLogDiagnosticsService.ReadEvents("System", $"*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41 and {window}]]", includeNamedData: true)
                .Select(logged => ShutdownRules.Classify(logged.Time, logged.NamedData))
                .Where(shutdown => shutdown.Cause != ShutdownCause.BlueScreen) // a blue screen is counted from its own entry below
                .Select(shutdown => shutdown.Time)
                .ToList();
            var blueScreens = EventLogDiagnosticsService.ReadEvents("System", $"*[System[Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001 and {window}]]")
                .Select(screen => new BlueScreen(screen.Time, (screen.Fields.Count > 0 ? BootRules.ExtractStopCode(screen.Fields[0]) : null) ?? "unknown"))
                .ToList();

            var detail = $"Unexpected shutdowns (event 41): {unexpected.Count}. Blue screens (event 1001): {blueScreens.Count}{(blueScreens.Count > 0 ? $", codes {string.Join(", ", blueScreens.Select(screen => screen.StopCode).Distinct())}" : "")}.";
            var judged = BootRules.JudgeShutdowns(unexpected.Count, blueScreens.Select(screen => screen.StopCode).ToList());
            return judged with
            {
                ResultText = judged.ResultText + StopCodeRules.DescribeRepeats(blueScreens),
                TechCommand = techCommand,
                TechDetail = detail,
                Tables = [.. StopCodeRules.BuildTables(blueScreens, BootRules.ShutdownWindowDays), .. BootRules.BuildShutdownTables(unexpected)],
            };
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the shutdown history.", techCommand, CheckText.DescribeException(exception));
        }
    }

    /// <summary>Every full start of Windows in the last 30 days, so a restart loop shows up.</summary>
    public static CheckResult CheckStartHistory()
    {
        const string techCommand = "Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-Kernel-General';Id=12;StartTime=(Get-Date).AddDays(-30)}";
        try
        {
            var starts = EventLogDiagnosticsService.ReadEvents("System", StartHistoryRules.BuildQuery()).Select(logged => logged.Time).ToList();
            return StartHistoryRules.Judge(starts) with { TechCommand = techCommand, TechDetail = StartHistoryRules.Describe(starts), Tables = StartHistoryRules.BuildTables(starts) };
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read how often Windows has started.", techCommand, CheckText.DescribeException(exception));
        }
    }

    /// <summary>Services and drivers Windows logged as failing to start or stopping in the last week.</summary>
    public static CheckResult CheckServiceFailures()
    {
        const string techCommand = "Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Service Control Manager';Id=7000,7001,7009,7011,7023,7026,7031,7034;StartTime=(Get-Date).AddDays(-7)}";
        try
        {
            var failures = EventLogDiagnosticsService.ReadEvents("System", ServiceFailureRules.BuildQuery(), maxEvents: 1000)
                .SelectMany(logged => ServiceFailureRules.ToFailures(logged.Id, logged.Time, logged.Fields))
                .ToList();
            return ServiceFailureRules.Judge(failures) with { TechCommand = techCommand, TechDetail = ServiceFailureRules.Describe(failures), Tables = ServiceFailureRules.BuildTables(failures) };
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the list of services that failed.", techCommand, CheckText.DescribeException(exception));
        }
    }

    /// <summary>Safe Mode, Fast Startup, Secure Boot and the firmware type: the settings that decide how Windows comes up.</summary>
    public static CheckResult CheckStartConfiguration()
    {
        const string techCommand = "bcdedit /enum {current}; (Get-ItemProperty 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Power').HiberbootEnabled; Confirm-SecureBootUEFI";
        try
        {
            var configuration = ReadStartConfiguration();
            return StartConfigurationRules.Judge(configuration) with
            {
                TechCommand = techCommand,
                TechDetail = StartConfigurationRules.Describe(configuration),
                Tables = StartConfigurationRules.BuildTables(configuration),
            };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read how this PC is set to start.", techCommand, CheckText.DescribeException(exception));
        }
    }

    private static StartConfiguration ReadStartConfiguration()
    {
        var isUefi = GetFirmwareType(out var firmwareType) && firmwareType == FirmwareTypeUefi;
        return new StartConfiguration(
            IsUefi: isUefi,
            SecureBootOn: ReadDword(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled") is { } secureBoot ? secureBoot == 1 : null,
            FastStartupOn: ReadDword(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled") == 1
                           && ReadDword(@"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled") != 0,
            InSafeModeNow: GetSystemMetrics(CleanBootMetric) != 0,
            SafeModeNextStart: ReadSafeModeSetting(),
            SinceFullRestart: TimeSpan.FromMilliseconds(Environment.TickCount64));
    }

    private static int? ReadDword(string subKey, string valueName)
    {
        using var key = NativeRegistry.LocalMachine.OpenSubKey(subKey);
        return key?.GetValue(valueName) is int value ? value : null;
    }

    private const int SafeModeOff = 0;
    private const int SafeModeSet = 1;
    private const int SafeModeUnknown = 2;

    /// <summary>Reading the boot configuration needs administrator rights, so without them it is asked of the helper; "unknown" when that isn't possible.</summary>
    private static bool? ReadSafeModeSetting()
    {
        var exitCode = ElevationService.IsElevated ? ReadSafeModeExitCode() : AdminAccess.Session.Run(AdminJobs.SafeMode).ExitCode;
        return exitCode switch { SafeModeOff => false, SafeModeSet => true, _ => null };
    }

    internal static int ReadSafeModeExitCode()
    {
        var run = ProcessRunner.Run("bcdedit.exe", ["/enum", "{current}"], BootConfigTimeout);
        if (!run.Succeeded) return SafeModeUnknown;
        return StartConfigurationRules.IsSafeBootSet(run.Output) ? SafeModeSet : SafeModeOff;
    }

    /// <summary>Windows writes a log whenever Startup Repair runs. It exists only if Windows once couldn't start.</summary>
    public static CheckResult CheckStartupRepairHistory()
    {
        const string techCommand = "Get-Content C:\\Windows\\System32\\Logfiles\\Srt\\SrtTrail.txt";
        var logPath = Path.Combine(SystemTools.NativeSystemDirectory, "Logfiles", "Srt", "SrtTrail.txt");
        try
        {
            if (!File.Exists(logPath))
                return StartConfigurationRules.JudgeStartupRepair(null) with { TechCommand = techCommand, TechDetail = $"{logPath} does not exist." };

            if (OutputLanguage.NotReadableHere(techCommand) is { } notReadable) return notReadable;

            var log = StartConfigurationRules.ParseStartupRepairLog(File.ReadAllText(logPath), File.GetLastWriteTime(logPath));
            return StartConfigurationRules.JudgeStartupRepair(log) with
            {
                TechCommand = techCommand,
                TechDetail = log is null ? "The log exists but has no repair record." : $"Attempts: {log.Attempts}. Root cause: {log.RootCause}",
                Tables = StartConfigurationRules.BuildStartupRepairTables(log),
            };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read Windows' Startup Repair log.", techCommand, CheckText.DescribeException(exception));
        }
    }

    public static CheckResult CheckRecoveryEnvironment()
    {
        const string techCommand = "reagentc /info";
        var configPath = Path.Combine(SystemTools.NativeSystemDirectory, "Recovery", "ReAgent.xml");
        try
        {
            return BootRules.JudgeRecoveryEnvironment(File.ReadAllText(configPath)) with { TechCommand = techCommand, TechDetail = $"Read {configPath}." };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read Windows' recovery settings.", techCommand, CheckText.DescribeException(exception));
        }
    }

    /// <summary>Asks NTFS whether each drive carries the "dirty" flag Windows sets when a disk check is needed. Needs administrator rights.</summary>
    public static CheckResult CheckDiskFlags()
    {
        const string techCommand = "fsutil dirty query C:";
        if (OutputLanguage.NotReadableHere(techCommand) is { } notReadable) return notReadable;

        if (!ElevationService.IsElevated)
            return AdminAccess.Check(AdminJobs.DiskFlags, new CheckResult(CheckStatus.NotChecked, "Reading the disk-check flag needs administrator rights.", techCommand));

        var drives = DriveInfo.GetDrives()
            .Where(drive => drive.DriveType == DriveType.Fixed && drive.IsReady)
            .Select(drive => (Drive: drive.Name.TrimEnd('\\'), State: QueryDirtyFlag(drive.Name.TrimEnd('\\'))))
            .ToList();

        var detail = string.Join("; ", drives.Select(drive => $"{drive.Drive} {drive.State}"));
        return BootRules.JudgeDirtyDrives(drives) with { TechCommand = techCommand, TechDetail = detail, Tables = BootRules.BuildDirtyTables(drives) };
    }

    private static DirtyState QueryDirtyFlag(string driveWithoutSlash)
    {
        var run = ProcessRunner.Run("fsutil.exe", ["dirty", "query", driveWithoutSlash], DiskFlagTimeout);
        return BootRules.InterpretDirtyQuery(run.Output);
    }
}
