using System.Management;

namespace RoninVitals.Services;

public enum DriveHealthLevel
{
    Healthy,
    Warning,
    Unhealthy,
    Unknown
}

/// <summary>What Windows says about one physical disk. The codes are the values of MSFT_PhysicalDisk, turned into words by <see cref="DriveRules"/>.</summary>
public sealed record PhysicalDiskDetail(
    string Name, int MediaTypeCode, int BusTypeCode, long SizeBytes,
    DriveHealthLevel Health, IReadOnlyList<int> StatusCodes, IReadOnlyList<string> DriveLetters);

/// <param name="DiskSummaries">One "name: status" entry per physical disk, for Tech Mode.</param>
/// <param name="Disks">The same disks in full, for the report.</param>
public sealed record DriveHealthResult(
    DriveHealthLevel Level, int TotalDisks, IReadOnlyList<string> ConcerningDisks,
    IReadOnlyList<string>? DiskSummaries = null, IReadOnlyList<PhysicalDiskDetail>? Disks = null);

/// <summary>
/// Read-only physical-disk health via MSFT_PhysicalDisk.HealthStatus in the
/// root\Microsoft\Windows\Storage namespace - the same WMI class PowerShell's
/// Get-PhysicalDisk reads from. This is strictly a query: no repair, no partition or
/// volume changes, nothing that writes to the disk. It cannot brick a drive and cannot
/// trip BitLocker, which reacts to boot/TPM/partition-table changes, not to WMI reads.
/// Do not add write/repair calls here - see the "safe fix whitelist" item on the build
/// checklist before wiring up anything that touches the disk itself.
/// </summary>
public static class DriveHealthService
{
    public static DriveHealthResult GetOverallHealth()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\Microsoft\Windows\Storage",
                "SELECT FriendlyName, HealthStatus, OperationalStatus, MediaType, BusType, Size, DeviceId FROM MSFT_PhysicalDisk");

            var concerning = new List<string>();
            var summaries = new List<string>();
            var details = new List<PhysicalDiskDetail>();
            var total = 0;
            var worst = DriveHealthLevel.Healthy;

            foreach (ManagementBaseObject disk in searcher.Get())
            {
                using (disk)
                {
                    total++;
                    var name = disk["FriendlyName"]?.ToString() ?? "Unknown disk";
                    var statusCodes = ReadStatusCodes(disk["OperationalStatus"]);
                    var level = DriveRules.JudgeDiskStatus(ReadCode(disk["HealthStatus"]), statusCodes);
                    summaries.Add($"{name}: {level}");
                    uint? diskNumber = disk["DeviceId"] is string idText && uint.TryParse(idText, out var parsed) ? parsed : null;
                    details.Add(new PhysicalDiskDetail(
                        name, ReadCode(disk["MediaType"]) ?? 0, ReadCode(disk["BusType"]) ?? 0, ReadSize(disk["Size"]), level, statusCodes,
                        diskNumber is { } number ? EnvironmentInfoService.GetDriveLettersForIndex(number) : []));

                    if (level == DriveHealthLevel.Unhealthy)
                    {
                        worst = DriveHealthLevel.Unhealthy;
                        concerning.Add($"{name} ({DriveRules.DescribeConcern(level, statusCodes)})");
                    }
                    else if (level == DriveHealthLevel.Warning)
                    {
                        if (worst != DriveHealthLevel.Unhealthy) worst = DriveHealthLevel.Warning;
                        concerning.Add($"{name} ({DriveRules.DescribeConcern(level, statusCodes)})");
                    }
                }
            }

            return new DriveHealthResult(total == 0 ? DriveHealthLevel.Unknown : worst, total, concerning, summaries, details);
        }
        catch (ManagementException)
        {
            // Storage WMI provider unavailable on this system - report unknown rather than guessing.
            return new DriveHealthResult(DriveHealthLevel.Unknown, 0, Array.Empty<string>());
        }
        catch (UnauthorizedAccessException)
        {
            return new DriveHealthResult(DriveHealthLevel.Unknown, 0, Array.Empty<string>());
        }
    }

    private static int? ReadCode(object? value) => value is null ? null : Convert.ToInt32(value);

    private static long ReadSize(object? value) => value is null ? 0 : Convert.ToInt64(value);

    /// <summary>OperationalStatus is a list of codes, and a few providers return one number on its own.</summary>
    private static IReadOnlyList<int> ReadStatusCodes(object? value) => value switch
    {
        null => [],
        Array codes => codes.Cast<object>().Select(Convert.ToInt32).ToList(),
        _ => [Convert.ToInt32(value)],
    };
}
