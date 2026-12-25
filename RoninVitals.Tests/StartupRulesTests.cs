using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.Tests;

public class StartupRulesTests
{
    private static StartupEntry On(string name, StartupSource source = StartupSource.CurrentUserRun) => new(name, source, IsDisabled: false);
    private static StartupEntry Off(string name, StartupSource source = StartupSource.CurrentUserRun) => new(name, source, IsDisabled: true);

    private static IReadOnlyList<StartupEntry> ManyOn(int count) =>
        Enumerable.Range(1, count).Select(number => On($"Program {number}")).ToList();

    [Theory]
    [InlineData(0, CheckStatus.Pass)]
    [InlineData(5, CheckStatus.Pass)]
    [InlineData(6, CheckStatus.Warn)]
    [InlineData(10, CheckStatus.Warn)]
    [InlineData(11, CheckStatus.Warn)]
    public void TheStatus_FollowsHowManyProgramsAreSwitchedOn(int count, CheckStatus expected) =>
        Assert.Equal(expected, StartupRules.Judge(ManyOn(count)).Status);

    [Fact]
    public void ProgramsSwitchedOffInTaskManager_AreNotCounted()
    {
        List<StartupEntry> entries = [On("A"), On("B"), .. Enumerable.Range(1, 15).Select(number => Off($"Off {number}"))];

        var result = StartupRules.Judge(entries);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("2 programs", result.ResultText);
    }

    [Fact]
    public void TheResult_SaysHowManyAreAlreadySwitchedOff()
    {
        var result = StartupRules.Judge([On("A"), Off("B"), Off("C")]);

        Assert.Contains("1 program", result.ResultText);
        Assert.Contains("already switched off 2", result.ResultText);
    }

    [Fact]
    public void ADetailForTechnicians_ListsEveryNameUnderOnOrOff()
    {
        var detail = StartupRules.Describe([On("Discord"), Off("Steam", StartupSource.AllUsersRun32Bit)]);

        Assert.Contains("On (1): Discord", detail);
        Assert.Contains("Off (1): Steam", detail);
    }

    [Theory]
    [InlineData(new byte[] { 0x02, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 0x06, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 0x03, 0, 0, 0 }, true)]
    [InlineData(new byte[] { 0x07, 0, 0, 0 }, true)]
    [InlineData(new byte[0], false)]
    public void TaskManagersApprovalValue_SaysWhetherTheEntryIsDisabled(byte[] approval, bool expected) =>
        Assert.Equal(expected, StartupRules.IsDisabledByUser(approval));

    [Fact]
    public void AnEntryWithNoApprovalValue_CountsAsOn() =>
        Assert.False(StartupRules.IsDisabledByUser(null));

    [Theory]
    [InlineData("Discord.lnk", true)]
    [InlineData("Tool.URL", true)]
    [InlineData("desktop.ini", false)]
    [InlineData("DESKTOP.INI", false)]
    public void OnlyRealShortcuts_CountAsStartupPrograms(string fileName, bool expected) =>
        Assert.Equal(expected, StartupRules.IsStartupFile(fileName));
}
