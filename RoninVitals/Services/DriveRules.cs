using System.Globalization;
using System.Text.Json;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>What the drive's own reliability counters report. Any value the drive doesn't provide is null.</summary>
public sealed record DiskReliability(string Name, int? WearPercent, int? TemperatureCelsius, long? PowerOnHours, long? UncorrectedReadErrors, long? UncorrectedWriteErrors = null);

public sealed record DriveSpace(string Name, double FreeGigabytes, double TotalGigabytes);

public static class DriveRules
{
    public const double RoomyGigabytes = 50;
    public const double CriticalGigabytes = 10;
    public const double WarnPercentFree = 15;
    public const double CriticalPercentFree = 5;

    public const int WornPercent = 70;
    public const int NearlyWornOutPercent = 90;
    public const int WarmDriveCelsius = 60;
    public const int HotDriveCelsius = 70;

    /// <summary>About five years of running time, after which drives fail noticeably more often.</summary>
    public const long OldDriveHours = 43_800;

    /// <summary>Reads the JSON the reliability-counter script prints: one object, or an array of them.</summary>
    public static IReadOnlyList<DiskReliability> ParseReliability(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        IEnumerable<JsonElement> items = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().ToList() : [root];
        return items.Select(item => new DiskReliability(
            Name: item.TryGetProperty("Name", out var name) ? name.GetString() ?? "Unknown disk" : "Unknown disk",
            WearPercent: ReadInt(item, "Wear"),
            TemperatureCelsius: ReadInt(item, "Temperature"),
            PowerOnHours: ReadLong(item, "PowerOnHours"),
            UncorrectedReadErrors: ReadLong(item, "ReadErrorsUncorrected"),
            UncorrectedWriteErrors: ReadLong(item, "WriteErrorsUncorrected"))).ToList();
    }

    // ── What Windows says about each physical drive ─────────────────────────

    /// <summary>
    /// Windows' health verdict combined with its operational status, so a drive that says "healthy" but also "predictive failure"
    /// or "lost communication" is still flagged. Status codes Windows uses for routine states (in service, starting) are not alarming.
    /// </summary>
    public static DriveHealthLevel JudgeDiskStatus(int? healthCode, IReadOnlyList<int> statusCodes)
    {
        var fromHealth = healthCode switch
        {
            0 => DriveHealthLevel.Healthy,
            1 => DriveHealthLevel.Warning,
            2 => DriveHealthLevel.Unhealthy,
            _ => DriveHealthLevel.Unknown,
        };

        var worst = statusCodes.Select(LevelForStatus).Append(fromHealth).OrderByDescending(Severity).First();
        if (Severity(worst) > 0) return worst;
        return fromHealth == DriveHealthLevel.Unknown ? DriveHealthLevel.Unknown : DriveHealthLevel.Healthy;
    }

    private static int Severity(DriveHealthLevel level) => level switch
    {
        DriveHealthLevel.Unhealthy => 2,
        DriveHealthLevel.Warning => 1,
        _ => 0,
    };

    private static DriveHealthLevel LevelForStatus(int statusCode) => statusCode switch
    {
        PredictiveFailureStatus or ErrorStatus or NonRecoverableErrorStatus => DriveHealthLevel.Unhealthy,
        DegradedStatus or StressedStatus or NoContactStatus or LostCommunicationStatus => DriveHealthLevel.Warning,
        _ => DriveHealthLevel.Healthy,
    };

    private const int DegradedStatus = 3;
    private const int StressedStatus = 4;
    private const int PredictiveFailureStatus = 5;
    private const int ErrorStatus = 6;
    private const int NonRecoverableErrorStatus = 7;
    private const int NoContactStatus = 12;
    private const int LostCommunicationStatus = 13;

    /// <summary>The reason a drive was flagged, in a few words: the status Windows gave if it raised the concern, otherwise its health verdict.</summary>
    public static string DescribeConcern(DriveHealthLevel level, IReadOnlyList<int> statusCodes)
    {
        var alarming = statusCodes.FirstOrDefault(code => Severity(LevelForStatus(code)) > 0);
        if (alarming != 0) return DescribeStatus(alarming).ToLowerInvariant();
        return level == DriveHealthLevel.Unhealthy ? "unhealthy" : "warning";
    }

