using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class GpuLoadTests
{
    private static GpuEngineReading Reading(int process, string card, int engine, double percent) =>
        new($"pid_{process}_luid_0x00000000_{card}_phys_0_eng_{engine}_engtype_3D", percent);

    [Fact]
    public void ProgramsSharingAnEngine_AreAddedUp() =>
        Assert.Equal(50, GpuLoadRules.BusiestPercent([Reading(1, "0x1", 0, 30), Reading(2, "0x1", 0, 20)]));

    [Fact]
    public void EnginesAreNotAddedTogether_TheBusiestOneCounts() =>
        Assert.Equal(40, GpuLoadRules.BusiestPercent([Reading(1, "0x1", 0, 40), Reading(1, "0x1", 1, 35)]));

    [Fact]
    public void WithTwoCards_TheBusierOneIsShown() =>
        Assert.Equal(70, GpuLoadRules.BusiestPercent([Reading(1, "0x1", 0, 10), Reading(1, "0x2", 0, 70)]));

    [Fact]
    public void RoundingCanNotPushItOver100() =>
        Assert.Equal(100, GpuLoadRules.BusiestPercent([Reading(1, "0x1", 0, 80), Reading(2, "0x1", 0, 40)]));

    [Fact]
    public void NoEngines_IsNoReading()
    {
        Assert.Null(GpuLoadRules.BusiestPercent([]));
        Assert.Null(GpuLoadRules.BusiestPercent([new("something else", 5)]));
    }

    [Fact]
    public async Task TheSamplerShowsTheLatestReading_AndSaysSoWhenThereIsNone()
    {
        IReadOnlyList<GpuEngineReading>? next = [Reading(1, "0x1", 0, 42)];
        var sampler = new GpuLoadSampler(() => next);

        sampler.Sample();
        await sampler.Refreshing;
        Assert.Equal("42%", sampler.Sample().DisplayText);

        next = null;
        await sampler.Refreshing;
        sampler.Sample();
        await sampler.Refreshing;
        Assert.Equal("Not available", sampler.Sample().DisplayText);
    }

    [Fact]
    public async Task AFailingCounterRead_IsNotAvailable_NotACrash()
    {
        var sampler = new GpuLoadSampler(() => throw new InvalidOperationException("no such category"));

        sampler.Sample();
        await sampler.Refreshing;

        Assert.Equal("Not available", sampler.Sample().DisplayText);
    }
}
