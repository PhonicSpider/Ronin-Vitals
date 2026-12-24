using System.Globalization;
using System.ServiceProcess;
using RoninVitals.Models;
using static RoninVitals.Services.WebAccessRules;

namespace RoninVitals.Services;

public sealed record UpdateFailure(string ErrorCode, string UpdateTitle, DateTime? Time = null);

public sealed record ServiceState(string Name, ServiceControllerStatus Status, ServiceStartMode StartMode);

/// <summary>A service's everyday name and what it does for updates.</summary>
internal sealed record ServiceDescription(string FriendlyName, string Purpose);

/// <summary>One server Windows Update downloads from, with what it is for. Tried the way a browser would reach a site.</summary>
internal sealed record UpdateServer(string Name, string Purpose, string Url);

/// <summary>Windows Update judgments kept apart from the code that reads the machine, so they can be tested directly.</summary>
public static class UpdateRules
{
    public const double SystemDriveWarnGigabytes = 20;
    public const double SystemDriveBadGigabytes = 10;

    private static readonly Dictionary<string, string> KnownErrors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["0x80070002"] = "a file Windows needed was missing, often a damaged update download",
        ["0x80070003"] = "a folder Windows needed was missing, often a damaged update download",
        ["0x80070005"] = "access was denied, often by security software",
        ["0x80070057"] = "the update data was damaged or invalid",
        ["0x8007000D"] = "the update data was damaged",
        ["0x80070643"] = "the installer hit a fatal error",
        ["0x800705B4"] = "the update timed out",
        ["0x80073712"] = "a Windows component file is missing or damaged",
        ["0x800F081F"] = "the source files for the update could not be found",
        ["0x800F0922"] = "there isn't enough room on the system partition, or a VPN or security program interfered",
        ["0x8024001E"] = "the update service was stopped while working",
        ["0x80240034"] = "the update failed to download",
        ["0x8024401C"] = "the update servers could not be reached (network, proxy or DNS)",
        ["0x8024402C"] = "the update servers could not be reached (network, proxy or DNS)",
        ["0x80244022"] = "the update servers were too busy or unreachable",
    };

    /// <summary>Plain-language meaning of a Windows Update error code, or null when the code isn't a known one.</summary>
    public static string? DescribeErrorCode(string errorCode) =>
        KnownErrors.GetValueOrDefault(errorCode);

    /// <summary>Formats the number the event log stores (for example 2147942402) as the 0x80070002 form people search for.</summary>
    public static string ToHexCode(string rawValue) =>
        uint.TryParse(rawValue, out var number) ? $"0x{number:X8}" : rawValue;

    public static CheckResult SummarizeFailures(IReadOnlyList<UpdateFailure> failures)
    {
        if (failures.Count == 0)
            return new CheckResult(CheckStatus.Pass, "Windows hasn't logged any failed updates in the last 30 days.");

        var latest = failures[0];
        var meaning = DescribeErrorCode(latest.ErrorCode);
        var because = meaning is null ? $"with error {latest.ErrorCode}" : $"because {meaning} (error {latest.ErrorCode})";
        var text = $"{failures.Count} update {CheckText.Plural(failures.Count, "failure", "failures")} in the last 30 days. The latest, \"{Shorten(latest.UpdateTitle)}\", failed {because}.";
        return new CheckResult(failures.Count >= 3 ? CheckStatus.Bad : CheckStatus.Warn, text);
    }

    public static CheckResult JudgeServices(IReadOnlyList<ServiceState> services)
    {
        var disabled = services.Where(service => service.StartMode == ServiceStartMode.Disabled).Select(service => service.Name).ToList();
        if (disabled.Count > 0)
            return new CheckResult(CheckStatus.Bad, $"Windows Update can't work: {CheckText.Examples(disabled)} {CheckText.Plural(disabled.Count, "is", "are")} switched off.");

        // Update services are usually "Stopped" and start themselves on demand, so a stopped one is normal.
        return new CheckResult(CheckStatus.Pass, "The services Windows Update relies on are allowed to run.");
    }

    private const double LargeLeftoverGigabytes = 3;

    // Size alone doesn't show that anything is stuck, so this never goes past a warning.
    public static CheckResult JudgeLeftoverFiles(double gigabytes) =>
        gigabytes < LargeLeftoverGigabytes
            ? new CheckResult(CheckStatus.Pass, "No significant leftover update files found.")
            : new CheckResult(CheckStatus.Warn, $"Windows is holding {gigabytes:0.#} GB of downloaded update files. That alone doesn't mean anything is stuck, but if updates keep failing, clearing them is worth trying.");

    public static CheckResult JudgeSystemDriveSpace(string driveName, double freeGigabytes)
    {
        var text = $"{driveName} has {freeGigabytes:0.#} GB free; big Windows updates need about {SystemDriveBadGigabytes:0}-{SystemDriveWarnGigabytes:0} GB of room.";
        if (freeGigabytes < SystemDriveBadGigabytes) return new CheckResult(CheckStatus.Bad, $"Not enough room to update: {text}");
        if (freeGigabytes < SystemDriveWarnGigabytes) return new CheckResult(CheckStatus.Warn, $"Tight on room: {text}");
        return new CheckResult(CheckStatus.Pass, $"Plenty of room for updates: {text}");
    }

    public static CheckResult SummarizePendingUpdates(IReadOnlyList<string> titles)
    {
        if (titles.Count == 0)
            return new CheckResult(CheckStatus.Pass, "Windows is up to date: no updates are waiting.");

        var text = $"{titles.Count} Windows {CheckText.Plural(titles.Count, "update is", "updates are")} waiting to install: {CheckText.Examples(titles.Select(Shorten), 2)}.";
        return new CheckResult(CheckStatus.Warn, text);
    }

    /// <param name="routineFileReplacements">Installers often leave a few files to swap at the next restart; that alone isn't worth a warning.</param>
    public static CheckResult SummarizePendingRestart(IReadOnlyList<string> reasons, bool routineFileReplacements = false)
    {
        if (reasons.Count > 0)
            return new CheckResult(CheckStatus.Warn, $"Windows is waiting for a restart to finish {CheckText.Examples(reasons, 3)}. Restarting often clears update and startup problems.");

        return routineFileReplacements
            ? new CheckResult(CheckStatus.Pass, "No update is waiting for a restart. A few routine file replacements will happen at the next one.")
            : new CheckResult(CheckStatus.Pass, "Nothing is waiting for a restart.");
    }

    /// <summary>What each service does, so a stopped or switched-off one is understood rather than just named.</summary>
    private static readonly Dictionary<string, ServiceDescription> ServiceDescriptions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["wuauserv"] = new("Windows Update", "Finds, downloads and installs updates."),
        ["bits"] = new("Background Intelligent Transfer", "Downloads update files quietly in the background."),
        ["cryptsvc"] = new("Cryptographic Services", "Checks that update files are genuine."),
        ["TrustedInstaller"] = new("Windows Modules Installer", "Installs and repairs Windows components."),
    };

    public static IReadOnlyList<ReportTable> BuildServiceTables(IReadOnlyList<ServiceState> services)
    {
        if (services.Count == 0) return [];

        var rows = services
            .Select(service =>
            {
                var description = ServiceDescriptions.GetValueOrDefault(service.Name) ?? new ServiceDescription(service.Name, string.Empty);
                return new ReportRow([description.FriendlyName, description.Purpose, DescribeStatus(service.Status), service.StartMode.ToString()],
                    service.StartMode == ServiceStartMode.Disabled ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal);
            })
            .ToList();
        return [new ReportTable("Services Windows Update relies on", ["Service", "What it does", "Right now", "Starts"], rows,
            Note: "These are normally stopped and start themselves when needed, so Stopped is fine. Disabled stops updates from working.")];
    }

    /// <summary>Groups repeats of the same failure so a stuck update shows once with a count, newest first.</summary>
    public static IReadOnlyList<ReportTable> BuildFailureTables(IReadOnlyList<UpdateFailure> failures)
    {
        if (failures.Count == 0) return [];

        var rows = failures
            .GroupBy(failure => (failure.UpdateTitle, failure.ErrorCode))
            .Select(group => new
            {
                group.Key.UpdateTitle,
                group.Key.ErrorCode,
                Count = group.Count(),
                Latest = group.Where(failure => failure.Time.HasValue).Select(failure => failure.Time!.Value).DefaultIfEmpty().Max(),
            })
            .OrderByDescending(entry => entry.Count)
            .ThenByDescending(entry => entry.Latest)
            .Take(TableRowLimit)
            .Select(entry => new ReportRow(
                [
                    Shorten(entry.UpdateTitle),
                    entry.ErrorCode,
                    DescribeErrorCode(entry.ErrorCode) is { } meaning ? Capitalize(meaning) : "Not a code Vitals can explain",
                    entry.Count.ToString(CultureInfo.InvariantCulture),
                    entry.Latest == default ? "Not recorded" : entry.Latest.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture),
                ],
                entry.Count >= 2 ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal))
            .ToList();
        return [new ReportTable("Updates that failed in the last 30 days", ["Update", "Error code", "What it means", "Times", "Last failed"], rows,
            Note: "An update that fails again and again is stuck. Searching the error code with the update's name finds the fix for that one.")];
    }

    /// <summary>Each waiting update with its kind, so a security fix is told apart from a driver or a definition file.</summary>
    public static IReadOnlyList<ReportTable> BuildPendingTables(IReadOnlyList<string> titles)
    {
        if (titles.Count == 0) return [];

        var rows = titles
            .Select(title => new ReportRow([Shorten(title), ClassifyUpdate(title)], ClassifyUpdate(title) == "Security update" ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal))
            .ToList();
        return [new ReportTable("Updates waiting to install", ["Update", "Kind"], rows,
            Note: "Security updates are worth installing first. Drivers can wait until you're ready to restart.")];
    }

    /// <summary>Names the kind of update from its title, which is how Windows Update words them.</summary>
    public static string ClassifyUpdate(string title)
    {
        if (title.Contains("Security", StringComparison.OrdinalIgnoreCase) || title.Contains("Cumulative Update", StringComparison.OrdinalIgnoreCase)) return "Security update";
        if (title.Contains("Feature update", StringComparison.OrdinalIgnoreCase) || title.Contains("Windows 11, version", StringComparison.OrdinalIgnoreCase) || title.Contains("Windows 10, version", StringComparison.OrdinalIgnoreCase)) return "Feature update";
        if (title.Contains("Definition", StringComparison.OrdinalIgnoreCase) || title.Contains("Antimalware", StringComparison.OrdinalIgnoreCase)) return "Virus definitions";
        if (title.Contains("Driver", StringComparison.OrdinalIgnoreCase)) return "Driver";
        if (title.Contains(".NET", StringComparison.OrdinalIgnoreCase)) return ".NET update";
        return "Other update";
    }

    /// <summary>Each reason a restart is wanted, with what it means.</summary>
    public static IReadOnlyList<ReportTable> BuildRestartTables(IReadOnlyList<string> reasons, bool routineFileReplacements)
    {
        var rows = reasons.Select(reason => new ReportRow([reason, "Windows needs a restart to finish this"], ReportRowEmphasis.Notable)).ToList();
        if (routineFileReplacements)
            rows.Add(new ReportRow(["File replacements", "A few files swap in at the next restart. Routine, and not worth a restart on their own"], ReportRowEmphasis.Muted));

        return rows.Count == 0 ? [] : [new ReportTable("Why Windows wants a restart", ["Reason", "What it means"], rows)];
    }

    /// <summary>The Windows drive with its free space against what an update needs.</summary>
    public static IReadOnlyList<ReportTable> BuildSpaceTables(string driveName, double freeGigabytes, double totalGigabytes)
    {
        var usedGigabytes = Math.Max(0, totalGigabytes - freeGigabytes);
        var status = freeGigabytes < SystemDriveBadGigabytes ? "Not enough" : freeGigabytes < SystemDriveWarnGigabytes ? "Tight" : "Plenty";
        var rows = new List<ReportRow>
        {
            new([driveName, $"{totalGigabytes:0.#} GB", $"{usedGigabytes:0.#} GB", $"{freeGigabytes:0.#} GB", status],
                freeGigabytes < SystemDriveWarnGigabytes ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal),
        };
        return [new ReportTable("Room on the Windows drive", ["Drive", "Size", "Used", "Free", "For updates"], rows,
            Note: $"A big Windows update needs {SystemDriveBadGigabytes:0} to {SystemDriveWarnGigabytes:0} GB free while it installs.")];
    }

    /// <summary>Judges whether Microsoft's update servers answer. If none do, the cause is on this side, such as the connection, a proxy, a firewall or DNS.</summary>
    internal static CheckResult JudgeServers(IReadOnlyList<SiteResult> results)
    {
        if (results.Count == 0)
            return new CheckResult(CheckStatus.NotChecked, "Couldn't test whether Microsoft's update servers answer.");

        var troubled = results.Where(result => result.Troubled).ToList();
        if (troubled.Count == 0)
            return new CheckResult(CheckStatus.Pass, "Microsoft's update servers answer.");

        if (troubled.Count == results.Count)
            return new CheckResult(CheckStatus.Bad,
                $"None of Microsoft's update servers answered ({troubled[0].Detail}). Updates can't download until this PC can reach them. A proxy, a firewall, a VPN or a DNS problem is the usual cause.");

        return new CheckResult(CheckStatus.Warn,
            $"{CheckText.Examples(troubled.Select(result => result.Name))} didn't answer ({troubled[0].Detail}) while the others did. Updates may stall until it does, and a firewall or security program may be blocking it.");
    }

    internal static IReadOnlyList<ReportTable> BuildServerTables(IReadOnlyList<UpdateServer> servers, IReadOnlyList<SiteResult> results)
    {
        if (results.Count == 0) return [];

        var rows = results
            .Select(result => new ReportRow(
                [
                    result.Name,
                    servers.FirstOrDefault(server => server.Name == result.Name)?.Purpose ?? string.Empty,
                    DescribeOutcome(result.Outcome),
                    result.Outcome == SiteOutcome.Loaded ? $"{result.Milliseconds} ms" : result.Detail,
                ],
                result.Troubled ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal))
            .ToList();
        return [new ReportTable("Microsoft's update servers", ["Server", "What it is for", "Result", "Time or reason"], rows)];
    }

    private static string DescribeStatus(ServiceControllerStatus status) => status == ServiceControllerStatus.Running ? "Running" : status.ToString();

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private const int TableRowLimit = 15;

    private static string Shorten(string title) => title.Length > 70 ? title[..67] + "..." : title;
}