    public static string DescribeStatus(int statusCode) => statusCode switch
    {
        2 => "OK",
        DegradedStatus => "Degraded",
        StressedStatus => "Stressed",
        PredictiveFailureStatus => "Predictive failure",
        ErrorStatus => "Error",
        NonRecoverableErrorStatus => "Non-recoverable error",
        8 => "Starting",
        9 => "Stopping",
        10 => "Stopped",
        11 => "In service",
        NoContactStatus => "No contact",
        LostCommunicationStatus => "Lost communication",
        _ => $"Status code {statusCode}",
    };

    private static string DescribeMedia(int mediaTypeCode) => mediaTypeCode switch
    {
        3 => "Hard drive",
        4 => "Solid-state drive",
        5 => "Storage-class memory",
        _ => "Not reported",
    };

    private static string DescribeConnection(int busTypeCode) => busTypeCode switch
    {
        3 => "ATA",
        7 => "USB",
        8 => "RAID",
        10 => "SAS",
        11 => "SATA",
        12 => "SD card",
        13 => "MMC card",
        17 => "NVMe",
        _ => "Other",
    };

    /// <summary>Sizes the way the drive is sold ("4 TB"), not the smaller figure Windows shows after counting in 1024s.</summary>
    internal static string DescribeSize(long bytes) =>
        bytes <= 0 ? "Not reported" : bytes >= 1_000_000_000_000 ? $"{bytes / 1e12:0.#} TB" : $"{bytes / 1e9:0} GB";

    /// <summary>"Samsung SSD 870 EVO 2TB (H:)" by the number Windows gives the disk, so a log entry that names "Disk 3" can say which drive that is.</summary>
    public static IReadOnlyDictionary<int, string> NameDrivesByDiskNumber(IReadOnlyList<DriveInventoryEntry> inventory) =>
        inventory
            .Where(entry => entry.DiskNumber is not null)
            .ToDictionary(
                entry => entry.DiskNumber!.Value,
                entry => entry.DriveLetters.Count == 0 ? entry.FriendlyName : $"{entry.FriendlyName} ({string.Join(", ", entry.DriveLetters)})");

    /// <summary>Every physical drive with its letters, type, connection, size and what Windows says about its health, so the reader can tell which drive is which.</summary>
    public static IReadOnlyList<ReportTable> BuildHealthTables(IReadOnlyList<PhysicalDiskDetail> disks)
    {
        if (disks.Count == 0) return [];

        var rows = disks
            .OrderByDescending(disk => Severity(disk.Health))
            .ThenBy(disk => disk.Name, StringComparer.OrdinalIgnoreCase)
            .Select(disk => new ReportRow(
                [
                    disk.Name,
                    disk.DriveLetters.Count == 0 ? "None" : string.Join(", ", disk.DriveLetters),
                    DescribeMedia(disk.MediaTypeCode),
                    DescribeConnection(disk.BusTypeCode),
                    DescribeSize(disk.SizeBytes),
                    DescribeVerdict(disk),
                ],
                Severity(disk.Health) > 0 ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal))
            .ToList();

        return [new ReportTable("Drives in this PC and what Windows says about them", ["Drive", "Letters", "Type", "Connection", "Size", "Windows says"], rows)];
    }

    private static string DescribeVerdict(PhysicalDiskDetail disk)
    {
        var concern = Severity(disk.Health) > 0 ? DescribeConcern(disk.Health, disk.StatusCodes) : null;
        return disk.Health switch
        {
            DriveHealthLevel.Healthy => "Healthy",
            DriveHealthLevel.Warning => $"Warning ({concern})",
            DriveHealthLevel.Unhealthy => $"Failing ({concern})",
            _ => "Not reported",
        };
    }

    /// <summary>The hottest drive decides. A drive that doesn't report a temperature isn't blamed.</summary>
    public static CheckResult JudgeTemperatures(IReadOnlyList<DiskReliability> disks)
    {
        var reporting = disks.Where(disk => disk.TemperatureCelsius is not null).OrderByDescending(disk => disk.TemperatureCelsius).ToList();
        if (reporting.Count == 0)
            return new CheckResult(CheckStatus.NotChecked, "Your drives don't report their temperature to Windows, so there's nothing to read.");

        var hottest = reporting[0];
        var reading = $"{hottest.Name} is {hottest.TemperatureCelsius} °C";
        if (hottest.TemperatureCelsius >= HotDriveCelsius)
            return new CheckResult(CheckStatus.Bad, $"{reading}, which is hot enough to shorten its life.");
        if (hottest.TemperatureCelsius >= WarmDriveCelsius)
            return new CheckResult(CheckStatus.Warn, $"{reading}, which is warm for a drive.");
        return new CheckResult(CheckStatus.Pass, $"Your drives are at a safe temperature (hottest: {hottest.Name}, {hottest.TemperatureCelsius} °C).");
    }

