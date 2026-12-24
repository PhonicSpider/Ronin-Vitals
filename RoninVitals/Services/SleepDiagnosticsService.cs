using System.Diagnostics.Eventing.Reader;
using RoninVitals.Models;
using RoninVitals.Services.Admin;

namespace RoninVitals.Services;

public static class SleepDiagnosticsService
{
    private const int MaxWakesRead = 100;
    private const long MillisecondsPerDay = 86_400_000;
    private static readonly TimeSpan ToolTimeout = TimeSpan.FromSeconds(15);

    public static CheckResult CheckSleepBlockers()
    {
        const string techCommand = "powercfg /requests";
        if (OutputLanguage.NotReadableHere(techCommand) is { } notReadable) return notReadable;
        if (!ElevationService.IsElevated)
            return AdminAccess.Check(AdminJobs.SleepBlockers, new CheckResult(CheckStatus.NotChecked, "Seeing what keeps the PC awake needs administrator rights.", techCommand));

        var run = ProcessRunner.Run("powercfg", "/requests", ToolTimeout);
        if (!run.Succeeded)
            return new CheckResult(CheckStatus.NotChecked, "Couldn't ask Windows what is keeping the PC awake.", techCommand, run.Output);

        return SleepRules.JudgeRequests(SleepRules.ParseRequests(run.Output)) with { TechCommand = techCommand, TechDetail = run.Output };
    }

    public static CheckResult CheckWakeDevices()
    {
        const string techCommand = "powercfg /devicequery wake_armed";
        if (OutputLanguage.NotReadableHere(techCommand) is { } notReadable) return notReadable;

        var run = ProcessRunner.Run("powercfg", "/devicequery wake_armed", ToolTimeout);
        if (!run.Succeeded)
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read which devices can wake the PC.", techCommand, run.Output);

        return SleepRules.JudgeWakeDevices(SleepRules.ParseWakeDevices(run.Output)) with { TechCommand = techCommand, TechDetail = run.Output };
    }

    public static CheckResult CheckRecentWakes()
    {
        const string techCommand = "Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-Power-Troubleshooter';Id=1}";
        try
        {
            var query = $"*[System[Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1 and TimeCreated[timediff(@SystemTime) <= {SleepRules.WakeLookbackDays * MillisecondsPerDay}]]]";
            var wakes = EventLogDiagnosticsService.ReadEvents("System", query, MaxWakesRead, includeNamedData: true)
                .Select(logged => new WakeEvent(logged.Time, logged.NamedData.GetValueOrDefault("WakeSourceText")?.Trim() ?? string.Empty))
                .ToList();

            return SleepRules.JudgeWakes(wakes) with { TechCommand = techCommand, TechDetail = $"{wakes.Count} wake(s) read.", Tables = SleepRules.BuildWakeTables(wakes) };
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read when the PC has woken from sleep.", techCommand, CheckText.DescribeException(exception));
        }
    }
}
