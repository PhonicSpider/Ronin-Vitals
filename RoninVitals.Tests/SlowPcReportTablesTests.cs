using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.Tests;

/// <summary>The lists the slow-PC card hands to its report: startup programs, busy programs, memory, drives and space.</summary>
public class SlowPcReportTablesTests
{
    // ── Startup programs ────────────────────────────────────────────────────

    [Fact]
    public void StartupTable_ListsProgramsSwitchedOnFirstAndDimsTheOnesSwitchedOff()
    {
        var table = StartupRules.BuildTable(
        [
            new("Zoom", StartupSource.CurrentUserRun, IsDisabled: true),
            new("Steam", StartupSource.AllUsersRun, IsDisabled: false),
            new("Discord", StartupSource.CurrentUserFolder, IsDisabled: false),
        ]);

        Assert.Equal(["Discord", "Steam", "Zoom"], table.Rows.Select(row => row.Cells[0]));
        Assert.Equal(["On", "On", "Off"], table.Rows.Select(row => row.Cells[2]));
        Assert.Equal(ReportRowEmphasis.Muted, table.Rows[2].Emphasis);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[0].Emphasis);
    }

    [Fact]
    public void StartupTable_SaysWhereEachProgramStartsFromInPlainWords()
    {
        var table = StartupRules.BuildTable([new("Steam", StartupSource.AllUsersRun32Bit, IsDisabled: false)]);

        Assert.Equal("All accounts (32-bit program)", table.Rows[0].Cells[1]);
        Assert.Contains("Task Manager", table.Note);
    }

    [Fact]
    public void StartupTable_IsAbsentWhenNothingStartsWithWindows() =>
        Assert.Empty(StartupRules.BuildTables([]));

    // ── Busiest programs and memory ─────────────────────────────────────────

    [Fact]
    public void BusiestProgramsTable_AddsUpAProgramsCopiesAndShowsTheBusiestFirst()
    {
        var tables = PerformanceRules.BuildBusiestProgramsTables(
        [
            new("chrome", 3.0), new("chrome", 4.5), new("game", 20), new("idle-thing", 0.2),
        ]);

        var rows = Assert.Single(tables).Rows;
        Assert.Equal(["game", "chrome", "idle-thing"], rows.Select(row => row.Cells[0]));
        Assert.Equal("7.5%", rows[1].Cells[2]);
        Assert.Equal("2", rows[1].Cells[3]);
        Assert.Contains("Chrome", rows[1].Cells[1]);
    }

    [Fact]
    public void BusiestProgramsTable_ShowsOnlyTheTopEight()
    {
        var usage = Enumerable.Range(1, 12).Select(number => new ProcessCpuUse($"program{number}", number)).ToList();

        Assert.Equal(PerformanceRules.TableRowLimit, Assert.Single(PerformanceRules.BuildBusiestProgramsTables(usage)).Rows.Count);
    }

    [Fact]
    public void BusiestProgramsTable_IsAbsentWhenNothingCouldBeRead() =>
        Assert.Empty(PerformanceRules.BuildBusiestProgramsTables([]));

    [Fact]
    public void MemoryTable_AddsUpCopiesAndWritesSizesInGigabytesOrMegabytes()
    {
        const long megabyte = 1_048_576;
        var tables = PerformanceRules.BuildMemoryTables(
        [
            new("browser", 700 * megabyte), new("browser", 900 * megabyte), new("notes", 300 * megabyte),
        ]);

        var rows = Assert.Single(tables).Rows;
        Assert.Equal("browser", rows[0].Cells[0]);
        Assert.Equal("1.6 GB", rows[0].Cells[2]);
        Assert.Equal("2", rows[0].Cells[3]);
        Assert.Equal("300 MB", rows[1].Cells[2]);
    }

    // ── Drives ──────────────────────────────────────────────────────────────

    private static readonly DriveInventoryEntry SolidState = new("Samsung SSD 980", DriveMediaType.Ssd, ["C:"]);
    private static readonly DriveInventoryEntry HardDrive = new("WDC Blue 1TB", DriveMediaType.Hdd, ["D:", "E:"]);

    [Fact]
    public void PhysicalDrivesTable_SaysWhatKindEachDriveIsAndWhichHoldsWindows()
    {
        var table = Assert.Single(PerformanceRules.BuildPhysicalDrivesTables("C:", [HardDrive, SolidState]));

        var windowsRow = table.Rows.Single(row => row.Cells[0] == "Samsung SSD 980");
        Assert.Equal("Solid-state (SSD)", windowsRow.Cells[1]);
        Assert.Equal("Yes", windowsRow.Cells[3]);
        Assert.Equal("D:, E:", table.Rows.Single(row => row.Cells[0] == "WDC Blue 1TB").Cells[2]);
    }

    [Fact]
    public void PhysicalDrivesTable_HighlightsAHardDriveHoldingWindows()
    {
        var table = Assert.Single(PerformanceRules.BuildPhysicalDrivesTables("D:", [HardDrive, SolidState]));

        Assert.Equal(ReportRowEmphasis.Notable, table.Rows.Single(row => row.Cells[0] == "WDC Blue 1TB").Emphasis);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows.Single(row => row.Cells[0] == "Samsung SSD 980").Emphasis);
    }

    [Fact]
    public void PhysicalDrivesTable_IsAbsentWhenNoDrivesWereListed() =>
        Assert.Empty(PerformanceRules.BuildPhysicalDrivesTables("C:", []));

    // ── Free space ──────────────────────────────────────────────────────────

    [Fact]
    public void SpaceTable_ShowsFreeSpaceAndHighlightsADriveRunningLow()
    {
        var table = Assert.Single(DriveRules.BuildSpaceTables([new("C:\\", 400, 931), new("D:\\", 20, 1000)]));

        Assert.Equal(["C:\\", "400 GB", "931 GB", "43%"], table.Rows[0].Cells);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[1].Emphasis);
    }

    [Fact]
    public void SpaceTable_DoesNotHighlightABigDriveThatStillHasPlentyOfRoom()
    {
        var table = Assert.Single(DriveRules.BuildSpaceTables([new("C:\\", 134, 930)])); // 14% free, but 134 GB is plenty

        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[0].Emphasis);
    }

    [Fact]
    public void SpaceTable_IsAbsentWhenThereAreNoDrives() => Assert.Empty(DriveRules.BuildSpaceTables([]));
}
