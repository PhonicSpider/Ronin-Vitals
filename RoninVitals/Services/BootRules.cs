using System.Globalization;
using System.Text.RegularExpressions;
using RoninVitals.Models;

namespace RoninVitals.Services;

public enum DirtyState { Clean, Dirty, Unknown }

/// <summary>How long one start-up took to reach the desktop, as Windows timed it.</summary>
public sealed record BootTimeReading(DateTime Time, double Seconds);

/// <summary>A program, driver or service Windows named as having held up a start-up, and by how long.</summary>
public sealed record StartupSlowdown(string Kind, string Name, double SecondsAdded);

/// <summary>Start-up, shutdown and disk-flag judgments, kept apart from the code that reads the machine.</summary>
public static partial class BootRules
{
    public const double SlowBootSeconds = 60;
    public const double VerySlowBootSeconds = 120;
    public const int ShutdownWindowDays = 30;

    /// <summary>Windows can stop timing start-ups while still starting fine, so readings older than this don't describe how it starts now.</summary>
    public const int StaleReadingDays = 45;
    public const int RepeatedShutdownCount = 3;
    private const int TableRowLimit = 15;
    private const double NotableSlowdownSeconds = 5;

    /// <summary>Judges the timed start-ups, but only the current ones: an old reading is history, not how this PC starts today.</summary>
    public static CheckResult JudgeBootReadings(IReadOnlyList<BootTimeReading> readings, DateTime now)
    {
        if (readings.Count == 0) return JudgeBootTimes([]);

        var newest = readings.Max(reading => reading.Time);
        if ((now - newest).TotalDays <= StaleReadingDays)
            return JudgeBootTimes(readings.Select(reading => reading.Seconds).ToList());

        var lastTimed = readings.OrderByDescending(reading => reading.Time).First();
        return new CheckResult(CheckStatus.Pass,
            $"Windows hasn't timed a start-up since {newest.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}, so there's no current number to judge. The last one it timed took {lastTimed.Seconds:0} seconds. " +
            "Programs that launch at start-up are the usual cause of a slow start.");
    }

    public static CheckResult JudgeBootTimes(IReadOnlyList<double> bootSeconds)
    {
        if (bootSeconds.Count == 0)
            return new CheckResult(CheckStatus.NotChecked, "Windows isn't recording start-up times on this PC, so there's no number to judge. Programs that launch at start-up are the usual cause of a slow start.");

        var average = bootSeconds.Average();
        var text = $"Windows took {average:0} seconds to start on average over your last {bootSeconds.Count} {CheckText.Plural(bootSeconds.Count, "start-up", "start-ups")}.";
        if (average >= VerySlowBootSeconds) return new CheckResult(CheckStatus.Bad, $"{text} That's very slow.");
        if (average >= SlowBootSeconds) return new CheckResult(CheckStatus.Warn, $"{text} That's slower than it should be.");
        return new CheckResult(CheckStatus.Pass, $"{text} That's a healthy time.");
    }

    public static CheckResult JudgeShutdowns(int unexpectedShutdowns, IReadOnlyList<string> blueScreenCodes)
    {
        if (blueScreenCodes.Count > 0)
        {
            var codes = CheckText.Examples(blueScreenCodes.Select(LabelStopCode), 2);
            var meaning = blueScreenCodes.Select(StopCodeRules.Describe).FirstOrDefault(info => info is not null)?.Meaning;
            var cause = meaning is null ? string.Empty : $" {meaning}";
            return new CheckResult(CheckStatus.Bad, $"Windows crashed with a blue screen {blueScreenCodes.Count} {CheckText.Plural(blueScreenCodes.Count, "time", "times")} in the last {ShutdownWindowDays} days (stop code {codes}).{cause}");
        }

        if (unexpectedShutdowns == 0)
            return new CheckResult(CheckStatus.Pass, $"Windows has shut down cleanly every time in the last {ShutdownWindowDays} days.");

        var text = $"The PC shut down unexpectedly {unexpectedShutdowns} {CheckText.Plural(unexpectedShutdowns, "time", "times")} in the last {ShutdownWindowDays} days (a power loss, a hard reset, or a freeze).";
        return new CheckResult(unexpectedShutdowns >= RepeatedShutdownCount ? CheckStatus.Bad : CheckStatus.Warn, text);
    }

