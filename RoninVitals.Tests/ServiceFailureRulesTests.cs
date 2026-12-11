using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class ServiceFailureRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 19, 0, 0);

    private static ServiceFailure Failure(string name, int eventId = 7000, int hoursAgo = 1) => new(Now.AddHours(-hoursAgo), eventId, name);

    [Fact]
    public void ToFailures_ReadsTheServiceNameFromTheFirstField()
    {
        var failures = ServiceFailureRules.ToFailures(7000, Now, ["PRI-Driver", "%%2"]);

        Assert.Equal("PRI-Driver", Assert.Single(failures).Name);
    }

    [Fact]
    public void ToFailures_EventSevenThousandNineHasTheWaitTimeFirstAndTheServiceSecond()
    {
        var failures = ServiceFailureRules.ToFailures(7009, Now, ["90000", "GamingServices"]);

        Assert.Equal("GamingServices", Assert.Single(failures).Name);
    }

    [Fact]
    public void ToFailures_EventSevenThousandTwentySixNamesEveryDriverOnItsOwnLine()
    {
        var failures = ServiceFailureRules.ToFailures(7026, Now, ["\r\ndam\r\nwesp\r\n"]);

        Assert.Equal(["dam", "wesp"], failures.Select(failure => failure.Name));
    }

    [Fact]
    public void ToFailures_AnEntryWithNoNameIsKeptAsUnnamed() =>
        Assert.Equal("Unnamed service", Assert.Single(ServiceFailureRules.ToFailures(7000, Now, [])).Name);

    [Fact]
    public void ToFailures_IgnoresEventsItDoesNotKnow() =>
        Assert.Empty(ServiceFailureRules.ToFailures(1234, Now, ["x"]));

    [Fact]
    public void Judge_NoFailuresIsAPass() =>
        Assert.Equal(CheckStatus.Pass, ServiceFailureRules.Judge([]).Status);

    [Fact]
    public void Judge_NamesTheServiceThatFailedMostOften()
    {
        var result = ServiceFailureRules.Judge([Failure("Spooler"), Failure("PRI-Driver"), Failure("PRI-Driver"), Failure("pri-driver")]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("\"PRI-Driver\" (3 times)", result.ResultText);
        Assert.StartsWith("2 services and drivers", result.ResultText);
    }

    [Fact]
    public void Judge_ManyDifferentFailingServicesIsBad()
    {
        var failures = Enumerable.Range(1, ServiceFailureRules.ManyFailingServices).Select(number => Failure($"Service{number}")).ToList();

        Assert.Equal(CheckStatus.Bad, ServiceFailureRules.Judge(failures).Status);
    }

    [Fact]
    public void BuildTables_GroupsByNameWithTheLatestMeaningAndCount()
    {
        var failures = new[] { Failure("Maps", 7023, hoursAgo: 5), Failure("Maps", 7000, hoursAgo: 2), Failure("Spooler", 7031) };

        var table = Assert.Single(ServiceFailureRules.BuildTables(failures));

        Assert.Equal("Maps", table.Rows[0].Cells[0]);
        Assert.Equal("Failed to start", table.Rows[0].Cells[1]);
        Assert.Equal("2", table.Rows[0].Cells[2]);
        Assert.Equal("Stopped unexpectedly", table.Rows[1].Cells[1]);
    }

    [Fact]
    public void BuildTables_AServiceThatKeepsFailingIsMarkedNotable()
    {
        var failures = Enumerable.Range(1, 5).Select(_ => Failure("PRI-Driver")).Append(Failure("Spooler")).ToList();

        var rows = Assert.Single(ServiceFailureRules.BuildTables(failures)).Rows;

        Assert.Equal(ReportRowEmphasis.Notable, rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Normal, rows[1].Emphasis);
    }

    [Fact]
    public void BuildQuery_CoversTheServiceControlManagerEvents()
    {
        var query = ServiceFailureRules.BuildQuery();

        Assert.Contains("Service Control Manager", query);
        Assert.Contains("EventID=7026", query);
    }
}
