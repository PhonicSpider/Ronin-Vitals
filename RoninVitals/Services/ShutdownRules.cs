using System.Globalization;
using RoninVitals.Models;
using static RoninVitals.Services.CheckText;

namespace RoninVitals.Services;

public enum ShutdownCause { PowerLost, BlueScreen, PowerButtonHeld }

/// <summary>One time Windows found the PC had stopped without a clean shutdown (Kernel-Power event 41).</summary>
public sealed record UnexpectedShutdown(DateTime Time, ShutdownCause Cause, string? StopCode);

/// <summary>
/// Reads and judges the PC's sudden shutdowns, with no machine access so it can be tested with sample data. A PC that cuts out
/// with no stop code and no held power button lost power or shut itself off, and overheating is one of the usual reasons.
/// </summary>
public static class ShutdownRules
{
    public const int LookbackDays = 30;
    public const int RepeatedShutdowns = 5;

    /// <summary>Blue screens this many times for a reason that points at a drive are a problem, not a one-off.</summary>
    public const int RepeatedStorageCrashes = 3;

    /// <summary>Stop codes that mean Windows couldn't read what it needed from a drive: the file system, a failed read of memory from the page file, or a missing boot drive.</summary>
    private static readonly Dictionary<string, string> StorageStopCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["0x23"] = "Windows found damage in a FAT drive's file system",
        ["0x24"] = "Windows found damage in an NTFS drive's file system",
        ["0x77"] = "Windows couldn't read something it needed from a drive (kernel stack)",
        ["0x7A"] = "Windows couldn't read something it needed from a drive (kernel data)",
        ["0x7B"] = "Windows couldn't reach the drive it starts from",
    };

    /// <summary>Event 41 records a stop code when Windows crashed and a timestamp when the power button was held down.</summary>
    public static UnexpectedShutdown Classify(DateTime time, IReadOnlyDictionary<string, string> eventData)
    {
        if (ReadNumber(eventData, "BugcheckCode") is > 0 and var stopCode)
            return new UnexpectedShutdown(time, ShutdownCause.BlueScreen, $"0x{stopCode:X}");
        if (ReadNumber(eventData, "PowerButtonTimestamp") > 0)
            return new UnexpectedShutdown(time, ShutdownCause.PowerButtonHeld, null);
        return new UnexpectedShutdown(time, ShutdownCause.PowerLost, null);
    }

    public static CheckResult Judge(IReadOnlyList<UnexpectedShutdown> shutdowns)
    {
        var abrupt = shutdowns.Where(shutdown => shutdown.Cause == ShutdownCause.PowerLost).OrderByDescending(shutdown => shutdown.Time).ToList();
        var blueScreens = shutdowns.Count(shutdown => shutdown.Cause == ShutdownCause.BlueScreen);
        var buttonHolds = shutdowns.Count(shutdown => shutdown.Cause == ShutdownCause.PowerButtonHeld);
        var blueScreenNote = blueScreens > 0 ? $" Windows also crashed with a blue screen {blueScreens} {Plural(blueScreens, "time", "times")}." : string.Empty;

        if (abrupt.Count > 0)
        {
            var status = abrupt.Count >= RepeatedShutdowns ? CheckStatus.Bad : CheckStatus.Warn;
            var latest = abrupt[0].Time.ToString("d MMM", CultureInfo.InvariantCulture);
            return new CheckResult(status,
                $"The PC shut off without warning {abrupt.Count} {Plural(abrupt.Count, "time", "times")} in the last {LookbackDays} days (latest: {latest}). " +
                $"Overheating is one possible cause; a power cut or a failing power supply are others.{blueScreenNote}");
        }

        if (blueScreens > 0)
            return new CheckResult(CheckStatus.Warn, $"Windows crashed with a blue screen {blueScreens} {Plural(blueScreens, "time", "times")} in the last {LookbackDays} days. Heat can cause that, and so can a driver or faulty memory.");

        if (buttonHolds > 0)
            return new CheckResult(CheckStatus.Pass, $"The PC was switched off by holding the power button {buttonHolds} {Plural(buttonHolds, "time", "times")} in the last {LookbackDays} days, which isn't a fault in itself.");

        return new CheckResult(CheckStatus.Pass, $"The PC hasn't shut off unexpectedly in the last {LookbackDays} days.");
    }

    /// <summary>The blue screens whose stop code points at a drive, its cable or its file system. Other blue screens are not counted.</summary>
    public static IReadOnlyList<UnexpectedShutdown> FindStorageCrashes(IReadOnlyList<UnexpectedShutdown> shutdowns) =>
        shutdowns.Where(shutdown => shutdown.Cause == ShutdownCause.BlueScreen && shutdown.StopCode is { } stopCode && StorageStopCodes.ContainsKey(stopCode)).ToList();

    public static CheckResult JudgeStorageCrashes(IReadOnlyList<UnexpectedShutdown> shutdowns)
    {
        var storageCrashes = FindStorageCrashes(shutdowns);
        if (storageCrashes.Count > 0)
        {
            var status = storageCrashes.Count >= RepeatedStorageCrashes ? CheckStatus.Bad : CheckStatus.Warn;
            var latest = storageCrashes.Max(shutdown => shutdown.Time).ToString("d MMM", CultureInfo.InvariantCulture);
            return new CheckResult(status,
                $"Windows crashed {storageCrashes.Count} {Plural(storageCrashes.Count, "time", "times")} in the last {LookbackDays} days with a blue screen that points at a drive (latest: {latest}). " +
                "That can be a failing drive or a loose cable, and bad memory can look the same.");
        }

        var otherCrashes = shutdowns.Count(shutdown => shutdown.Cause == ShutdownCause.BlueScreen);
        return otherCrashes > 0
            ? new CheckResult(CheckStatus.Pass, $"Windows crashed {otherCrashes} {Plural(otherCrashes, "time", "times")} in the last {LookbackDays} days, but none of the stop codes point at a drive.")
            : new CheckResult(CheckStatus.Pass, $"Windows hasn't crashed with a blue screen in the last {LookbackDays} days.");
    }

    public static IReadOnlyList<ReportTable> BuildStorageCrashTables(IReadOnlyList<UnexpectedShutdown> shutdowns)
    {
        var storageCrashes = FindStorageCrashes(shutdowns);
        if (storageCrashes.Count == 0) return [];

        var rows = storageCrashes
            .OrderByDescending(shutdown => shutdown.Time)
            .Select(shutdown => new ReportRow(
                [shutdown.Time.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture), shutdown.StopCode!, StorageStopCodes[shutdown.StopCode!]],
                ReportRowEmphasis.Notable))
            .ToList();

        return [new ReportTable($"Blue screens that point at a drive in the last {LookbackDays} days", ["When", "Stop code", "What it means"], rows)];
    }

    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<UnexpectedShutdown> shutdowns)
    {
        if (shutdowns.Count == 0) return [];

        var rows = shutdowns
            .OrderByDescending(shutdown => shutdown.Time)
            .Select(shutdown => new ReportRow(
                [shutdown.Time.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture), Describe(shutdown)],
                shutdown.Cause == ShutdownCause.PowerLost ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal))
            .ToList();

        return [new ReportTable($"Unexpected shutdowns in the last {LookbackDays} days", ["When", "What Windows recorded"], rows,
            Note: "Windows notes this when it starts and finds the last session didn't end cleanly. It can't say why power was lost, so look at the other findings in this report for heat.")];
    }

    private static string Describe(UnexpectedShutdown shutdown) => shutdown.Cause switch
    {
        ShutdownCause.BlueScreen => $"Windows crashed (stop code {shutdown.StopCode})",
        ShutdownCause.PowerButtonHeld => "The power button was held down",
        _ => "The PC lost power or switched itself off",
    };

    private static long ReadNumber(IReadOnlyDictionary<string, string> data, string name) =>
        data.TryGetValue(name, out var text) && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
}
