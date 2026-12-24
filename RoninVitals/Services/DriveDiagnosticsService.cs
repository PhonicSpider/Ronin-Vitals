using System.IO;
using System.Text.Json;
using RoninVitals.Models;
using RoninVitals.Services.Admin;

namespace RoninVitals.Services;

/// <summary>Read-only drive checks for the drive cards: Windows' health verdict and the drives' own wear, temperature and error counters.</summary>
public static class DriveDiagnosticsService
{
    private static readonly TimeSpan ReliabilityTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Windows' own good / warning / failing verdict for each physical disk (see DriveHealthService).</summary>
    public static CheckResult CheckDriveHealth()
    {
        const string techCommand = "Get-PhysicalDisk | Select FriendlyName,MediaType,HealthStatus,OperationalStatus";
        var health = DriveHealthService.GetOverallHealth();
        var partitionCount = DriveInfo.GetDrives().Count(drive => drive.DriveType == DriveType.Fixed && drive.IsReady);
        var detail = health.DiskSummaries is { Count: > 0 } ? string.Join("; ", health.DiskSummaries) : "No physical disks reported.";

        var result = health.Level switch
        {
            DriveHealthLevel.Healthy => new CheckResult(CheckStatus.Pass, HealthyDriveMessage(health.TotalDisks, partitionCount)),
            DriveHealthLevel.Warning => new CheckResult(CheckStatus.Warn, $"{string.Join(", ", health.ConcerningDisks)} showing early warning signs."),
            DriveHealthLevel.Unhealthy => new CheckResult(CheckStatus.Bad, $"{string.Join(", ", health.ConcerningDisks)} reporting a failure warning - back up now."),
            _ => new CheckResult(CheckStatus.NotChecked, "Couldn't read drive health status on this system."),
        };
        return result with { TechCommand = techCommand, TechDetail = detail, Tables = DriveRules.BuildHealthTables(health.Disks ?? []) };
    }

    /// <summary>Phrasing scales with disk count so it never contradicts the vitals strip's drive-letter count (physical disks and partitions differ).</summary>
    private static string HealthyDriveMessage(int diskCount, int partitionCount) => diskCount switch
    {
        1 => "Your drive has come back healthy across all partitions.",
        2 => $"Both drives have come back healthy across {partitionCount} drive partitions.",
        _ => $"All {diskCount} drives report healthy across {partitionCount} drive partitions.",
    };

    private const string ReliabilityCommand = "Get-PhysicalDisk | Get-StorageReliabilityCounter | Select DeviceId,Wear,Temperature,PowerOnHours,ReadErrorsUncorrected,WriteErrorsUncorrected";

    /// <summary>What the drives' own counters said, or the finished result to show when they couldn't be read.</summary>
    private sealed record ReliabilityReading(IReadOnlyList<DiskReliability>? Disks, CheckResult? Failure);

    /// <summary>Reads SSD wear, temperature and uncorrected read errors. Windows only allows this with administrator rights.</summary>
    private static ReliabilityReading ReadReliability()
    {
        const string script =
            "$disks = @(Get-PhysicalDisk | ForEach-Object { $counter = $_ | Get-StorageReliabilityCounter; " +
            "[pscustomobject]@{ Name = $_.FriendlyName; Wear = $counter.Wear; Temperature = $counter.Temperature; PowerOnHours = $counter.PowerOnHours; ReadErrorsUncorrected = $counter.ReadErrorsUncorrected; WriteErrorsUncorrected = $counter.WriteErrorsUncorrected } }); " +
            "ConvertTo-Json -InputObject $disks -Compress";

        var run = PowerShellRunner.Run(script, ReliabilityTimeout);
        if (!run.Succeeded)
            return new ReliabilityReading(null, new CheckResult(CheckStatus.NotChecked, "Couldn't read wear and temperature from your drives.", ReliabilityCommand, run.TimedOut ? "Timed out." : run.Error));

        try
        {
            return new ReliabilityReading(DriveRules.ParseReliability(run.Output), null);
        }
        catch (JsonException exception)
        {
            return new ReliabilityReading(null, new CheckResult(CheckStatus.NotChecked, "Couldn't understand what the drives reported.", ReliabilityCommand, CheckText.DescribeException(exception)));
        }
    }

    private static CheckResult NeedsAdmin() =>
        new(CheckStatus.NotChecked, "Reading drive wear and temperature needs administrator rights.", ReliabilityCommand);

    public static CheckResult CheckDriveWear()
    {
        if (!ElevationService.IsElevated) return AdminAccess.Check(AdminJobs.DriveWear, NeedsAdmin());

        var reading = ReadReliability();
        if (reading.Failure is { } failure) return failure;

        var disks = reading.Disks!;
        var detail = string.Join("; ", disks.Select(disk => $"{disk.Name}: wear {Show(disk.WearPercent, "%")}, {Show(disk.TemperatureCelsius, " °C")}, {Show(disk.PowerOnHours, " h")} powered on, {Show(disk.UncorrectedReadErrors, "")} read errors, {Show(disk.UncorrectedWriteErrors, "")} write errors"));
        return DriveRules.JudgeReliability(disks) with { TechCommand = ReliabilityCommand, TechDetail = detail, Tables = DriveRules.BuildReliabilityTables(disks) };
    }

    /// <summary>The same counters as the wear check, asked a different question: are the drives running hot?</summary>
    public static CheckResult CheckDriveTemperature()
    {
        if (!ElevationService.IsElevated) return AdminAccess.Check(AdminJobs.DriveTemperature, NeedsAdmin());

        var reading = ReadReliability();
        if (reading.Failure is { } failure) return failure;

        var disks = reading.Disks!;
        var detail = disks.Count == 0 ? "No drives reported." : string.Join("; ", disks.Select(disk => $"{disk.Name}: {Show(disk.TemperatureCelsius, " °C")}"));
        return DriveRules.JudgeTemperatures(disks) with { TechCommand = ReliabilityCommand, TechDetail = detail, Tables = DriveRules.BuildTemperatureTables(disks) };
    }

    private static string Show<T>(T? value, string unit) where T : struct => value is null ? "not reported" : $"{value}{unit}";
}
