using System.Globalization;
using System.Text.RegularExpressions;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// How this PC is set to start: the firmware type, Secure Boot, Fast Startup and Safe Mode. <see cref="SafeModeNextStart"/> is
/// null when it couldn't be read (it needs administrator rights).
/// </summary>
public sealed record StartConfiguration(
    bool IsUefi,
    bool? SecureBootOn,
    bool FastStartupOn,
    bool InSafeModeNow,
    bool? SafeModeNextStart,
    TimeSpan SinceFullRestart);

/// <summary>What Windows' Startup Repair wrote down the last time it ran.</summary>
public sealed record StartupRepairLog(DateTime WrittenOn, int Attempts, string RootCause, string RepairOutcome);

/// <summary>Judges how this PC starts and what Startup Repair found. Pure, so it can be tested with sample settings and log text.</summary>
public static partial class StartConfigurationRules
{
    /// <summary>A restart is what clears start-up trouble, and with Fast Startup on a normal Shut down doesn't do one.</summary>
    public const int StaleFastStartupDays = 7;

    public static CheckResult Judge(StartConfiguration configuration)
    {
        if (configuration.InSafeModeNow)
            return new CheckResult(CheckStatus.Bad, "Windows is running in Safe Mode right now, which is why it looks plain and some things don't work. Restart it normally.");

        if (configuration.SafeModeNextStart == true)
            return new CheckResult(CheckStatus.Bad, "Windows is set to start in Safe Mode every time, so it will keep coming up plain and limited until that setting is cleared.");

        var days = (int)configuration.SinceFullRestart.TotalDays;
        if (configuration.FastStartupOn && days >= StaleFastStartupDays)
            return new CheckResult(CheckStatus.Warn,
                $"Fast Startup is on and the PC hasn't had a full restart in {days} days. Shut down doesn't restart Windows with Fast Startup on, so start-up problems carry over. Choose Restart instead.");

        var checkedNote = configuration.SafeModeNextStart is null ? " (the Safe Mode setting could only be read with administrator rights)" : string.Empty;
        return new CheckResult(CheckStatus.Pass, $"Windows is set to start normally{checkedNote}.");
    }

    public static string Describe(StartConfiguration configuration) =>
        $"Firmware: {(configuration.IsUefi ? "UEFI" : "legacy BIOS")}. Secure Boot: {DescribeNullable(configuration.SecureBootOn)}. Fast Startup: {(configuration.FastStartupOn ? "on" : "off")}. " +
        $"Safe Mode now: {(configuration.InSafeModeNow ? "yes" : "no")}. Safe Mode next start: {DescribeNullable(configuration.SafeModeNextStart)}. Since full restart: {(int)configuration.SinceFullRestart.TotalDays}d.";

    private static string DescribeNullable(bool? value) => value switch { true => "on", false => "off", null => "unknown" };

    public static IReadOnlyList<ReportTable> BuildTables(StartConfiguration configuration)
    {
        var rows = new List<ReportRow>
        {
            new(["Firmware", configuration.IsUefi ? "UEFI" : "Legacy BIOS"]),
            new(["Secure Boot", configuration.SecureBootOn switch { true => "On", false => "Off", null => "Not available on this PC" }]),
            new(["Fast Startup", configuration.FastStartupOn ? "On: Shut down keeps part of Windows running" : "Off: Shut down fully closes Windows"]),
            new(["Running in Safe Mode now", configuration.InSafeModeNow ? "Yes" : "No"], configuration.InSafeModeNow ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal),
            new(["Set to start in Safe Mode", configuration.SafeModeNextStart switch { true => "Yes", false => "No", null => "Couldn't be read" }],
                configuration.SafeModeNextStart == true ? ReportRowEmphasis.Notable : configuration.SafeModeNextStart is null ? ReportRowEmphasis.Muted : ReportRowEmphasis.Normal),
            new(["Time since a full restart", DescribeSinceRestart(configuration.SinceFullRestart)]),
        };
        return [new ReportTable("How this PC starts", ["Setting", "Value"], rows)];
    }

