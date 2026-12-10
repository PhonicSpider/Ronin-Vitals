using System.Globalization;
using RoninVitals.Models;
using static RoninVitals.Services.CheckText;

namespace RoninVitals.Services;

/// <summary>One memory stick as Windows lists it. A speed or type Windows doesn't report is null.</summary>
public sealed record MemoryModule(string Slot, long CapacityBytes, int? RatedMegahertz, int? RunningMegahertz, int? MemoryTypeCode, string PartNumber);

/// <summary>The sticks in the PC, how many slots the board has, and how much memory Windows can actually use.</summary>
public sealed record MemoryInstallation(IReadOnlyList<MemoryModule> Modules, int SlotCount, long UsableBytes);

public enum MemoryTestOutcome { FoundNoErrors, FoundErrors, Cancelled, CouldNotFinish }

/// <summary>One run of Windows Memory Diagnostic, from the System log.</summary>
public sealed record MemoryTestRun(DateTime Time, MemoryTestOutcome Outcome);

/// <summary>
/// Judges the memory sticks and the results of Windows' own memory test, with no machine access so it can be tested with sample data.
/// </summary>
public static class MemoryRules
{
    public const string TestProvider = "Microsoft-Windows-MemoryDiagnostics-Results";

    /// <summary>The test result stays in the log for as long as Windows keeps it, so look back a year.</summary>
    public const int TestLookbackDays = 365;

    /// <summary>Windows can use less than is installed (the graphics chip borrows some), but losing this much means something is wrong.</summary>
    public const double MinimumUsableFraction = 0.75;

    /// <summary>A stick running below this share of the speed it can do is almost always missing its memory profile in the BIOS.</summary>
    public const double MinimumSpeedFraction = 0.9;

    private const long BytesPerMegabyte = 1024L * 1024;
    private const long BytesPerGigabyte = 1024L * BytesPerMegabyte;

    private static readonly Dictionary<int, MemoryTestOutcome> TestEventIds = new()
    {
        [1101] = MemoryTestOutcome.FoundNoErrors,
        [1201] = MemoryTestOutcome.FoundNoErrors,
        [1102] = MemoryTestOutcome.FoundErrors,
        [1202] = MemoryTestOutcome.FoundErrors,
        [1103] = MemoryTestOutcome.Cancelled,
        [1104] = MemoryTestOutcome.CouldNotFinish,
    };

    // ── The sticks ─────────────────────────────────────────────────────────

    /// <summary>"64 GB", counted the way memory is sold (in 1024s), not the way drives are.</summary>
    internal static string DescribeSize(long bytes) =>
        bytes <= 0 ? "Not reported"
        : bytes >= BytesPerGigabyte ? $"{(double)bytes / BytesPerGigabyte:0.#} GB"
        : $"{bytes / BytesPerMegabyte} MB";

    /// <summary>The memory type from the number in the PC's own hardware table (SMBIOS), or null when it isn't a type worth naming.</summary>
    public static string? DescribeType(int? typeCode) => typeCode switch
    {
        20 => "DDR",
        21 => "DDR2",
        24 => "DDR3",
        26 => "DDR4",
        27 => "LPDDR",
        28 => "LPDDR2",
        29 => "LPDDR3",
        30 => "LPDDR4",
        34 => "DDR5",
        35 => "LPDDR5",
        _ => null,
    };

    public static CheckResult JudgeInstalled(MemoryInstallation installation)
    {
        var modules = installation.Modules.Where(module => module.CapacityBytes > 0).ToList();
        if (modules.Count == 0)
            return new CheckResult(CheckStatus.Pass, "Windows doesn't list the individual memory sticks on this PC, so there is nothing more to check here.");

        var installedBytes = modules.Sum(module => module.CapacityBytes);
        var typeName = DescribeType(modules[0].MemoryTypeCode);
        var summary = $"{DescribeSize(installedBytes)} of {(typeName is null ? "memory" : typeName + " memory")} in {modules.Count} {Plural(modules.Count, "stick", "sticks")}{DescribeRunningSpeed(modules)}";

        if (installation.UsableBytes > 0 && installation.UsableBytes < installedBytes * MinimumUsableFraction)
        {
            return new CheckResult(CheckStatus.Warn,
                $"{summary}, but Windows can use only {DescribeSize(installation.UsableBytes)}. A stick that isn't fully seated, or a memory limit set in the BIOS, is the usual cause.");
        }

        var slowModule = modules.FirstOrDefault(IsRunningSlow);
        if (slowModule is not null)
        {
            return new CheckResult(CheckStatus.Warn,
                $"{summary}. It can run at {slowModule.RatedMegahertz} MHz but is running at {slowModule.RunningMegahertz} MHz, so the memory is slower than it was built to be. " +
                "Turning on the memory profile in the BIOS (called XMP, EXPO or DOCP) fixes that.");
        }

        var emptySlots = installation.SlotCount - modules.Count;
        var slotNote = emptySlots > 0 ? $" {emptySlots} of {installation.SlotCount} memory slots are empty." : string.Empty;
        var singleStickNote = modules.Count == 1 && installation.SlotCount >= 2 ? " Adding a second matching stick would make games and heavy programs run faster." : string.Empty;
        return new CheckResult(CheckStatus.Pass, $"{summary}.{slotNote}{singleStickNote}");
    }

    private static bool IsRunningSlow(MemoryModule module) =>
        module is { RatedMegahertz: > 0, RunningMegahertz: > 0 } && module.RunningMegahertz < module.RatedMegahertz * MinimumSpeedFraction;

