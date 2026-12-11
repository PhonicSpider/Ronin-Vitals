using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class CrashTablesTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 18, 0, 0);

    private static CrashEvent Crash(string program, string module = "ntdll.dll", string code = "c0000005", int hoursAgo = 1, bool freeze = false) =>
        new(program, module, freeze, Now.AddHours(-hoursAgo), code);

    [Fact]
    public void BuildTables_OneRowPerProgramMostCrashesFirst()
    {
        var table = Assert.Single(CrashRules.BuildTables([Crash("a.exe"), Crash("b.exe"), Crash("b.exe", hoursAgo: 5)]));

        Assert.Equal(["Program", "Crashes", "Freezes", "File that failed", "What the error means", "Last happened"], table.Columns);
        Assert.Equal("b.exe", table.Rows[0].Cells[0]);
        Assert.Equal("2", table.Rows[0].Cells[1]);
        Assert.Equal("9 Dec 2026, 17:00", table.Rows[0].Cells[5]);
    }

    [Fact]
    public void BuildTables_CountsFreezesSeparatelyFromCrashes()
    {
        var table = Assert.Single(CrashRules.BuildTables([Crash("a.exe"), Crash("a.exe", freeze: true, code: "", module: "unknown")]));

        Assert.Equal("1", table.Rows[0].Cells[1]);
        Assert.Equal("1", table.Rows[0].Cells[2]);
    }

    [Fact]
    public void BuildTables_ARepeatOffenderIsMarkedNotable()
    {
        var rows = Assert.Single(CrashRules.BuildTables([Crash("a.exe"), Crash("a.exe"), Crash("a.exe"), Crash("b.exe")])).Rows;

        Assert.Equal(ReportRowEmphasis.Notable, rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Normal, rows[1].Emphasis);
    }

    [Fact]
    public void BuildTables_NothingToListMeansNoTable() =>
        Assert.Empty(CrashRules.BuildTables([]));

    [Fact]
    public void BuildTables_TheTitleNamesTheWindowItWasGiven() =>
        Assert.Contains("30 days", Assert.Single(CrashRules.BuildTables([Crash("a.exe")], CrashRules.ShellWindowDays)).Title);

    [Theory]
    [InlineData("c0000135", "runtime library")]
    [InlineData("C000007B", "32-bit")]
    [InlineData("c0000006", "failing drive")]
    public void DescribeCode_ExplainsACodeInPlainWords(string code, string expectedWords) =>
        Assert.Contains(expectedWords, CrashRules.DescribeCode(code));

    [Fact]
    public void DescribeCode_AnUnknownCodeIsShownAsIsAndNothingIsSaidForNoCode()
    {
        Assert.Equal("Error code c1234567", CrashRules.DescribeCode("c1234567"));
        Assert.Equal("Not recorded", CrashRules.DescribeCode(""));
        Assert.Equal("Not recorded", CrashRules.DescribeCode("unknown"));
    }

    [Fact]
    public void Summarize_AMissingLibraryCodeIsCalledOutInTheResult()
    {
        var result = CrashRules.Summarize([Crash("game.exe", code: "c0000135"), Crash("game.exe", code: "c0000135")]);

        Assert.Contains("runtime library", result.ResultText);
    }

    [Fact]
    public void Summarize_AGenericCodeAddsNothingToTheResult() =>
        Assert.DoesNotContain("memory", CrashRules.Summarize([Crash("game.exe", code: "c0000005")]).ResultText);

    [Fact]
    public void Summarize_AGraphicsFileTakesPrecedenceOverTheErrorCode() =>
        Assert.Contains("graphics driver", CrashRules.Summarize([Crash("game.exe", module: "nvwgf2umx.dll", code: "c0000135")]).ResultText);

    [Theory]
    [InlineData("explorer.exe", true)]
    [InlineData("SystemSettings.exe", true)]
    [InlineData("SEARCHHOST.EXE", true)]
    [InlineData("chrome.exe", false)]
    public void IsWindowsShellProgram_RecognisesTheDesktopAndSettingsPrograms(string program, bool expected) =>
        Assert.Equal(expected, CrashRules.IsWindowsShellProgram(program));

    [Fact]
    public void SummarizeWindowsShell_NoCrashesIsAPass() =>
        Assert.Equal(CheckStatus.Pass, CrashRules.SummarizeWindowsShell([]).Status);

    [Fact]
    public void SummarizeWindowsShell_RepeatedCrashesOfTheDesktopAreBadAndNamed()
    {
        var result = CrashRules.SummarizeWindowsShell([Crash("explorer.exe"), Crash("explorer.exe"), Crash("explorer.exe")]);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("explorer.exe", result.ResultText);
        Assert.Contains("3 times in the last 30 days", result.ResultText);
        Assert.Contains("(the desktop, taskbar and File Explorer)", result.ResultText);
    }

    [Fact]
    public void SummarizeWindowsShell_TheTextInputServiceIsNamedForWhatItIs() =>
        Assert.Contains("(the text input service", CrashRules.SummarizeWindowsShell([Crash("ctfmon.exe")]).ResultText);

    [Fact]
    public void SummarizeWindowsShell_OneCrashIsAWarning() =>
        Assert.Equal(CheckStatus.Warn, CrashRules.SummarizeWindowsShell([Crash("SystemSettings.exe")]).Status);

    [Fact]
    public void DescribeEvents_IncludesTheErrorCode() =>
        Assert.Contains("code c0000005", CrashRules.DescribeEvents([Crash("a.exe")]));
}
