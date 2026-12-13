using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class ProcessTablesTests
{
    private const long Gigabyte = 1_073_741_824;

    [Fact]
    public void BuildMemoryTables_ShowsEachProgramsShareOfMemoryAndMarksTheBigOnes()
    {
        var ranked = new[] { new ProcessGroup("chrome", 4 * Gigabyte, 30), new ProcessGroup("Code", 512 * 1_048_576L, 6) };

        var table = Assert.Single(ProcessRules.BuildMemoryTables(ranked, 16 * Gigabyte));

        Assert.Equal("chrome", table.Rows[0].Cells[0]);
        Assert.Equal("4.0 GB", table.Rows[0].Cells[2]);
        Assert.Equal("25 %", table.Rows[0].Cells[3].Replace(" ", " "));
        Assert.Equal("30", table.Rows[0].Cells[4]);
        Assert.Equal("512 MB", table.Rows[1].Cells[2]);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[0].Emphasis);
    }

    [Fact]
    public void BuildMemoryTables_AProgramAtThirtyPercentOrMoreIsNotable() =>
        Assert.Equal(ReportRowEmphasis.Notable, Assert.Single(ProcessRules.BuildMemoryTables([new ProcessGroup("game", 6 * Gigabyte, 1)], 16 * Gigabyte)).Rows[0].Emphasis);

    [Fact]
    public void BuildMemoryTables_NoDataMeansNoTable()
    {
        Assert.Empty(ProcessRules.BuildMemoryTables([], 16 * Gigabyte));
        Assert.Empty(ProcessRules.BuildMemoryTables([new ProcessGroup("a", 1, 1)], 0));
    }

    [Fact]
    public void BuildNotRespondingTables_ListsEachProgramOnce()
    {
        var table = Assert.Single(ProcessRules.BuildNotRespondingTables(["zoom", "Code"]));

        Assert.Equal(["Code", "zoom"], table.Rows.Select(row => row.Cells[0]));
        Assert.Empty(ProcessRules.BuildNotRespondingTables([]));
    }

    [Theory]
    [InlineData(4_000, CheckStatus.Pass)]
    [InlineData(19_999, CheckStatus.Pass)]
    [InlineData(20_000, CheckStatus.Warn)]
    [InlineData(59_999, CheckStatus.Warn)]
    [InlineData(60_000, CheckStatus.Bad)]
    public void JudgeHandles_UsesTheMostHandlesHeldByOneProcess(int handles, CheckStatus expected) =>
        Assert.Equal(expected, ProcessRules.JudgeHandles([new ProcessHandleUse("leaky", handles, 20), new ProcessHandleUse("fine", 900, 4)]).Status);

    [Fact]
    public void JudgeHandles_NamesTheProcessAndSaysRestartingIt()
    {
        var result = ProcessRules.JudgeHandles([new ProcessHandleUse("leaky", 25_000, 20)]);

        Assert.Contains("\"leaky\" is holding 25,000 handles", result.ResultText);
        Assert.Contains("Restarting it", result.ResultText);
    }

    [Fact]
    public void JudgeHandles_NothingReadableIsNotChecked() =>
        Assert.Equal(CheckStatus.NotChecked, ProcessRules.JudgeHandles([]).Status);

    [Fact]
    public void BuildHandleTables_ListsTheBusiestProcessesFirstAndMarksALeak()
    {
        var table = Assert.Single(ProcessRules.BuildHandleTables([new ProcessHandleUse("a", 500, 2), new ProcessHandleUse("leaky", 30_000, 40)]));

        Assert.Equal("leaky", table.Rows[0].Cells[0]);
        Assert.Equal("30,000", table.Rows[0].Cells[2]);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[1].Emphasis);
    }

    [Theory]
    [InlineData("System", true)]
    [InlineData("Memory Compression", true)]
    [InlineData("chrome", false)]
    public void IsKernelProcess_RecognisesWindowsOwnKernelEntries(string name, bool expected) =>
        Assert.Equal(expected, ProcessRules.IsKernelProcess(name));
}