    private static string DescribeRunningSpeed(IReadOnlyList<MemoryModule> modules)
    {
        var speeds = modules.Where(module => module.RunningMegahertz > 0).Select(module => module.RunningMegahertz!.Value).Distinct().ToList();
        return speeds.Count switch
        {
            0 => string.Empty,
            1 => $", running at {speeds[0]} MHz",
            _ => ", running at different speeds",
        };
    }

    public static IReadOnlyList<ReportTable> BuildInstalledTables(MemoryInstallation installation)
    {
        var modules = installation.Modules.Where(module => module.CapacityBytes > 0).ToList();
        if (modules.Count == 0) return [];

        var rows = modules.Select(module => new ReportRow(
            [
                module.Slot,
                DescribeSize(module.CapacityBytes),
                DescribeType(module.MemoryTypeCode) ?? "Not reported",
                module.RatedMegahertz is > 0 ? $"{module.RatedMegahertz} MHz" : "Not reported",
                module.RunningMegahertz is > 0 ? $"{module.RunningMegahertz} MHz" : "Not reported",
                string.IsNullOrWhiteSpace(module.PartNumber) ? "Not reported" : module.PartNumber.Trim(),
            ],
            IsRunningSlow(module) ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal)).ToList();

        var slotNote = installation.SlotCount > 0 ? $" The board has {installation.SlotCount} memory {Plural(installation.SlotCount, "slot", "slots")}." : string.Empty;
        return [new ReportTable("Memory sticks in this PC", ["Slot", "Size", "Type", "Can run at", "Running at", "Part number"], rows,
            Note: $"Windows can use {DescribeSize(installation.UsableBytes)} of it.{slotNote} A stick can run slower than it can do when its memory profile (XMP, EXPO or DOCP) is off in the BIOS.")];
    }

    // ── Windows' own memory test ───────────────────────────────────────────

    /// <summary>The Event Log query for every memory test result in the last <see cref="TestLookbackDays"/> days.</summary>
    public static string BuildTestQuery()
    {
        const long millisecondsPerDay = 86_400_000;
        var ids = string.Join(" or ", TestEventIds.Keys.Select(id => $"EventID={id}"));
        return $"*[System[Provider[@Name='{TestProvider}'] and ({ids}) and TimeCreated[timediff(@SystemTime) <= {TestLookbackDays * millisecondsPerDay}]]]";
    }

    public static MemoryTestOutcome? ClassifyTest(int eventId) => TestEventIds.TryGetValue(eventId, out var outcome) ? outcome : null;

    /// <summary>The latest finished test decides. A test that was cancelled or didn't finish says nothing about the memory.</summary>
    public static CheckResult JudgeTests(IReadOnlyList<MemoryTestRun> runs)
    {
        var finished = runs
            .Where(run => run.Outcome is MemoryTestOutcome.FoundNoErrors or MemoryTestOutcome.FoundErrors)
            .OrderByDescending(run => run.Time)
            .ToList();

        if (finished.Count == 0)
        {
            return new CheckResult(CheckStatus.Pass,
                "Windows Memory Diagnostic hasn't been run on this PC. Nothing is wrong, but if the PC crashes or freezes at random, it is the quick way to rule out faulty memory.");
        }

        var latest = finished[0];
        var latestDate = FormatDate(latest.Time);
        if (latest.Outcome == MemoryTestOutcome.FoundErrors)
        {
            return new CheckResult(CheckStatus.Bad,
                $"The last Windows memory test ({latestDate}) found hardware errors in the memory. Faulty memory causes crashes, freezes and damaged files.");
        }

        var earlierError = finished.Skip(1).FirstOrDefault(run => run.Outcome == MemoryTestOutcome.FoundErrors);
        var earlierNote = earlierError is null ? string.Empty : $" An earlier test ({FormatDate(earlierError.Time)}) did find errors, so check that the memory was replaced.";
        return new CheckResult(CheckStatus.Pass, $"The last Windows memory test ({latestDate}) found no errors.{earlierNote}");
    }

    public static IReadOnlyList<ReportTable> BuildTestTables(IReadOnlyList<MemoryTestRun> runs)
    {
        if (runs.Count == 0) return [];

        var rows = runs.OrderByDescending(run => run.Time).Select(run => new ReportRow(
            [FormatDate(run.Time), DescribeOutcome(run.Outcome)],
            run.Outcome == MemoryTestOutcome.FoundErrors ? ReportRowEmphasis.Notable : ReportRowEmphasis.Muted)).ToList();

        return [new ReportTable("Windows Memory Diagnostic results", ["When", "Result"], rows,
            Note: "Windows runs this test only when someone starts it (press the Windows key and type Windows Memory Diagnostic).")];
    }

    private static string DescribeOutcome(MemoryTestOutcome outcome) => outcome switch
    {
        MemoryTestOutcome.FoundNoErrors => "No errors found",
        MemoryTestOutcome.FoundErrors => "Hardware errors found",
        MemoryTestOutcome.Cancelled => "Cancelled before it finished",
        _ => "Couldn't finish",
    };

    public static string DescribeTests(IReadOnlyList<MemoryTestRun> runs) =>
        runs.Count == 0
            ? "No Windows Memory Diagnostic results in the System log."
            : string.Join("; ", runs.OrderByDescending(run => run.Time).Select(run => $"{run.Time:yyyy-MM-dd HH:mm} {run.Outcome}"));

    private static string FormatDate(DateTime time) => time.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
}
