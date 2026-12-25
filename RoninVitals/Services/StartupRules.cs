using RoninVitals.Models;
using static RoninVitals.Services.CheckText;

namespace RoninVitals.Services;

public enum StartupSource { CurrentUserRun, AllUsersRun, AllUsersRun32Bit, CurrentUserFolder, AllUsersFolder }

/// <summary>One program Windows starts by itself, and whether Task Manager's Startup apps list has it switched off.</summary>
public sealed record StartupEntry(string Name, StartupSource Source, bool IsDisabled);

/// <summary>
/// Judges the startup list with no machine access, so it can be tested with sample data. Only programs that are switched
/// on count: a person who already disabled a program in Task Manager shouldn't be told it still slows the start.
/// </summary>
public static class StartupRules
{
    public const int ReasonableCount = 5;
    public const int HighCount = 10;

    /// <summary>
    /// Task Manager records its on/off switch as a binary value per program. The first byte's lowest bit is set when
    /// the program is disabled (03 or 07) and clear when it is on (02 or 06). No value at all means nobody switched it off.
    /// </summary>
    public static bool IsDisabledByUser(byte[]? approval) => approval is { Length: > 0 } && (approval[0] & 1) == 1;

    /// <summary>Folders Windows has marked as system folders hold a desktop.ini that isn't a program.</summary>
    public static bool IsStartupFile(string fileName) => !fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);

    public static CheckResult Judge(IReadOnlyList<StartupEntry> entries)
    {
        var on = entries.Count(entry => !entry.IsDisabled);
        var off = entries.Count - on;
        var alreadyOff = off > 0 ? $" You've already switched off {off} more." : string.Empty;

        return on switch
        {
            0 => new CheckResult(CheckStatus.Pass, $"No programs launch automatically at startup.{alreadyOff}"),
            <= ReasonableCount => new CheckResult(CheckStatus.Pass, $"{on} {Plural(on, "program", "programs")} {Plural(on, "launches", "launch")} at startup - that's reasonable.{alreadyOff}"),
            <= HighCount => new CheckResult(CheckStatus.Warn, $"{on} programs launch automatically at startup.{alreadyOff}"),
            _ => new CheckResult(CheckStatus.Warn, $"{on} programs launch automatically at startup.{alreadyOff}"),
        };
    }

    /// <summary>The full list for the report: what is on first, then what is already off, dimmed.</summary>
    public static ReportTable BuildTable(IReadOnlyList<StartupEntry> entries) =>
        new(
            Title: "Programs that start with Windows",
            Columns: ["Program", "Starts from", "Status"],
            Rows: entries
                .OrderBy(entry => entry.IsDisabled)
                .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .Select(entry => new ReportRow(
                    [entry.Name, DescribeSource(entry.Source), entry.IsDisabled ? "Off" : "On"],
                    entry.IsDisabled ? ReportRowEmphasis.Muted : ReportRowEmphasis.Normal))
                .ToList(),
            Note: "To switch one off or on, press Ctrl+Shift+Esc to open Task Manager, go to Startup apps and use the switch beside it. That doesn't uninstall anything. Programs already switched off are listed for reference.");

    /// <summary>The same list as a one-item set of tables, or none when nothing starts with Windows.</summary>
    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<StartupEntry> entries) =>
        entries.Count == 0 ? [] : [BuildTable(entries)];

    private static string DescribeSource(StartupSource source) => source switch
    {
        StartupSource.CurrentUserRun => "Your account",
        StartupSource.AllUsersRun => "All accounts",
        StartupSource.AllUsersRun32Bit => "All accounts (32-bit program)",
        StartupSource.CurrentUserFolder => "Your Startup folder",
        _ => "All accounts' Startup folder",
    };

    /// <summary>Every name, grouped by whether it is on, for Tech Mode.</summary>
    public static string Describe(IReadOnlyList<StartupEntry> entries)
    {
        var on = entries.Where(entry => !entry.IsDisabled).Select(entry => entry.Name).Order().ToList();
        var off = entries.Where(entry => entry.IsDisabled).Select(entry => entry.Name).Order().ToList();
        return $"On ({on.Count}): {(on.Count == 0 ? "none" : string.Join(", ", on))}; Off ({off.Count}): {(off.Count == 0 ? "none" : string.Join(", ", off))}.";
    }
}
