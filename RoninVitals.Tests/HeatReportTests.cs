using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.Tests;

/// <summary>Drive temperatures, the busiest-program verdict and the lists the heat checks hand to the report.</summary>
public class HeatReportTests
{
    private static DiskReliability Drive(string name, int? temperature) => new(name, WearPercent: null, temperature, PowerOnHours: null, UncorrectedReadErrors: null);

    // ── Drive temperatures ──────────────────────────────────────────────────

    [Fact]
    public void DriveTemperatures_CoolDrivesPassAndNameTheHottest()
    {
        var result = DriveRules.JudgeTemperatures([Drive("Boot SSD", 41), Drive("Games SSD", 48)]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("Games SSD", result.ResultText);
        Assert.Contains("48 °C", result.ResultText);
    }

    [Theory]
    [InlineData(59, CheckStatus.Pass)]
    [InlineData(60, CheckStatus.Warn)]
    [InlineData(69, CheckStatus.Warn)]
    [InlineData(70, CheckStatus.Bad)]
    public void DriveTemperatures_WarmAndHotThresholds(int celsius, CheckStatus expected) =>
        Assert.Equal(expected, DriveRules.JudgeTemperatures([Drive("SSD", celsius)]).Status);

    [Fact]
    public void DriveTemperatures_DrivesThatDoNotReportAreNotBlamed()
    {
        var result = DriveRules.JudgeTemperatures([Drive("Old HDD", null)]);

        Assert.Equal(CheckStatus.NotChecked, result.Status);
        Assert.Contains("don't report", result.ResultText);
    }

    [Fact]
    public void DriveTemperatureTable_ListsEveryDriveHottestFirstAndHighlightsAWarmOne()
    {
        var table = Assert.Single(DriveRules.BuildTemperatureTables([Drive("Cool", 35), Drive("Warm", 63), Drive("Silent", null)]));

        Assert.Equal(["Warm", "Cool", "Silent"], table.Rows.Select(row => row.Cells[0]));
        Assert.Equal(["Warm", "63 °C", "Warm"], table.Rows[0].Cells);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[0].Emphasis);
        Assert.Equal("Not reported", table.Rows[2].Cells[1]);
    }

    // ── What is keeping the CPU busy ────────────────────────────────────────

    [Fact]
    public void TopConsumer_AProgramOverTheLimitIsNamed()
    {
        var result = PerformanceRules.JudgeTopCpuConsumer([new("blender", 55), new("idle-thing", 1)]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("blender", result.ResultText);
        Assert.Contains("55%", result.ResultText);
    }

    [Fact]
    public void TopConsumer_ManyCopiesOfOneProgramAreAddedTogether()
    {
        var result = PerformanceRules.JudgeTopCpuConsumer([new("chrome", 15), new("chrome", 15), new("chrome", 15)]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("chrome", result.ResultText);
    }

    [Fact]
    public void TopConsumer_QuietBackgroundPasses() =>
        Assert.Equal(CheckStatus.Pass, PerformanceRules.JudgeTopCpuConsumer([new("a", 3), new("b", 2)]).Status);

    [Fact]
    public void TopConsumer_NothingReadablePassesWithoutBlamingAnything() =>
        Assert.Equal(CheckStatus.Pass, PerformanceRules.JudgeTopCpuConsumer([]).Status);

    // ── Saying what a program is ────────────────────────────────────────────

    [Theory]
    [InlineData("MsMpEng", "Defender")]
    [InlineData("tiworker", "updates")]
    [InlineData("SearchIndexer", "search")]
    [InlineData("chrome", "Chrome")]
    public void DescribeProgram_KnowsTheUsualWindowsAndBrowserNames(string name, string expectedPart) =>
        Assert.Contains(expectedPart, PerformanceRules.DescribeProgram(name), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void DescribeProgram_SaysNothingAboutAProgramItDoesNotKnow() =>
        Assert.Equal(string.Empty, PerformanceRules.DescribeProgram("some-game"));

    // ── Heat report lists ───────────────────────────────────────────────────

    [Fact]
    public void SensorTable_ListsTheHottestSensorFirstAndHighlightsAWarmOne()
    {
        var table = Assert.Single(ThermalRules.BuildSensorTables([new("TZ.TZ00", 41.5, 100, 0), new("TZ.TZ01", 72, 100, 0)]));

        Assert.Equal(["TZ.TZ01", "72 °C"], table.Rows[0].Cells.Take(2));
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[1].Emphasis);
    }

    [Fact]
    public void SensorTable_SaysWhenASensorIsHoldingTheCpuBack()
    {
        var table = Assert.Single(ThermalRules.BuildSensorTables([new("TZ.TZ00", 80, 70, 0)]));

        Assert.Contains("70%", table.Rows[0].Cells[2]);
    }

    [Fact]
    public void SensorTable_IsAbsentWithoutSensors() => Assert.Empty(ThermalRules.BuildSensorTables([]));

    [Theory]
    [InlineData(3, "Desktop")]
    [InlineData(6, "Desktop")]
    [InlineData(10, "Laptop")]
    [InlineData(31, "Laptop")]
    [InlineData(13, "All-in-one")]
    [InlineData(35, "Mini PC")]
    [InlineData(1, "Other")]
    public void Chassis_IsDescribedInPlainWords(int chassisType, string expectedStart) =>
        Assert.StartsWith(expectedStart, ThermalRules.DescribeChassis([chassisType]));

    [Fact]
    public void Chassis_WithNothingReportedSaysSo() => Assert.Equal("Not reported", ThermalRules.DescribeChassis([]));

    [Fact]
    public void HardwareTable_NamesTheProcessorGraphicsCardsAndKindOfPc()
    {
        var table = Assert.Single(ThermalRules.BuildHardwareTables(new PcHardware("Intel Core i7", 8, 16, ["NVIDIA RTX 3070", "Intel UHD"], "Desktop")));

        Assert.Contains(table.Rows, row => row.Cells[0] == "Type of PC" && row.Cells[1] == "Desktop");
        Assert.Contains(table.Rows, row => row.Cells[0] == "Processor" && row.Cells[1].Contains("Intel Core i7") && row.Cells[1].Contains("8 cores"));
        Assert.Contains(table.Rows, row => row.Cells[0] == "Graphics" && row.Cells[1].Contains("NVIDIA RTX 3070") && row.Cells[1].Contains("Intel UHD"));
    }

    [Fact]
    public void SlowdownTable_ListsWhenTheFirmwareSlowedTheCpu()
    {
        var table = Assert.Single(ThermalRules.BuildSlowdownTables([new DateTime(2026, 12, 3, 14, 5, 0), new DateTime(2026, 12, 1, 9, 30, 0)]));

        Assert.Equal(["3 Dec 2026, 14:05"], table.Rows[0].Cells);
        Assert.Equal(2, table.Rows.Count);
    }

    [Fact]
    public void SlowdownTable_IsAbsentWhenNothingWasLogged() => Assert.Empty(ThermalRules.BuildSlowdownTables([]));
}