    private static string DescribeSinceRestart(TimeSpan sinceRestart)
    {
        var days = (int)sinceRestart.TotalDays;
        return $"{days} {CheckText.Plural(days, "day", "days")}, {sinceRestart.Hours} {CheckText.Plural(sinceRestart.Hours, "hour", "hours")}";
    }

    /// <summary>Whether bcdedit's list of the current boot entry carries a Safe Mode flag. It is only there when Safe Mode has been switched on.</summary>
    public static bool IsSafeBootSet(string bcdeditOutput) =>
        SafeBootLinePattern().IsMatch(bcdeditOutput);

    /// <summary>
    /// Reads Windows' Startup Repair log (SrtTrail.txt). It exists only after Startup Repair has run. Returns null when the text
    /// has no sign that a repair was attempted.
    /// </summary>
    public static StartupRepairLog? ParseStartupRepairLog(string text, DateTime writtenOn)
    {
        if (!text.Contains("Startup Repair", StringComparison.OrdinalIgnoreCase)) return null;

        var attempts = int.TryParse(AttemptsPattern().Match(text).Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) ? count : 1;
        var rootCause = ReadBlockAfter(text, "Root cause found");
        var outcome = ReadRepairResult(text);
        return new StartupRepairLog(writtenOn, attempts, rootCause.Length > 0 ? rootCause : "Windows didn't say", outcome);
    }

    public static CheckResult JudgeStartupRepair(StartupRepairLog? log)
    {
        if (log is null)
            return new CheckResult(CheckStatus.Pass, "Windows hasn't had to run Startup Repair, or has no record that it did.");

        var date = log.WrittenOn.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        return new CheckResult(CheckStatus.Warn,
            $"Windows ran Startup Repair on {date} because it couldn't start. What it found: {log.RootCause} {log.RepairOutcome}".TrimEnd());
    }

    public static IReadOnlyList<ReportTable> BuildStartupRepairTables(StartupRepairLog? log)
    {
        if (log is null) return [];

        var rows = new List<ReportRow>
        {
            new(["Last ran", log.WrittenOn.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture)]),
            new(["Repair attempts", log.Attempts.ToString(CultureInfo.InvariantCulture)]),
            new(["What it found", log.RootCause], ReportRowEmphasis.Notable),
            new(["Result", log.RepairOutcome.Length > 0 ? log.RepairOutcome : "Not recorded"]),
        };
        return [new ReportTable("Startup Repair", ["Item", "Detail"], rows, Note: "From Windows' own Startup Repair log. It is only written when Windows couldn't start and offered to repair itself.")];
    }

    private static string ReadBlockAfter(string text, string heading)
    {
        var lines = text.Split('\n').Select(line => line.Trim()).ToList();
        var index = lines.FindIndex(line => line.StartsWith(heading, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return string.Empty;

        var block = lines.Skip(index + 1)
            .SkipWhile(line => line.Length == 0 || line.All(character => character == '-'))
            .TakeWhile(line => line.Length > 0)
            .ToList();
        return string.Join(" ", block);
    }

    private static string ReadRepairResult(string text)
    {
        var repair = RepairResultPattern().Match(text);
        if (!repair.Success) return string.Empty;
        return repair.Groups[1].Value.Contains("Failed", StringComparison.OrdinalIgnoreCase)
            ? "The repair did not work."
            : "The repair was recorded as completed.";
    }

    [GeneratedRegex(@"^\s*safeboot\s", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex SafeBootLinePattern();

    [GeneratedRegex(@"Number of repair attempts:\s*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex AttemptsPattern();

    [GeneratedRegex(@"Repair action:[^\n]*\n\s*Result:\s*([^\n]*)", RegexOptions.IgnoreCase)]
    private static partial Regex RepairResultPattern();
}
