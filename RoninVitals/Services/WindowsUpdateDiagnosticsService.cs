using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.ServiceProcess;
using Microsoft.Win32;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>Read-only checks about Windows Update: services, waiting updates, past failures, a pending restart and room to install.</summary>
public static class WindowsUpdateDiagnosticsService
{
    private static readonly string[] UpdateServiceNames = ["wuauserv", "bits", "cryptsvc", "TrustedInstaller"];
    private static readonly TimeSpan UpdateSearchTimeout = TimeSpan.FromSeconds(120);
    private const int FailureWindowDays = 30;
    private const long MillisecondsPerDay = 86_400_000;

    public static CheckResult CheckUpdateServices()
    {
        const string techCommand = "Get-Service wuauserv,bits,cryptsvc,TrustedInstaller | Select Name,Status,StartType";
        try
        {
            var states = UpdateServiceNames.Select(ReadService).ToList();
            var detail = string.Join("; ", states.Select(state => $"{state.Name}: {state.Status} ({state.StartMode})"));
            return UpdateRules.JudgeServices(states) with { TechCommand = techCommand, TechDetail = detail, Tables = UpdateRules.BuildServiceTables(states) };
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the Windows Update services.", techCommand, CheckText.DescribeException(exception));
        }
    }

    private static ServiceState ReadService(string name)
    {
        using var service = new ServiceController(name);
        return new ServiceState(name, service.Status, service.StartType);
    }