    /// <summary>"0x0000009f (DRIVER_POWER_STATE_FAILURE)" for a code Vitals knows, otherwise just the code.</summary>
    private static string LabelStopCode(string stopCode) =>
        StopCodeRules.Describe(stopCode) is { } info ? $"{stopCode} ({info.Name})" : stopCode;

    /// <summary>The unexpected shutdowns that were not blue screens, one row per time. Blue screens have their own table.</summary>
    public static IReadOnlyList<ReportTable> BuildShutdownTables(IReadOnlyList<DateTime> unexpectedShutdowns)
    {
        if (unexpectedShutdowns.Count == 0) return [];

        var rows = unexpectedShutdowns
            .OrderByDescending(time => time)
            .Select(time => new ReportRow([time.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture), "The PC lost power, was reset, or froze and was switched off"], ReportRowEmphasis.Notable))
            .ToList();

        return [new ReportTable($"Unexpected shutdowns in the last {ShutdownWindowDays} days", ["When", "What Windows recorded"], rows,
            Note: "Windows notes this when it starts and finds the last session didn't end cleanly. It can't say why: a power cut, a hard reset, a freeze and overheating all look the same.")];
    }

    /// <summary>One row per start-up Windows timed, newest first, with how it judged each.</summary>
    public static IReadOnlyList<ReportTable> BuildBootTimeTables(IReadOnlyList<BootTimeReading> readings)
    {
        if (readings.Count == 0) return [];

        var rows = readings
            .OrderByDescending(reading => reading.Time)
            .Select(reading => new ReportRow(
                [reading.Time.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture), $"{reading.Seconds:0} seconds", DescribeBootTime(reading.Seconds)],
                reading.Seconds >= SlowBootSeconds ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal))
            .ToList();

        return [new ReportTable("Recent start-ups", ["Started", "Time to reach the desktop", "Verdict"], rows,
            Note: $"Windows times each start-up. Under {SlowBootSeconds:0} seconds is healthy.")];
    }

    private static string DescribeBootTime(double seconds) =>
        seconds >= VerySlowBootSeconds ? "Very slow" : seconds >= SlowBootSeconds ? "Slow" : "Healthy";

    /// <summary>The programs, drivers and services Windows says held its start-up back, most delay first.</summary>
    public static IReadOnlyList<ReportTable> BuildSlowdownTables(IReadOnlyList<StartupSlowdown> slowdowns)
    {
        if (slowdowns.Count == 0) return [];

        var rows = slowdowns
            .GroupBy(slowdown => (slowdown.Kind, slowdown.Name))
            .Select(group => (group.Key.Kind, group.Key.Name, Average: group.Average(slowdown => slowdown.SecondsAdded), Times: group.Count()))
            .OrderByDescending(entry => entry.Average)
            .Take(TableRowLimit)
            .Select(entry => new ReportRow(
                [entry.Name, entry.Kind, $"{entry.Average:0.#} seconds", entry.Times.ToString(CultureInfo.InvariantCulture)],
                entry.Average >= NotableSlowdownSeconds ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal))
            .ToList();

        return [new ReportTable("What held start-up back", ["Name", "Kind", "Average delay added", "Start-ups it was named in"], rows,
            Note: "Windows names what it found slowed a start-up, over the last 30 days. A program here can be switched off in Task Manager's Startup apps tab.")];
    }

    /// <summary>Which kind of start-up delay a Diagnostics-Performance event (101, 102 or 103) records.</summary>
    public static string? ClassifySlowdown(int eventId) => eventId switch
    {
        101 => "Program",
        102 => "Driver",
        103 => "Service",
        _ => null,
    };

    /// <summary>Reads one Diagnostics-Performance slowdown event. Windows records times in milliseconds.</summary>
    public static StartupSlowdown? ToSlowdown(int eventId, IReadOnlyDictionary<string, string> eventData)
    {
        var kind = ClassifySlowdown(eventId);
        if (kind is null) return null;

        var name = eventData.GetValueOrDefault("FriendlyName") is { Length: > 0 } friendly ? friendly : eventData.GetValueOrDefault("Name");
        if (string.IsNullOrWhiteSpace(name)) return null;

        var milliseconds = double.TryParse(eventData.GetValueOrDefault("DegradationTime"), NumberStyles.Float, CultureInfo.InvariantCulture, out var degradation) ? degradation : 0;
        return new StartupSlowdown(kind, name.Trim(), milliseconds / 1000.0);
    }

    /// <summary>The stop code Windows records for a blue screen, such as 0x0000009f, from the event's description.</summary>
    public static string? ExtractStopCode(string eventText)
    {
        var match = StopCodePattern().Match(eventText);
        return match.Success ? match.Value.ToLowerInvariant() : null;
    }

    /// <summary>Whether Windows' recovery environment (what offers Startup Repair when boot fails) is enabled, read from ReAgent.xml.</summary>
    public static CheckResult JudgeRecoveryEnvironment(string reagentXml)
    {
        var match = RecoveryStatePattern().Match(reagentXml);
        if (!match.Success)
            return new CheckResult(CheckStatus.NotChecked, "Couldn't tell whether Windows' recovery tools are set up.");

        return match.Groups[1].Value == "1"
            ? new CheckResult(CheckStatus.Pass, "Windows' recovery tools (Startup Repair) are set up and ready if boot ever fails.")
            : new CheckResult(CheckStatus.Warn, "Windows' recovery tools are turned off, so Windows can't offer Startup Repair if it fails to start.");
    }

    public static DirtyState InterpretDirtyQuery(string fsutilOutput)
    {
        if (fsutilOutput.Contains("NOT Dirty", StringComparison.OrdinalIgnoreCase)) return DirtyState.Clean;
        if (fsutilOutput.Contains("is Dirty", StringComparison.OrdinalIgnoreCase)) return DirtyState.Dirty;
        return DirtyState.Unknown;
    }

    public static CheckResult JudgeDirtyDrives(IReadOnlyList<(string Drive, DirtyState State)> drives)
    {
        var dirty = drives.Where(drive => drive.State == DirtyState.Dirty).Select(drive => drive.Drive).ToList();
        if (dirty.Count > 0)
            return new CheckResult(CheckStatus.Bad, $"Windows has flagged {CheckText.Examples(dirty)} as needing a disk check, which means it wasn't shut down cleanly or the drive has errors.");

        if (drives.Count == 0 || drives.All(drive => drive.State == DirtyState.Unknown))
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the disk-check flag on your drives.");

        return new CheckResult(CheckStatus.Pass, "No drive is flagged as needing a disk check.");
    }

    /// <summary>Each drive and whether Windows has flagged it for a disk check.</summary>
    public static IReadOnlyList<ReportTable> BuildDirtyTables(IReadOnlyList<(string Drive, DirtyState State)> drives)
    {
        if (drives.Count == 0) return [];

        var rows = drives.Select(drive => new ReportRow(
            [drive.Drive, drive.State switch { DirtyState.Dirty => "Flagged: needs a disk check", DirtyState.Clean => "Clean", _ => "Couldn't be read" }],
            drive.State switch { DirtyState.Dirty => ReportRowEmphasis.Notable, DirtyState.Unknown => ReportRowEmphasis.Muted, _ => ReportRowEmphasis.Normal })).ToList();

        return [new ReportTable("Disk-check flag on each drive", ["Drive", "Flag"], rows)];
    }

    [GeneratedRegex(@"0x[0-9a-fA-F]{8}")]
    private static partial Regex StopCodePattern();

    [GeneratedRegex(@"<InstallState\s+state=""(\d)""")]
    private static partial Regex RecoveryStatePattern();
}
