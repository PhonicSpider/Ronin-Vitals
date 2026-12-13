using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.Tests;

public class GpuRulesTests
{
    private static GpuReading Reading(int? temperature = 40, int? fan = 30, int? load = 5, long reasons = 0, string name = "NVIDIA GeForce RTX 3070") =>
        new(name, temperature, fan, load, PowerWatts: 25, reasons);

    // ── Reading nvidia-smi's output ─────────────────────────────────────────

    [Fact]
    public void Parse_ReadsEveryFieldOfOneGraphicsCard()
    {
        var readings = GpuRules.ParseNvidiaSmi("NVIDIA GeForce RTX 3070, 36, 0, 6, 21.83, 0x0000000000000001");

        var gpu = Assert.Single(readings);
        Assert.Equal("NVIDIA GeForce RTX 3070", gpu.Name);
        Assert.Equal(36, gpu.TemperatureCelsius);
        Assert.Equal(0, gpu.FanPercent);
        Assert.Equal(6, gpu.LoadPercent);
        Assert.Equal(21.83, gpu.PowerWatts);
        Assert.Equal(1, gpu.ThrottleReasons);
    }

    [Fact]
    public void Parse_TreatsFieldsTheCardDoesNotReportAsUnknown()
    {
        var gpu = Assert.Single(GpuRules.ParseNvidiaSmi("NVIDIA GeForce MX450, 51, [N/A], 3, [N/A], [Not Supported]"));

        Assert.Equal(51, gpu.TemperatureCelsius);
        Assert.Null(gpu.FanPercent);
        Assert.Null(gpu.PowerWatts);
        Assert.Equal(0, gpu.ThrottleReasons);
    }

    [Fact]
    public void Parse_ReadsOneCardPerLineAndIgnoresBlankOrBrokenLines()
    {
        var readings = GpuRules.ParseNvidiaSmi("Card A, 40, 20, 1, 10, 0x0\r\n\r\nnot csv at all\r\nCard B, 50, 25, 2, 12, 0x0\r\n");

        Assert.Equal(["Card A", "Card B"], readings.Select(gpu => gpu.Name));
    }

    [Fact]
    public void Parse_GivesNothingForAnErrorMessage() =>
        Assert.Empty(GpuRules.ParseNvidiaSmi("NVIDIA-SMI has failed because it couldn't communicate with the NVIDIA driver."));

    // ── Slowdown flags ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(0x20L, true)]
    [InlineData(0x40L, true)]
    [InlineData(0x60L, true)]
    [InlineData(0x1L, false)]   // idle
    [InlineData(0x4L, false)]   // power cap: normal under load
    [InlineData(0L, false)]
    public void IsThermalSlowdown_OnlyHeatFlagsCount(long reasons, bool expected) =>
        Assert.Equal(expected, GpuRules.IsThermalSlowdown(reasons));

    [Fact]
    public void IsHardwareSlowdown_PicksOutTheHardwareFlags()
    {
        Assert.True(GpuRules.IsHardwareSlowdown(0x8));
        Assert.True(GpuRules.IsHardwareSlowdown(0x80));
        Assert.False(GpuRules.IsHardwareSlowdown(0x5));
    }

    // ── Judging ─────────────────────────────────────────────────────────────

    [Fact]
    public void Judge_ACoolIdleCardWithItsFanOffIsFine()
    {
        var result = GpuRules.Judge([Reading(temperature: 36, fan: 0, load: 6, reasons: 1)]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("36 °C", result.ResultText);
        Assert.Contains("off", result.ResultText);
    }

    [Fact]
    public void Judge_ASlowdownForHeatIsAProblem() =>
        Assert.Equal(CheckStatus.Bad, GpuRules.Judge([Reading(temperature: 84, load: 99, reasons: 0x40)]).Status);

    [Theory]
    [InlineData(87, CheckStatus.Warn)]
    [InlineData(88, CheckStatus.Bad)]
    [InlineData(79, CheckStatus.Pass)]
    [InlineData(80, CheckStatus.Warn)]
    public void Judge_TheTemperatureDecidesTheStatusWhenTheCardIsBusy(int celsius, CheckStatus expected) =>
        Assert.Equal(expected, GpuRules.Judge([Reading(temperature: celsius, fan: 70, load: 95)]).Status);

    [Fact]
    public void Judge_AFanThatIsNotTurningOnAHotCardIsAProblem()
    {
        var result = GpuRules.Judge([Reading(temperature: 72, fan: 0, load: 80)]);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("fan isn't turning", result.ResultText);
    }

    [Fact]
    public void Judge_AWarmCardDoingNothingPointsAtDustOrAirflow()
    {
        var result = GpuRules.Judge([Reading(temperature: 68, fan: 40, load: 2)]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("airflow", result.ResultText);
    }

    [Fact]
    public void Judge_AFanRunningHardWhileTheCardDoesLittleExplainsTheNoise()
    {
        var result = GpuRules.Judge([Reading(temperature: 55, fan: 90, load: 5)]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("90%", result.ResultText);
    }

    [Fact]
    public void Judge_AHardwareSlowdownIsAWarning() =>
        Assert.Equal(CheckStatus.Warn, GpuRules.Judge([Reading(temperature: 70, fan: 60, load: 90, reasons: 0x8)]).Status);

    [Fact]
    public void Judge_WithSeveralCardsTheWorstOneIsReportedAndNamed()
    {
        var result = GpuRules.Judge([Reading(name: "Card A"), Reading(temperature: 90, fan: 80, load: 99, name: "Card B")]);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("Card B", result.ResultText);
    }

    [Fact]
    public void Judge_ACardThatReportsNoTemperatureIsNotBlamed() =>
        Assert.Equal(CheckStatus.NotChecked, GpuRules.Judge([Reading(temperature: null, fan: null, load: 3)]).Status);

    // ── Report table ────────────────────────────────────────────────────────

    [Fact]
    public void Table_ListsEachCardAndHighlightsAHotOne()
    {
        var table = Assert.Single(GpuRules.BuildTables([Reading(temperature: 36, fan: 0, load: 6), Reading(temperature: 90, fan: 90, load: 99, name: "Hot card")]));

        Assert.Equal(["NVIDIA GeForce RTX 3070", "36 °C", "0%", "6%"], table.Rows[0].Cells.Take(4));
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[1].Emphasis);
    }

    [Fact]
    public void Table_ShowsNotReportedForMissingValues()
    {
        var table = Assert.Single(GpuRules.BuildTables([Reading(temperature: 50, fan: null, load: 3)]));

        Assert.Equal("Not reported", table.Rows[0].Cells[2]);
    }
}
