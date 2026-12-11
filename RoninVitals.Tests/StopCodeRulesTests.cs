using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class StopCodeRulesTests
{
    [Theory]
    [InlineData("0x0000009f", "DRIVER_POWER_STATE_FAILURE")]
    [InlineData("0x9F", "DRIVER_POWER_STATE_FAILURE")]
    [InlineData("9f", "DRIVER_POWER_STATE_FAILURE")]
    [InlineData("0x00000133", "DPC_WATCHDOG_VIOLATION")]
    [InlineData("0x00000124", "WHEA_UNCORRECTABLE_ERROR")]
    public void Describe_KnowsACodeWhateverWayItIsWritten(string code, string expectedName) =>
        Assert.Equal(expectedName, StopCodeRules.Describe(code)?.Name);

    [Theory]
    [InlineData("0x0000ffff")]
    [InlineData("unknown")]
    [InlineData("")]
    [InlineData(null)]
    public void Describe_ReturnsNothingForACodeItDoesNotKnow(string? code) =>
        Assert.Null(StopCodeRules.Describe(code));

    [Fact]
    public void NameOf_FallsBackToTheCodeItself() =>
        Assert.Equal("0x0000ffff", StopCodeRules.NameOf("0x0000ffff"));

    [Fact]
    public void BuildTables_ListsEachBlueScreenNewestFirstWithItsMeaning()
    {
        var screens = new[]
        {
            new BlueScreen(new DateTime(2026, 12, 1, 8, 0, 0), "0x0000009f"),
            new BlueScreen(new DateTime(2026, 12, 5, 9, 30, 0), "0x0000ffff"),
        };

        var table = Assert.Single(StopCodeRules.BuildTables(screens, 30));

        Assert.Equal(["When", "Stop code", "Name", "What usually causes it"], table.Columns);
        Assert.Equal("5 Dec 2026, 09:30", table.Rows[0].Cells[0]);
        Assert.Equal("Not a code Vitals knows", table.Rows[0].Cells[2]);
        Assert.Contains("sleep", table.Rows[1].Cells[3]);
        Assert.All(table.Rows, row => Assert.Equal(ReportRowEmphasis.Notable, row.Emphasis));
    }

    [Fact]
    public void BuildTables_NoBlueScreensMeansNoTable() =>
        Assert.Empty(StopCodeRules.BuildTables([], 30));

    [Fact]
    public void DescribeRepeats_NamesACodeThatCameBackAndStaysQuietOtherwise()
    {
        var repeated = new[] { new BlueScreen(DateTime.Now, "0x0000009f"), new BlueScreen(DateTime.Now, "0x0000009F"), new BlueScreen(DateTime.Now, "0x00000133") };

        Assert.Contains("DRIVER_POWER_STATE_FAILURE 2 times", StopCodeRules.DescribeRepeats(repeated));
        Assert.Equal(string.Empty, StopCodeRules.DescribeRepeats([new BlueScreen(DateTime.Now, "0x0000009f")]));
    }
}
