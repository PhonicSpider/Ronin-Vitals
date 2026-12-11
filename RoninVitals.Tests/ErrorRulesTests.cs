using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class ErrorRulesTests
{
    private static List<LoggedError> Repeat(string source, int id, int count) =>
        Enumerable.Repeat(new LoggedError(source, id), count).ToList();

    [Fact]
    public void NoErrors_IsAPass() =>
        Assert.Equal(CheckStatus.Pass, ErrorRules.SummarizeSystemErrors([]).Status);

    [Fact]
    public void RoutineDistributedComNoiseAloneIsAPass_AndSaysItWasSetAside()
    {
        var result = ErrorRules.SummarizeSystemErrors(Repeat("Microsoft-Windows-DistributedCOM", 10016, 40));

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("40 routine messages were set aside", result.ResultText);
    }

    [Fact]
    public void RealErrorsAreCountedAndTheTopSourceIsNamed()
    {
        var errors = Repeat("Service Control Manager", 7000, 7).Concat(Repeat("ctxapdriver", 52, 2)).Concat(Repeat("Microsoft-Windows-DistributedCOM", 10010, 30)).ToList();

        var result = ErrorRules.SummarizeSystemErrors(errors);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("9 system errors", result.ResultText);
        Assert.Contains("Service Control Manager (event 7000: a service failed to start)", result.ResultText);
    }

    [Theory]
    [InlineData(10, CheckStatus.Warn)]
    [InlineData(11, CheckStatus.Bad)]
    public void MoreThanTenRealErrorsIsAProblem(int count, CheckStatus expected) =>
        Assert.Equal(expected, ErrorRules.SummarizeSystemErrors(Repeat("SomeDriver", 1, count)).Status);

    [Fact]
    public void DescribeSources_ListsTheBiggestFirstAndMarksRoutineOnes()
    {
        var detail = ErrorRules.DescribeSources(Repeat("A", 1, 2).Concat(Repeat("Microsoft-Windows-DistributedCOM", 10016, 5)).ToList());

        Assert.Equal("Microsoft-Windows-DistributedCOM 10016 x5 (routine); A 1 x2", detail);
    }
}

public class ErrorTablesTests
{
    [Fact]
    public void BuildTables_GroupsBySourceAndEventMostOftenFirstAndMutesRoutineNoise()
    {
        var errors = new List<LoggedError>();
        errors.AddRange(Enumerable.Repeat(new LoggedError("Microsoft-Windows-DistributedCOM", 10016), 9));
        errors.AddRange(Enumerable.Repeat(new LoggedError("Service Control Manager", 7000), 6));
        errors.Add(new LoggedError("Some Vendor", 1));

        var table = Assert.Single(ErrorRules.BuildTables(errors));

        Assert.Equal("Microsoft-Windows-DistributedCOM", table.Rows[0].Cells[0]);
        Assert.Equal(ReportRowEmphasis.Muted, table.Rows[0].Emphasis);
        Assert.Equal("A service failed to start", table.Rows[1].Cells[2]);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[1].Emphasis);
        Assert.StartsWith("Not one Vitals can explain", table.Rows[2].Cells[2]);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[2].Emphasis);
    }

    [Theory]
    [InlineData("disk", 11, "A drive's controller reported an error")]
    [InlineData("EventLog", 6008, "The last shutdown wasn't a clean one")]
    [InlineData("Service Control Manager", 7031, "A service crashed")]
    public void DescribeError_KnowsTheCommonOnes(string source, int eventId, string expected) =>
        Assert.Equal(expected, ErrorRules.DescribeError(source, eventId));

    [Fact]
    public void DescribeError_AnUnknownEventIsNull() =>
        Assert.Null(ErrorRules.DescribeError("Something", 99999));

    [Fact]
    public void BuildTables_NoErrorsMeansNoTable() =>
        Assert.Empty(ErrorRules.BuildTables([]));
}