    public static IReadOnlyList<ReportTable> BuildTemperatureTables(IReadOnlyList<DiskReliability> disks)
    {
        if (disks.Count == 0) return [];

        var rows = disks
            .OrderByDescending(disk => disk.TemperatureCelsius ?? int.MinValue)
            .Select(disk => new ReportRow(
                [disk.Name, disk.TemperatureCelsius is { } celsius ? $"{celsius} °C" : "Not reported", DescribeDriveHeat(disk.TemperatureCelsius)],
                disk.TemperatureCelsius >= WarmDriveCelsius ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal))
            .ToList();

        return [new ReportTable("Drive temperatures", ["Drive", "Temperature", "Status"], rows,
            Note: "Hard drives often don't report a temperature to Windows. Solid-state drives on the motherboard (M.2) run warmest.")];
    }

    private static string DescribeDriveHeat(int? celsius) => celsius switch
    {
        null => "Not reported",
        >= HotDriveCelsius => "Hot",
        >= WarmDriveCelsius => "Warm",
        _ => "Normal",
    };

    /// <summary>Everything the drives' own counters report, one row per drive, with the ones worth a second look highlighted.</summary>
    public static IReadOnlyList<ReportTable> BuildReliabilityTables(IReadOnlyList<DiskReliability> disks)
    {
        if (disks.Count == 0) return [];

        var rows = disks.Select(disk => new ReportRow(
            [
                disk.Name,
                disk.WearPercent is { } wear ? $"{wear}%" : "Not reported",
                disk.TemperatureCelsius is { } celsius ? $"{celsius} °C" : "Not reported",
                DescribeHoursPoweredOn(disk.PowerOnHours),
                disk.UncorrectedReadErrors?.ToString(CultureInfo.InvariantCulture) ?? "Not reported",
                disk.UncorrectedWriteErrors?.ToString(CultureInfo.InvariantCulture) ?? "Not reported",
            ],
            NeedsAttention(disk) ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal)).ToList();

        return [new ReportTable("What each drive reports about itself", ["Drive", "Life used", "Temperature", "Time powered on", "Read errors it couldn't fix", "Write errors it couldn't fix"], rows,
            Note: "Drives over about five years old fail more often, so keep a backup of anything you can't replace. Hard drives often don't report wear.")];
    }

    private static bool NeedsAttention(DiskReliability disk) =>
        disk.WearPercent >= WornPercent || disk.TemperatureCelsius >= WarmDriveCelsius
        || disk.UncorrectedReadErrors > 0 || disk.UncorrectedWriteErrors > 0 || disk.PowerOnHours >= OldDriveHours;

    private static string DescribeHoursPoweredOn(long? hours)
    {
        if (hours is not { } known) return "Not reported";
        const int hoursPerDay = 24;
        const double hoursPerYear = 8760;
        return known < hoursPerDay * 90
            ? $"{known / hoursPerDay} days"
            : known < hoursPerYear * 2 ? $"{known / (hoursPerYear / 12):0} months" : $"{known / hoursPerYear:0.0} years";
    }

    /// <summary>Free and total space on each drive; a drive running low is highlighted.</summary>
    public static IReadOnlyList<ReportTable> BuildSpaceTables(IReadOnlyList<DriveSpace> drives)
    {
        if (drives.Count == 0) return [];

        var rows = drives.Select(drive =>
        {
            var percentFree = drive.TotalGigabytes <= 0 ? 0 : 100 * drive.FreeGigabytes / drive.TotalGigabytes;
            return new ReportRow(
                [drive.Name, $"{drive.FreeGigabytes:0} GB", $"{drive.TotalGigabytes:0} GB", $"{percentFree:0}%"],
                IsRunningLow(drive) ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal);
        }).ToList();

        return [new ReportTable("Free space on each drive", ["Drive", "Free", "Size", "Free %"], rows)];
    }

