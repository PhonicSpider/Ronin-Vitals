using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>How busy one physical disk was over the sample.</summary>
public sealed record DiskActivity(string Name, double ActivePercent);

/// <summary>One program's share of the processor, as a percentage of the whole PC.</summary>
public sealed record ProcessCpuUse(string Name, double CpuPercent);

/// <summary>One program's memory in use, in bytes.</summary>
public sealed record ProcessMemoryUse(string Name, long WorkingSetBytes);

public static class PerformanceRules
{
    /// <summary>How many programs a "busiest" list shows; the rest add little.</summary>
    public const int TableRowLimit = 8;

    /// <summary>A program using more than this share of the whole PC is named as the thing keeping it busy.</summary>
    public const double SignificantCpuPercent = 40;

    private static readonly Dictionary<string, string> KnownPrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MsMpEng"] = "Microsoft Defender scanning for threats",
        ["MpDefenderCoreService"] = "Microsoft Defender",
        ["NisSrv"] = "Microsoft Defender network protection",
        ["TiWorker"] = "Windows installing updates",
        ["TrustedInstaller"] = "Windows installing updates",
        ["MoUsoCoreWorker"] = "Windows Update checking for updates",
        ["usocoreworker"] = "Windows Update checking for updates",
        ["SearchIndexer"] = "Windows indexing your files for search",
        ["SearchHost"] = "Windows search",
        ["CompatTelRunner"] = "Windows compatibility and diagnostics scan",
        ["OneDrive"] = "OneDrive syncing files",
        ["dwm"] = "Windows drawing the desktop",
        ["explorer"] = "Windows desktop and File Explorer",
        ["svchost"] = "Windows background services",
        ["audiodg"] = "Windows audio",
        ["WmiPrvSE"] = "Windows system information service",
        ["vmmem"] = "A virtual machine or Windows Subsystem for Linux",
        ["vmmemWSL"] = "Windows Subsystem for Linux",
        ["chrome"] = "Google Chrome",
        ["msedge"] = "Microsoft Edge",
        ["msedgewebview2"] = "A program's built-in web page (Edge WebView)",
        ["firefox"] = "Firefox",
        ["ms-teams"] = "Microsoft Teams",
        ["Teams"] = "Microsoft Teams",
    };

    private const double BusyCpuPercent = 25;
    private const double IdleCpuPercent = 1;
    private const double BytesPerGigabyte = 1_073_741_824.0;
    private const double BytesPerMegabyte = 1_048_576.0;

    /// <summary>
    /// Windows reports the memory it can use, which is a little under what is fitted (an 8 GB PC reads about 7.4 GB).
    /// Below this, 8 GB or less is installed.
    /// </summary>
    public const double SmallMemoryUsableGigabytes = 7.0;

    public const int RestartSuggestedDays = 7;
    public const int RestartOverdueDays = 21;

    /// <summary>How much of the memory is in use, and whether there is enough of it in the first place.</summary>
    public static CheckResult JudgeMemory(uint percentUsed, double usableGigabytes)
    {
        var isSmall = usableGigabytes < SmallMemoryUsableGigabytes;
        var installed = $"about {Math.Round(usableGigabytes):0} GB";
        var tight = $"only {installed} of memory is installed, which is tight for current Windows and browsers";

        if (percentUsed < 80)
            return isSmall
                ? new CheckResult(CheckStatus.Warn, $"RAM usage is normal ({percentUsed}%), but {tight}. Adding memory is the most effective upgrade.")
                : new CheckResult(CheckStatus.Pass, $"RAM usage is normal ({percentUsed}%).");

        var note = isSmall ? $" With {tight}, adding memory would help most." : string.Empty;
        return percentUsed < 92
            ? new CheckResult(CheckStatus.Warn, $"RAM usage is high ({percentUsed}%) - several programs are competing for memory.{note}")
            : new CheckResult(CheckStatus.Bad, $"RAM usage is critically high ({percentUsed}%).{note}");
    }

    /// <summary>The busiest drive decides, since one drive pinned at full tilt makes the whole PC feel stuck.</summary>
    public static CheckResult JudgeDiskActivity(IReadOnlyList<DiskActivity> disks)
    {
        if (disks.Count == 0) return new CheckResult(CheckStatus.NotChecked, "Couldn't read disk activity on this system.");

        var busiest = disks.MaxBy(disk => disk.ActivePercent)!;
        var where = disks.Count > 1 ? $" on disk {busiest.Name}" : string.Empty;
        return busiest.ActivePercent switch
        {
            < 80 => new CheckResult(CheckStatus.Pass, "Disk activity is normal."),
            < 95 => new CheckResult(CheckStatus.Warn, $"Disk activity is elevated ({busiest.ActivePercent:0}%{where})."),
            _ => new CheckResult(CheckStatus.Bad, $"Disk activity is very high ({busiest.ActivePercent:0}%{where}) - something is hammering the disk."),
        };
    }

    /// <summary>Running Windows from a hard drive is the biggest single reason an older PC feels slow.</summary>
    public static CheckResult JudgeSystemDrive(string systemDriveLetter, IReadOnlyList<DriveInventoryEntry> inventory)
    {
        var disk = inventory.FirstOrDefault(entry => entry.DriveLetters.Contains(systemDriveLetter, StringComparer.OrdinalIgnoreCase));
        if (disk is null) return new CheckResult(CheckStatus.NotChecked, "Couldn't work out what kind of drive Windows is installed on.");

        return disk.MediaType switch
        {
            DriveMediaType.Hdd => new CheckResult(CheckStatus.Warn, $"Windows is installed on a hard drive ({disk.FriendlyName}). Windows and programs start much faster from a solid-state drive."),
            DriveMediaType.Ssd => new CheckResult(CheckStatus.Pass, $"Windows is installed on a solid-state drive ({disk.FriendlyName})."),
            _ => new CheckResult(CheckStatus.NotChecked, $"Windows is installed on {disk.FriendlyName}. Windows doesn't say whether it is a hard drive or a solid-state drive."),
        };
    }

    /// <summary>A plain-words reason a well-known program is busy, or nothing when it isn't one Vitals knows.</summary>
    public static string DescribeProgram(string processName) => KnownPrograms.GetValueOrDefault(processName, string.Empty);

    /// <summary>Names the one program, with all its copies added together, that is using a large share of the processor.</summary>
    public static CheckResult JudgeTopCpuConsumer(IReadOnlyList<ProcessCpuUse> usage)
    {
        var busiest = usage
            .GroupBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ProcessCpuUse(group.Key, group.Sum(entry => entry.CpuPercent)))
            .OrderByDescending(program => program.CpuPercent)
            .FirstOrDefault();

        if (busiest is null || busiest.CpuPercent <= SignificantCpuPercent)
            return new CheckResult(CheckStatus.Pass, "Nothing unusual running in the background.");

        var reason = DescribeProgram(busiest.Name);
        return new CheckResult(CheckStatus.Warn, $"\"{busiest.Name}\" is using significant CPU ({busiest.CpuPercent:0}%)" + (reason.Length > 0 ? $": {reason}." : "."));
    }

    /// <summary>The programs using the most processor, with all copies of one program added together (a browser runs many).</summary>
    public static IReadOnlyList<ReportTable> BuildBusiestProgramsTables(IReadOnlyList<ProcessCpuUse> usage)
    {
        var rows = usage
            .GroupBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Name: group.Key, Percent: group.Sum(entry => entry.CpuPercent), Copies: group.Count()))
            .OrderByDescending(program => program.Percent)
            .Take(TableRowLimit)
            .Select(program => new ReportRow(
                [program.Name, DescribeProgram(program.Name), $"{program.Percent:0.#}%", program.Copies.ToString()],
                program.Percent >= BusyCpuPercent ? ReportRowEmphasis.Notable : program.Percent < IdleCpuPercent ? ReportRowEmphasis.Muted : ReportRowEmphasis.Normal))
            .ToList();

        return rows.Count == 0
            ? []
            : [new ReportTable("Programs using the most processor", ["Program", "What it is", "Processor use", "Copies running"], rows,
                Note: "A snapshot over one second, as a share of the whole PC. A program with several copies running, such as a browser, is added together.")];
    }

    /// <summary>The programs holding the most memory, with all copies of one program added together.</summary>
    public static IReadOnlyList<ReportTable> BuildMemoryTables(IReadOnlyList<ProcessMemoryUse> usage)
    {
        var rows = usage
            .GroupBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Name: group.Key, Bytes: group.Sum(entry => entry.WorkingSetBytes), Copies: group.Count()))
            .OrderByDescending(program => program.Bytes)
            .Take(TableRowLimit)
            .Select(program => new ReportRow([program.Name, DescribeProgram(program.Name), DescribeSize(program.Bytes), program.Copies.ToString()]))
            .ToList();

        return rows.Count == 0
            ? []
            : [new ReportTable("Programs using the most memory", ["Program", "What it is", "Memory in use", "Copies running"], rows,
                Note: "Memory a program is holding right now. Closing a program you aren't using gives it back.")];
    }

    private static string DescribeSize(long bytes) =>
        bytes >= BytesPerGigabyte ? $"{bytes / BytesPerGigabyte:0.0} GB" : $"{bytes / BytesPerMegabyte:0} MB";

    /// <summary>Each physical drive, what kind it is, its letters, and which one Windows is installed on.</summary>
    public static IReadOnlyList<ReportTable> BuildPhysicalDrivesTables(string systemDriveLetter, IReadOnlyList<DriveInventoryEntry> inventory)
    {
        if (inventory.Count == 0) return [];

        var rows = inventory
            .Select(disk =>
            {
                var holdsWindows = disk.DriveLetters.Contains(systemDriveLetter, StringComparer.OrdinalIgnoreCase);
                var emphasis = holdsWindows && disk.MediaType == DriveMediaType.Hdd ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal;
                return new ReportRow(
                    [disk.FriendlyName, DescribeMedia(disk.MediaType), disk.DriveLetters.Count == 0 ? "None" : string.Join(", ", disk.DriveLetters), holdsWindows ? "Yes" : "No"],
                    emphasis);
            })
            .OrderByDescending(row => row.Cells[3] == "Yes")
            .ThenBy(row => row.Cells[0], StringComparer.OrdinalIgnoreCase)
            .ToList();

        return [new ReportTable("Drives in this PC", ["Drive", "Type", "Drive letters", "Holds Windows"], rows)];
    }

    private static string DescribeMedia(DriveMediaType type) => type switch
    {
        DriveMediaType.Ssd => "Solid-state (SSD)",
        DriveMediaType.Hdd => "Hard drive (HDD)",
        _ => "Not reported",
    };

    /// <summary>Windows' "Fast startup" keeps the session alive through a normal shutdown, so uptime can be long even if the PC is switched off nightly.</summary>
    public static CheckResult JudgeTimeSinceRestart(TimeSpan uptime)
    {
        var days = (int)uptime.TotalDays;
        var text = $"Your PC hasn't had a full restart in {days} {CheckText.Plural(days, "day", "days")}.";

        if (days >= RestartOverdueDays) return new CheckResult(CheckStatus.Bad, $"{text} A restart is overdue and often makes a slow PC fast again.");
        if (days >= RestartSuggestedDays) return new CheckResult(CheckStatus.Warn, $"{text} A restart would clear memory that programs haven't given back.");
        return new CheckResult(CheckStatus.Pass, days == 0 ? "The PC was restarted today." : $"The PC was restarted {days} {CheckText.Plural(days, "day", "days")} ago.");
    }
}
