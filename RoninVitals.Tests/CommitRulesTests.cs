using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class CommitRulesTests
{
    private const long Gigabyte = 1_073_741_824;
    private const long Megabyte = 1_048_576;

    /// <summary>A 16 GB PC with a 16 GB page file, so Windows can promise out 32 GB.</summary>
    private static MemoryCommitment Commitment(double committedGigabytes = 8, long nonpagedPoolBytes = 400 * Megabyte, long limitBytes = 32 * Gigabyte) =>
        new((long)(committedGigabytes * Gigabyte), limitBytes, 12 * Gigabyte, 16 * Gigabyte, nonpagedPoolBytes, 300 * Megabyte, 2 * Gigabyte, 90_000, 220, 3_400);

    [Fact]
    public void CommitShare_IsTheCommittedMemoryOverTheLimit() =>
        Assert.Equal(0.25, Commitment().CommitShare, precision: 3);

    [Fact]
    public void PageFileBytes_IsWhatTheLimitHasBeyondTheFittedMemory() =>
        Assert.Equal(16 * Gigabyte, Commitment().PageFileBytes);

    [Fact]
    public void Judge_PlentyOfRoomIsAPass() =>
        Assert.Equal(CheckStatus.Pass, CommitRules.Judge(Commitment()).Status);

    [Theory]
    [InlineData(25.5, CheckStatus.Pass)]
    [InlineData(25.7, CheckStatus.Warn)]
    [InlineData(28.9, CheckStatus.Bad)]
    public void Judge_EightyAndNinetyPercentOfTheLimitAreTheLines(double committedGigabytes, CheckStatus expected) =>
        Assert.Equal(expected, CommitRules.Judge(Commitment(committedGigabytes)).Status);

    [Fact]
    public void Judge_ANearlyFullCommitmentSaysProgramsWillFail()
    {
        var result = CommitRules.Judge(Commitment(30));

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("30.0 GB of the 32.0 GB", result.ResultText);
        Assert.Contains("fail or close", result.ResultText);
    }

    [Fact]
    public void Judge_ALargeDriverPoolPointsAtALeakingDriver()
    {
        var result = CommitRules.Judge(Commitment(nonpagedPoolBytes: 3 * Gigabyte));

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("leaking", result.ResultText);
    }

    [Fact]
    public void Judge_NoPageFileIsAWarning()
    {
        var result = CommitRules.Judge(Commitment(limitBytes: 16 * Gigabyte));

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("no page file", result.ResultText);
    }

    [Fact]
    public void BuildTables_ListsEveryMeasureAndMarksAFullCommitment()
    {
        var table = Assert.Single(CommitRules.BuildTables(Commitment(30)));

        Assert.Equal("Promised out now", table.Rows.Single(row => row.Cells[0] == "Promised out now").Cells[0]);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows.Single(row => row.Cells[0] == "Promised out now").Emphasis);
        Assert.Equal("16.0 GB", table.Rows.Single(row => row.Cells[0] == "Page file").Cells[1]);
        Assert.Equal("400 MB", table.Rows.Single(row => row.Cells[0] == "Drivers' memory that can't leave RAM").Cells[1]);
    }

    [Fact]
    public void BuildTables_AMissingPageFileIsShownAsNone() =>
        Assert.Equal("None", Assert.Single(CommitRules.BuildTables(Commitment(limitBytes: 16 * Gigabyte))).Rows.Single(row => row.Cells[0] == "Page file").Cells[1]);

    [Fact]
    public void Describe_GivesTheRawFiguresForTheTechnicianLine()
    {
        var detail = CommitRules.Describe(Commitment());

        Assert.Contains("Committed 8.0 GB of 32.0 GB", detail);
        Assert.Contains("220 processes", detail);
    }
}
