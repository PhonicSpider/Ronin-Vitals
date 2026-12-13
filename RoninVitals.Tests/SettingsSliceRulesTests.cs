using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class ActivationRulesTests
{
    private static ActivationState State(int status, long graceMinutes = 0, string channel = "OEM:DM") =>
        new(status, "Windows(R), Professional edition", channel, graceMinutes);

    [Fact]
    public void Judge_AnActivatedWindowsIsAPassThatNamesTheLicenceType()
    {
        var result = ActivationRules.Judge(State(1));

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("licence supplied with the PC", result.ResultText);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    public void Judge_AGracePeriodIsAWarningThatCountsTheDaysLeft(int status)
    {
        var result = ActivationRules.Judge(State(status, graceMinutes: 5 * 1440));

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("5 days left", result.ResultText);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(5)]
    public void Judge_NotActivatedOrNotGenuineIsBad(int status) =>
        Assert.Equal(CheckStatus.Bad, ActivationRules.Judge(State(status)).Status);

    [Fact]
    public void Judge_NoLicenceRecordIsNotChecked() =>
        Assert.Equal(CheckStatus.NotChecked, ActivationRules.Judge(null).Status);

    [Fact]
    public void Judge_AnUnknownStatusIsAWarning() =>
        Assert.Equal(CheckStatus.Warn, ActivationRules.Judge(State(99)).Status);

    [Theory]
    [InlineData("OEM:DM", "licence supplied with the PC")]
    [InlineData("Retail", "bought separately")]
    [InlineData("Volume:GVLK", "company or school licence")]
    [InlineData("", "licence type not reported")]
    [InlineData("Something:Else", "Something:Else")]
    public void DescribeChannel_PutsTheLicenceTypeInPlainWords(string channel, string expected) =>
        Assert.Equal(expected, ActivationRules.DescribeChannel(channel));

    [Fact]
    public void BuildTables_AnUnactivatedWindowsIsMarkedAndShowsTheTimeLeft()
    {
        var table = Assert.Single(ActivationRules.BuildTables(State(2, graceMinutes: 3 * 1440)));

        Assert.Equal(ReportRowEmphasis.Notable, table.Rows.Single(row => row.Cells[0] == "Activation").Emphasis);
        Assert.Equal("3 days", table.Rows.Single(row => row.Cells[0] == "Time left before limits").Cells[1]);
        Assert.Empty(ActivationRules.BuildTables(null));
    }
}

public class ManagementRulesTests
{
    [Theory]
    [InlineData("Deploy Authority", false)]
    [InlineData("cloud authority", false)]
    [InlineData("Local Authority", false)]
    [InlineData("MS DM Server", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsRealEnrolmentProvider_IgnoresWindowsOwnEntries(string? providerId, bool expected) =>
        Assert.Equal(expected, ManagementRules.IsRealEnrolmentProvider(providerId));

    [Fact]
    public void Judge_NothingManagingThePcIsAPass() =>
        Assert.Equal(CheckStatus.Pass, ManagementRules.Judge(new ManagementState(false, null, false, false)).Status);

    [Fact]
    public void Judge_SignedInWorkAccountsAloneAreAPassThatSaysSo()
    {
        var result = ManagementRules.Judge(new ManagementState(false, null, false, false, RegisteredWorkAccounts: 2));

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("2 work or school accounts are signed in", result.ResultText);
    }

    [Fact]
    public void BuildTables_SignedInAccountsAreCountedButNotMarkedAsManagement()
    {
        var table = Assert.Single(ManagementRules.BuildTables(new ManagementState(false, null, false, false, RegisteredWorkAccounts: 2)));

        Assert.Equal("2", table.Rows[3].Cells[1]);
        Assert.Equal(ReportRowEmphasis.Muted, table.Rows[3].Emphasis);
    }

    [Fact]
    public void Judge_ADomainIsAWarningThatNamesTheDomainAndHowToRemoveIt()
    {
        var result = ManagementRules.Judge(new ManagementState(true, "corp.example", false, false));

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("corp.example", result.ResultText);
        Assert.Contains("Access work or school", result.ResultText);
    }

    [Fact]
    public void Judge_SeveralWaysAreAllNamed()
    {
        var result = ManagementRules.Judge(new ManagementState(false, null, true, true));

        Assert.Contains("work or school account", result.ResultText);
        Assert.Contains("device management", result.ResultText);
    }

    [Fact]
    public void BuildTables_MarksOnlyTheWaysThatApply()
    {
        var table = Assert.Single(ManagementRules.BuildTables(new ManagementState(false, null, true, false)));

        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[1].Emphasis);
        Assert.Equal("Yes", table.Rows[1].Cells[1]);
    }
}

public class TweakToolRulesTests
{
    private static InstalledProgram Program(string name, string? publisher = null) => new(name, publisher, "1.0");

    [Fact]
    public void Find_RecognisesTheKnownToolsWhateverTheVersionInTheName()
    {
        var tools = TweakToolRules.Find([Program("CCleaner 6.21", "Piriform"), Program("O&O ShutUp10++"), Program("Microsoft Edge")]);

        Assert.Equal(["CCleaner 6.21", "O&O ShutUp10++"], tools.Select(tool => tool.ProgramName));
        Assert.Equal("Piriform", tools[0].Publisher);
    }

    [Fact]
    public void Find_ListsAProgramOnceEvenIfItIsInSeveralPlaces() =>
        Assert.Single(TweakToolRules.Find([Program("CCleaner"), Program("ccleaner")]));

    [Fact]
    public void Judge_NothingFoundIsAPass() =>
        Assert.Equal(CheckStatus.Pass, TweakToolRules.Judge([]).Status);

    [Fact]
    public void Judge_AFoundToolIsAWarningThatNamesIt()
    {
        var result = TweakToolRules.Judge(TweakToolRules.Find([Program("Wise Care 365")]));

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("Wise Care 365 is installed", result.ResultText);
    }

    [Fact]
    public void BuildTables_ShowsWhatEachToolCanChange()
    {
        var table = Assert.Single(TweakToolRules.BuildTables(TweakToolRules.Find([Program("Winaero Tweaker")])));

        Assert.Equal("not listed", table.Rows[0].Cells[1]);
        Assert.Contains("registry", table.Rows[0].Cells[2]);
        Assert.Empty(TweakToolRules.BuildTables([]));
    }
}

public class ShellAppRulesTests
{
    [Fact]
    public void ExpectedPackages_WindowsElevenAddsItsOwnShellPackage()
    {
        Assert.Equal(4, ShellAppRules.ExpectedPackages(26200).Count);
        Assert.Equal(3, ShellAppRules.ExpectedPackages(19045).Count);
    }

    [Fact]
    public void ParsePackageLine_ReadsNameStatusAndVersion()
    {
        var package = ShellAppRules.ParsePackageLine("windows.immersivecontrolpanel|Ok|10.0.8.1000\r");

        Assert.Equal(new InstalledPackage("windows.immersivecontrolpanel", "Ok", "10.0.8.1000"), package);
        Assert.Null(ShellAppRules.ParsePackageLine("garbage"));
        Assert.Null(ShellAppRules.ParsePackageLine("|Ok|1"));
    }

    private static IReadOnlyList<InstalledPackage> AllHealthy(int build) =>
        ShellAppRules.ExpectedPackages(build).Select(package => new InstalledPackage(package.PackageName, "Ok", "1.0")).ToList();

    [Fact]
    public void Judge_AllHealthyIsAPassThatCountsWhatWasChecked()
    {
        var result = ShellAppRules.Judge(ShellAppRules.ExpectedPackages(26200), AllHealthy(26200));

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("4 checked", result.ResultText);
    }

    [Fact]
    public void Judge_AMissingPackageIsBadAndSaysWhatItDraws()
    {
        var installed = AllHealthy(26200).Where(package => package.PackageName != "Microsoft.Windows.StartMenuExperienceHost").ToList();

        var result = ShellAppRules.Judge(ShellAppRules.ExpectedPackages(26200), installed);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("Start Menu Experience Host is missing", result.ResultText);
        Assert.Contains("the Start menu", result.ResultText);
    }

    [Fact]
    public void Judge_ADamagedPackageIsBad()
    {
        var installed = AllHealthy(26200).Select(package => package.PackageName == "windows.immersivecontrolpanel" ? package with { Status = "NeedsRemediation" } : package).ToList();

        var result = ShellAppRules.Judge(ShellAppRules.ExpectedPackages(26200), installed);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("Settings is damaged", result.ResultText);
    }

    [Fact]
    public void BuildTables_MarksTheMissingAndTheDamagedAndNotTheHealthy()
    {
        var installed = AllHealthy(19045).Where(package => package.PackageName != "Microsoft.Windows.ShellExperienceHost").ToList();

        var table = Assert.Single(ShellAppRules.BuildTables(ShellAppRules.ExpectedPackages(19045), installed));

        Assert.Equal("Missing", table.Rows[0].Cells[2]);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[1].Emphasis);
    }
}

public class IntegrityTablesTests
{
    [Fact]
    public void BuildProfileTables_GroupsByEventWithACountAndTheLatestTime()
    {
        var events = new[]
        {
            new ProfileEvent(1511, new DateTime(2026, 12, 1, 8, 0, 0)),
            new ProfileEvent(1511, new DateTime(2026, 12, 5, 9, 30, 0)),
            new ProfileEvent(1500, new DateTime(2026, 12, 2, 7, 0, 0)),
        };

        var table = Assert.Single(IntegrityRules.BuildProfileTables(events));

        Assert.Equal("Event 1511", table.Rows[0].Cells[0]);
        Assert.Contains("temporary", table.Rows[0].Cells[1]);
        Assert.Equal("2", table.Rows[0].Cells[2]);
        Assert.Equal("5 Dec 2026, 09:30", table.Rows[0].Cells[3]);
        Assert.Contains("problem loading or saving", table.Rows[1].Cells[1]);
        Assert.Empty(IntegrityRules.BuildProfileTables([]));
    }

    [Fact]
    public void BuildPolicyTables_ShowsOnlyWindowsAreasWithTheirValues()
    {
        var values = new[]
        {
            new PolicyValue("Windows", "WindowsUpdate\\AU", "NoAutoUpdate", "1"),
            new PolicyValue("Windows Defender", "", "DisableAntiSpyware", "0"),
            new PolicyValue("Edge", "", "HomepageLocation", "https://example.com"),
        };

        var table = Assert.Single(IntegrityRules.BuildPolicyTables(values));

        Assert.Equal(2, table.Rows.Count);
        Assert.Equal("Windows", table.Rows[0].Cells[0]);
        Assert.Equal("(top level)", table.Rows[1].Cells[1]);
        Assert.False(table.StartsCollapsed);
    }

    [Fact]
    public void BuildPolicyTables_ALongListIsCappedAndFoldedAway()
    {
        var values = Enumerable.Range(1, 55).Select(number => new PolicyValue("Windows", "Section", $"Setting{number:00}", "1")).ToList();

        var table = Assert.Single(IntegrityRules.BuildPolicyTables(values));

        Assert.Equal(40, table.Rows.Count);
        Assert.True(table.StartsCollapsed);
        Assert.Contains("first 40 of 55", table.Note);
        Assert.Empty(IntegrityRules.BuildPolicyTables([new PolicyValue("Edge", "", "x", "1")]));
    }
}
