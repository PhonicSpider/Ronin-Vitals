using System.IO;
using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>Why PowerShell can't be used decides what the person is told to do, so each cause has its own answer.</summary>
public class PowerShellHostTests
{
    private static ToolResult Answered(string output) => new(0, output, "", TimedOut: false);

    [Theory]
    [InlineData(1260)]
    [InlineData(786)]
    [InlineData(5)]
    public void AStartThatPolicyRefuses_IsBlocked(int code) =>
        Assert.Equal(PowerShellTrouble.Blocked, PowerShellRules.Read(new ToolResult(-1, "", "refused", false) { StartError = code }).Trouble);

    [Fact]
    public void AMissingProgram_IsMissing() =>
        Assert.Equal(PowerShellTrouble.Missing, PowerShellRules.Read(new ToolResult(-1, "", "not found", false) { StartError = 2 }).Trouble);

    [Fact]
    public void ABlockMessage_IsBlocked() =>
        Assert.Equal(PowerShellTrouble.Blocked, PowerShellRules.Read(new ToolResult(1, "", "This program is blocked by group policy.", false)).Trouble);

    [Theory]
    [InlineData(1, "", false)]
    [InlineData(0, "nonsense", false)]
    [InlineData(-1, "", true)]
    public void AnErrorANonsenseAnswerOrNoAnswer_IsCrashing(int exit, string output, bool timedOut) =>
        Assert.Equal(PowerShellTrouble.Crashing, PowerShellRules.Read(new ToolResult(exit, output, "", timedOut)).Trouble);

    [Fact]
    public void ConstrainedLanguage_IsRestricted_AndFullIsFine()
    {
        Assert.Equal(PowerShellTrouble.Restricted, PowerShellRules.Read(Answered("5.1.26100.1|ConstrainedLanguage")).Trouble);
        var full = PowerShellRules.Read(Answered("5.1.26100.1|FullLanguage"));
        Assert.Equal(PowerShellTrouble.None, full.Trouble);
        Assert.Equal(new Version(5, 1, 26100, 1), full.Version);
    }

    [Fact]
    public void EachTroubleSaysSomethingDifferent()
    {
        var messages = Enum.GetValues<PowerShellTrouble>().Where(t => t != PowerShellTrouble.None).Select(PowerShellRules.Explain).ToList();

        Assert.Equal(messages.Count, messages.Distinct().Count());
        Assert.Contains("IT", PowerShellRules.Explain(PowerShellTrouble.Blocked));
        Assert.Contains("sfc", PowerShellRules.Explain(PowerShellTrouble.Missing));
    }

    private static readonly PowerShellProbe Good = new(PowerShellTrouble.None, new Version(5, 1));
    private static readonly PowerShellProbe Seven = new(PowerShellTrouble.None, new Version(7, 4));
    private static PowerShellProbe Bad(PowerShellTrouble trouble) => new(trouble, null);

    [Fact]
    public void WindowsPowerShellIsUsedWhenItWorks() =>
        Assert.True(PowerShellRules.Choose(Good, () => throw new InvalidOperationException("not asked")).IsWindowsPowerShell);

    [Fact]
    public void SevenStandsInWhenWindowsPowerShellDoesNot()
    {
        var host = PowerShellRules.Choose(Bad(PowerShellTrouble.Crashing), () => Seven);

        Assert.False(host.IsWindowsPowerShell);
        Assert.Equal(PowerShellTrouble.None, host.Trouble);
    }

    [Fact]
    public void WithNeither_TheReasonIsWindowsPowerShells()
    {
        var host = PowerShellRules.Choose(Bad(PowerShellTrouble.Blocked), () => Bad(PowerShellTrouble.Missing));

        Assert.Equal(PowerShellTrouble.Blocked, host.Trouble);
    }

    [Fact]
    public void ARestrictedHostIsStillTried_WhenNothingBetterExists()
    {
        var host = PowerShellRules.Choose(Bad(PowerShellTrouble.Restricted), () => Bad(PowerShellTrouble.Missing));

        Assert.True(host.CanRun);
        Assert.Equal(PowerShellTrouble.Restricted, host.Trouble);
    }

    [Fact]
    public void AScriptSaysWhatItNeeds_AndIsToldWhyItCannotRun()
    {
        var seven = new PowerShellHostChoice(false, new Version(7, 4), PowerShellTrouble.None) { WindowsPowerShellTrouble = PowerShellTrouble.Crashing };

        Assert.Null(PowerShellRules.Unmet(ScriptNeeds.Any, seven, 26100));
        Assert.Contains("5.1", PowerShellRules.Unmet(ScriptNeeds.WindowsPowerShellOnly, seven, 26100));
        Assert.Contains("build 22000", PowerShellRules.Unmet(new ScriptNeeds(MinWindowsBuild: 22000), seven, 19045));
    }

    [Fact]
    public async Task ACheckThatCouldNotRun_SaysNotCheckedAndWhy()
    {
        var item = new ViewModels.CheckItemViewModel(new CheckDefinition
        {
            Label = "x", ResultText = "", ScriptedStatus = CheckStatus.Pass,
            RealCheck = () =>
            {
                PowerShellTroubleNote.Add("PowerShell is blocked.");
                return new CheckResult(CheckStatus.NotChecked, "Couldn't read it.");
            },
        });

        await item.CompleteAsync();

        Assert.Equal("Not checked on this system. PowerShell is blocked.", item.ResultText);
    }
}

public class SavedFormatTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");

    public void Dispose() => File.Delete(_file);

    [Fact]
    public void SettingsFromANewerVersion_AreLeftAlone()
    {
        const string newer = "{\"Format\":2,\"LastShown\":\"9.0.0\"}";
        File.WriteAllText(_file, newer);
        var store = new WhatsNewStore(_file);

        Assert.Null(store.LastShown());
        Assert.False(store.MarkShown(new Version(0, 5, 0)));
        Assert.Equal(newer, File.ReadAllText(_file));
    }

    [Fact]
    public void ALogWithNewerEntries_IsNotTrimmed()
    {
        var lines = new[] { "{\"Format\":2,\"Something\":1}", "{\"Timestamp\":\"2026-12-23T10:00:00+00:00\",\"Description\":\"a\",\"Note\":\"\"}",
            "{\"Timestamp\":\"2026-12-23T11:00:00+00:00\",\"Description\":\"b\",\"Note\":\"\"}" };
        File.WriteAllLines(_file, lines);

        var entries = new ActionLogStore(_file, maxEntriesKept: 1).LoadRecent();

        Assert.Single(entries);
        Assert.Equal(3, File.ReadAllLines(_file).Length);
    }
}

public class OlderCopyTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("0.5.0")]
    [InlineData("0.4.3")]
    public void TheSameOrANewerCopyStarts(string? recorded) => Assert.Null(InstalledVersion.Refusal(recorded, "0.5.0"));

    [Fact]
    public void AnOlderCopyThanWasInstalled_IsRefusedWithBothNumbers()
    {
        var refusal = InstalledVersion.Refusal("0.6.0\r\n", "0.5.0");

        Assert.Contains("0.6.0", refusal);
        Assert.Contains("0.5.0", refusal);
    }

    [Fact]
    public void ARecordThatCannotBeRead_IsRefused() => Assert.NotNull(InstalledVersion.Refusal("abc", "0.5.0"));
}
