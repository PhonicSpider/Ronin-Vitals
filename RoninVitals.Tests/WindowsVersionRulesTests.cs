using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class WindowsVersionRulesTests
{
    private static readonly DateTime Today = new(2026, 12, 10);

    private static WindowsVersion Version(int build, string edition = "Core") => new(build, "25H2", edition, 8328);

    [Fact]
    public void Judge_ASupportedVersionIsAPassThatNamesTheEndMonth()
    {
        var result = WindowsVersionRules.Judge(Version(26200), Today);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("Windows 11 25H2 gets security updates until October 2027", result.ResultText);
    }

    [Theory]
    [InlineData("ServerStandard")]
    [InlineData("ServerDatacenter")]
    [InlineData("EnterpriseS")]
    [InlineData("IoTEnterpriseS")]
    public void Judge_ServerAndLongTermServicingEditionsAreNotJudgedByTheRegularDates(string edition)
    {
        var result = WindowsVersionRules.Judge(Version(26100, edition), Today);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("own support schedule", result.ResultText);
    }

    [Fact]
    public void BuildTables_AServerEditionShowsNoConsumerEndDate()
    {
        var table = Assert.Single(WindowsVersionRules.BuildTables(Version(26100, "ServerStandard"), Today));

        Assert.DoesNotContain(table.Rows, row => row.Cells[0] == "Security updates until");
        Assert.Contains(table.Rows, row => row.Cells[1] == "Follows its own support schedule");
    }

    [Fact]
    public void Judge_WindowsTenPastItsEndDateMentionsExtendedSecurityUpdates() =>
        Assert.Contains("Extended Security Updates", WindowsVersionRules.Judge(Version(19045, "Professional"), Today).ResultText);

    [Fact]
    public void Judge_WindowsElevenPastItsEndDateDoesNotMentionExtendedSecurityUpdates() =>
        Assert.DoesNotContain("Extended Security Updates", WindowsVersionRules.Judge(Version(26100, "Professional"), Today).ResultText);

    [Fact]
    public void Judge_AVersionPastItsEndDateIsBadAndSaysWhen()
    {
        var result = WindowsVersionRules.Judge(Version(26100), Today);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("Windows 11 24H2 stopped getting security updates in October 2026", result.ResultText);
    }

    [Fact]
    public void Judge_AVersionEndingWithinFourMonthsIsAWarning()
    {
        var result = WindowsVersionRules.Judge(Version(26100), new DateTime(2026, 8, 1));

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("stops getting security updates in October 2026", result.ResultText);
    }

    [Fact]
    public void Judge_BusinessAndEducationEditionsGetAnExtraYear()
    {
        Assert.Equal(CheckStatus.Bad, WindowsVersionRules.Judge(Version(26100, "Core"), Today).Status);
        Assert.Equal(CheckStatus.Pass, WindowsVersionRules.Judge(Version(26100, "Enterprise"), Today).Status);
        Assert.Equal(CheckStatus.Pass, WindowsVersionRules.Judge(Version(26100, "Education"), Today).Status);
    }

    [Fact]
    public void Judge_WindowsTenAfterItsEndDateIsBad() =>
        Assert.Equal(CheckStatus.Bad, WindowsVersionRules.Judge(Version(19045, "Professional"), Today).Status);

    [Fact]
    public void Judge_ABuildNewerThanTheListIsAPassWithNoDate()
    {
        var result = WindowsVersionRules.Judge(Version(WindowsVersionRules.NewestKnownBuild + 5000), Today);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("newer Windows", result.ResultText);
    }

    [Fact]
    public void Judge_ABuildOlderThanTheListIsBad() =>
        Assert.Equal(CheckStatus.Bad, WindowsVersionRules.Judge(Version(17763), Today).Status);

    [Theory]
    [InlineData("Enterprise", true)]
    [InlineData("EnterpriseS", true)]
    [InlineData("Education", true)]
    [InlineData("Professional", false)]
    [InlineData("Core", false)]
    public void IsBusinessOrEducation_RecognisesTheLongerSupportedEditions(string edition, bool expected) =>
        Assert.Equal(expected, WindowsVersionRules.IsBusinessOrEducation(edition));

    [Fact]
    public void BuildTables_ShowsTheVersionBuildAndStatus()
    {
        var table = Assert.Single(WindowsVersionRules.BuildTables(Version(26200), Today));

        Assert.Equal("Windows 11 25H2", table.Rows.Single(row => row.Cells[0] == "Windows version").Cells[1]);
        Assert.Equal("26200.8328", table.Rows.Single(row => row.Cells[0] == "Build").Cells[1]);
        Assert.Equal("Supported", table.Rows.Single(row => row.Cells[0] == "Status").Cells[1]);
    }

    [Fact]
    public void BuildTables_AnEndedVersionIsMarkedNotable()
    {
        var table = Assert.Single(WindowsVersionRules.BuildTables(Version(26100), Today));

        Assert.Equal("No longer supported", table.Rows.Single(row => row.Cells[0] == "Status").Cells[1]);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows.Single(row => row.Cells[0] == "Status").Emphasis);
    }

    [Fact]
    public void Describe_GivesTheRawBuildForTheTechnicianLine() =>
        Assert.Equal("Build 26200.8328, version 25H2, edition Core.", WindowsVersionRules.Describe(Version(26200)));
}