    public static CheckResult JudgeReliability(IReadOnlyList<DiskReliability> disks)
    {
        var withData = disks.Where(disk => disk.WearPercent is not null || disk.TemperatureCelsius is not null || disk.UncorrectedReadErrors is not null || disk.UncorrectedWriteErrors is not null).ToList();
        if (withData.Count == 0)
            return new CheckResult(CheckStatus.NotChecked, "Your drives don't report wear or temperature to Windows, so there's nothing more to read from them.");

        var worn = withData.Where(disk => disk.WearPercent >= WornPercent).ToList();
        var hot = withData.Where(disk => disk.TemperatureCelsius >= WarmDriveCelsius).ToList();
        var erroring = withData.Where(disk => disk.UncorrectedReadErrors > 0 || disk.UncorrectedWriteErrors > 0).ToList();

        if (worn.Any(disk => disk.WearPercent >= NearlyWornOutPercent))
            return new CheckResult(CheckStatus.Bad, $"{worn.First(disk => disk.WearPercent >= NearlyWornOutPercent).Name} has used up {worn.Max(disk => disk.WearPercent)}% of its life. Back it up and plan to replace it.");

        if (hot.Any(disk => disk.TemperatureCelsius >= HotDriveCelsius))
            return new CheckResult(CheckStatus.Bad, $"{hot.First(disk => disk.TemperatureCelsius >= HotDriveCelsius).Name} is running at {hot.Max(disk => disk.TemperatureCelsius)} °C, which is hot enough to shorten its life.");

        var problems = new List<string>();
        if (worn.Count > 0) problems.Add($"{CheckText.Examples(worn.Select(disk => disk.Name))} has used {worn.Max(disk => disk.WearPercent)}% of its life");
        if (hot.Count > 0) problems.Add($"{CheckText.Examples(hot.Select(disk => disk.Name))} is warm ({hot.Max(disk => disk.TemperatureCelsius)} °C)");
        if (erroring.Count > 0) problems.Add($"{CheckText.Examples(erroring.Select(disk => disk.Name))} has had read or write errors it couldn't fix");

        return problems.Count > 0
            ? new CheckResult(CheckStatus.Warn, string.Join("; ", problems) + ".")
            : new CheckResult(CheckStatus.Pass, $"Your drives report normal wear, temperature and error counts ({withData.Count} {CheckText.Plural(withData.Count, "drive", "drives")} read).");
    }

    /// <summary>
    /// Judges every drive and reports the worst. A big drive with a small percentage free still has plenty of room, so a drive
    /// only counts as getting full when it is low in percent and below <see cref="RoomyGigabytes"/>.
    /// </summary>
    public static CheckResult JudgeFreeSpace(IReadOnlyList<DriveSpace> drives)
    {
        if (drives.Count == 0)
            return new CheckResult(CheckStatus.Warn, "No fixed drives were found to check.");

        return drives
            .Select(drive => (Drive: drive, Result: JudgeDrive(drive)))
            .OrderByDescending(entry => CheckStatusSeverity.Of(entry.Result.Status))
            .ThenBy(entry => entry.Drive.FreeGigabytes)
            .First().Result;
    }

    /// <summary>A big drive that is mostly full still has room to work in, so it isn't running low.</summary>
    private static bool IsRunningLow(DriveSpace drive) => JudgeDrive(drive).Status != CheckStatus.Pass;

    private static CheckResult JudgeDrive(DriveSpace drive)
    {
        var percentFree = 100.0 * drive.FreeGigabytes / drive.TotalGigabytes;
        var room = $"only {drive.FreeGigabytes:0.#} GB free";

        if (drive.FreeGigabytes < CriticalGigabytes || (percentFree <= CriticalPercentFree && drive.FreeGigabytes < RoomyGigabytes))
            return new CheckResult(CheckStatus.Bad, $"{drive.Name} is nearly full - {room}.");
        if (percentFree <= WarnPercentFree && drive.FreeGigabytes < RoomyGigabytes)
            return new CheckResult(CheckStatus.Warn, $"{drive.Name} is getting full - {room}.");
        return new CheckResult(CheckStatus.Pass, "Plenty of free space available.");
    }

    private static int? ReadInt(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : null;

    private static long? ReadLong(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt64() : null;
}