    public static CheckResult CheckPendingRestart()
    {
        const string techCommand = "Test-Path 'HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Component Based Servicing\\RebootPending'";
        var reasons = new List<string>();
        if (KeyExists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending")) reasons.Add("a Windows component update");
        if (KeyExists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")) reasons.Add("a Windows update");
        var routineFileReplacements = HasPendingFileRenames();

        var detail = $"Update markers: {(reasons.Count == 0 ? "none" : string.Join(", ", reasons))}. Routine file replacements waiting: {routineFileReplacements}.";
        return UpdateRules.SummarizePendingRestart(reasons, routineFileReplacements) with { TechCommand = techCommand, TechDetail = detail, Tables = UpdateRules.BuildRestartTables(reasons, routineFileReplacements) };
    }

    private static bool KeyExists(string subKeyPath)
    {
        using var key = NativeRegistry.LocalMachine.OpenSubKey(subKeyPath);
        return key is not null;
    }

    private static bool HasPendingFileRenames()
    {
        using var key = NativeRegistry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager");
        return key?.GetValue("PendingFileRenameOperations") is string[] { Length: > 0 };
    }

    /// <summary>Asks Windows Update itself what is waiting. Needs the internet and can take a minute, so only call from a background thread.</summary>
    public static CheckResult CheckPendingUpdates()
    {
        const string techCommand = "(New-Object -ComObject Microsoft.Update.Session).CreateUpdateSearcher().Search(\"IsInstalled=0 and IsHidden=0 and Type='Software'\").Updates | Select Title";
        const string script =
            "$searcher = (New-Object -ComObject Microsoft.Update.Session).CreateUpdateSearcher(); " +
            "$found = $searcher.Search(\"IsInstalled=0 and IsHidden=0 and Type='Software'\"); " +
            "foreach ($update in $found.Updates) { $update.Title }";

        var run = PowerShellRunner.Run(script, UpdateSearchTimeout);
        if (!run.Succeeded)
        {
            var why = run.TimedOut ? "the search took too long" : "Windows Update couldn't be reached";
            return new CheckResult(CheckStatus.NotChecked, $"Couldn't check for waiting updates ({why}). Check your internet connection and try again.", techCommand, run.Error);
        }

        var titles = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var detail = titles.Length == 0 ? "The search returned no updates." : string.Join("; ", titles);
        return UpdateRules.SummarizePendingUpdates(titles) with { TechCommand = techCommand, TechDetail = detail, Tables = UpdateRules.BuildPendingTables(titles) };
    }

    /// <summary>Failed installs and downloads from the last 30 days, with Windows' own error code so the cause can be named.</summary>
    public static CheckResult CheckUpdateFailures()
    {
        const string log = "Microsoft-Windows-WindowsUpdateClient/Operational";
        const string techCommand = "Get-WinEvent -LogName 'Microsoft-Windows-WindowsUpdateClient/Operational' | Where-Object Id -in 20,31";
        var query = $"*[System[(EventID=20 or EventID=31) and TimeCreated[timediff(@SystemTime) <= {FailureWindowDays * MillisecondsPerDay}]]]";

        try
        {
            var failures = EventLogDiagnosticsService.ReadEvents(log, query)
                .Select(logged => new UpdateFailure(
                    ErrorCode: UpdateRules.ToHexCode(logged.Fields.Count > 0 ? logged.Fields[0] : "unknown"),
                    UpdateTitle: logged.Fields.Count > 1 ? logged.Fields[1] : "an update",
                    Time: logged.Time))
                .ToList();

            var detail = failures.Count == 0
                ? "No install (20) or download (31) failures logged."
                : string.Join("; ", failures.Take(5).Select(failure => $"{failure.ErrorCode} {failure.UpdateTitle}"));
            return UpdateRules.SummarizeFailures(failures) with { TechCommand = techCommand, TechDetail = detail, Tables = UpdateRules.BuildFailureTables(failures) };
        }
        catch (EventLogNotFoundException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Windows hasn't recorded any update history on this PC, so there was nothing to check.", techCommand, $"Log '{log}' not found.");
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the Windows Update history.", techCommand, CheckText.DescribeException(exception));
        }
    }

    private const string UpdatePolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
    private const string UpdatePolicyAutoKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU";
    private const string UpdatePauseKey = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";
    private const string WindowsVersionKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    private static readonly string[] PolicyValueNames =
    [
        "DisableWindowsUpdateAccess", "DoNotConnectToWindowsUpdateInternetLocations", "SetDisableUXWUAccess", "WUServer",
        "TargetReleaseVersionInfo", "DeferFeatureUpdatesPeriodInDays", "DeferQualityUpdatesPeriodInDays", "NoAutoUpdate", "AUOptions",
    ];

    private static readonly string[] PauseValueNames = ["PauseUpdatesExpiryTime", "PauseFeatureUpdatesEndTime", "PauseQualityUpdatesEndTime"];

    private static readonly IReadOnlyList<UpdateServer> UpdateServers =
    [
        new("Windows Update downloads", "Where update files are downloaded from.", "http://download.windowsupdate.com"),
        new("Update service", "Tells Windows which updates apply to this PC.", "https://sls.update.microsoft.com"),
        new("Microsoft Update", "Finds updates for Windows and other Microsoft products.", "https://update.microsoft.com"),
    ];

    private static readonly TimeSpan UpdateServerTimeout = TimeSpan.FromSeconds(8);

    /// <summary>Policies, tweak-tool changes and pauses that stop or hold back Windows Update.</summary>
    public static CheckResult CheckUpdatePolicy()
    {
        const string techCommand = "Get-ItemProperty 'HKLM:\\SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsUpdate','HKLM:\\SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsUpdate\\AU','HKLM:\\SOFTWARE\\Microsoft\\WindowsUpdate\\UX\\Settings'";
        try
        {
            var settings = new List<UpdateSetting>();
            settings.AddRange(ReadSettings(UpdatePolicyKey, PolicyValueNames, UpdatePolicyRules.ToPolicySetting));
            settings.AddRange(ReadSettings(UpdatePolicyAutoKey, PolicyValueNames, UpdatePolicyRules.ToPolicySetting));
            settings.AddRange(ReadSettings(UpdatePauseKey, PauseValueNames, (name, value) => UpdatePolicyRules.ToPauseSetting(name, value, DateTime.Now)));

            var distinct = settings.GroupBy(setting => setting.Name).Select(group => group.First()).ToList();
            return UpdatePolicyRules.Judge(distinct) with { TechCommand = techCommand, TechDetail = UpdatePolicyRules.Describe(distinct), Tables = UpdatePolicyRules.BuildTables(distinct) };
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the Windows Update settings.", techCommand, CheckText.DescribeException(exception));
        }
    }

    private static IEnumerable<UpdateSetting> ReadSettings(string keyPath, string[] valueNames, Func<string, object?, UpdateSetting?> toSetting)
    {
        using var key = NativeRegistry.LocalMachine.OpenSubKey(keyPath);
        if (key is null) yield break;

        foreach (var valueName in valueNames)
        {
            if (toSetting(valueName, key.GetValue(valueName)) is { } setting)
                yield return setting;
        }
    }

    /// <summary>Whether this PC can reach the servers Windows Update downloads from.</summary>
    public static CheckResult CheckUpdateServers()
    {
        const string techCommand = "Test-NetConnection download.windowsupdate.com -Port 80; Test-NetConnection sls.update.microsoft.com -Port 443; Test-NetConnection update.microsoft.com -Port 443";
        try
        {
            using var client = SiteProbe.CreateClient(followRedirects: true, UpdateServerTimeout);
            var results = Task.WhenAll(UpdateServers.Select(server => SiteProbe.ProbeAsync(client, new PopularSite(server.Name, "Updates", server.Url)))).GetAwaiter().GetResult();
            var detail = string.Join("; ", results.Select(result => $"{result.Name}: {result.Detail}"));
            return UpdateRules.JudgeServers(results) with { TechCommand = techCommand, TechDetail = detail, Tables = UpdateRules.BuildServerTables(UpdateServers, results) };
        }
        catch (Exception exception)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't test whether Microsoft's update servers answer.", techCommand, CheckText.DescribeException(exception));
        }
    }

    /// <summary>When Windows Update last checked and last installed, from its own record.</summary>
    public static CheckResult CheckUpdateRecency()
    {
        const string techCommand = "(New-Object -ComObject Microsoft.Update.AutoUpdate).Results | Select LastSearchSuccessDate,LastInstallationSuccessDate";
        const string script =
            "$results = (New-Object -ComObject Microsoft.Update.AutoUpdate).Results; " +
            "$results.LastSearchSuccessDate.ToString('yyyy-MM-ddTHH:mm:ss', [Globalization.CultureInfo]::InvariantCulture); " +
            "$results.LastInstallationSuccessDate.ToString('yyyy-MM-ddTHH:mm:ss', [Globalization.CultureInfo]::InvariantCulture)";

        var run = PowerShellRunner.Run(script, TimeSpan.FromSeconds(30));
        var lines = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (!run.Succeeded || lines.Length < 2)
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read when Windows last checked for and installed updates.", techCommand, run.Error);

        var recency = new UpdateRecency(UpdateRecencyRules.ParseUtcDate(lines[0])?.ToLocalTime(), UpdateRecencyRules.ParseUtcDate(lines[1])?.ToLocalTime());
        var now = DateTime.Now;
        return UpdateRecencyRules.Judge(recency, now) with { TechCommand = techCommand, TechDetail = UpdateRecencyRules.Describe(recency), Tables = UpdateRecencyRules.BuildTables(recency, now) };
    }

    /// <summary>Whether the Windows version this PC runs still gets security updates.</summary>
    public static CheckResult CheckWindowsSupport()
    {
        const string techCommand = "Get-ItemProperty 'HKLM:\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion' | Select CurrentBuildNumber,UBR,DisplayVersion,EditionID";
        try
        {
            using var key = NativeRegistry.LocalMachine.OpenSubKey(WindowsVersionKey);
            if (key is null || !int.TryParse(key.GetValue("CurrentBuildNumber") as string, out var build))
                return new CheckResult(CheckStatus.NotChecked, "Couldn't read which version of Windows this is.", techCommand, "The build number isn't in the registry.");

            var version = new WindowsVersion(build, key.GetValue("DisplayVersion") as string ?? string.Empty, key.GetValue("EditionID") as string ?? string.Empty, key.GetValue("UBR") is int patch ? patch : 0);
            var today = DateTime.Today;
            return WindowsVersionRules.Judge(version, today) with { TechCommand = techCommand, TechDetail = WindowsVersionRules.Describe(version), Tables = WindowsVersionRules.BuildTables(version, today) };
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read which version of Windows this is.", techCommand, CheckText.DescribeException(exception));
        }
    }

    /// <summary>Updates install onto the drive Windows lives on, so that drive's free space matters more than the fullest drive's.</summary>
    public static CheckResult CheckSystemDriveSpace()
    {
        const string techCommand = "Get-PSDrive C | Select Used,Free";
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory)!;
            var drive = new DriveInfo(root);
            var freeGigabytes = drive.AvailableFreeSpace / 1_073_741_824.0;
            var totalGigabytes = drive.TotalSize / 1_073_741_824.0;
            var detail = $"{drive.Name} {freeGigabytes:0.0} GB free of {totalGigabytes:0.0} GB.";
            return UpdateRules.JudgeSystemDriveSpace(drive.Name, freeGigabytes) with
            {
                TechCommand = techCommand,
                TechDetail = detail,
                Tables = UpdateRules.BuildSpaceTables(drive.Name, freeGigabytes, totalGigabytes),
            };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read free space on the Windows drive.", techCommand, CheckText.DescribeException(exception));
        }
    }
}
