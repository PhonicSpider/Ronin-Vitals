using RoninVitals.Models;
using RoninVitals.Services;
using static RoninVitals.Services.WebAccessRules;

namespace RoninVitals.Tests;

/// <summary>The report tables behind the "a website or game won't load" card.</summary>
public class WebAccessTablesTests
{
    private static SiteResult Site(string name, SiteOutcome outcome = SiteOutcome.Loaded, long milliseconds = 120) =>
        new(name, "General", outcome, milliseconds, string.Empty);

    [Fact]
    public void BuildSiteTables_ListsEverySiteAndHighlightsTheOnesThatFailed()
    {
        var table = Assert.Single(BuildSiteTables([Site("Google"), Site("Steam", SiteOutcome.TimedOut, 8000), Site("Epic", SiteOutcome.ServerError)]));

        Assert.Equal(["Google", "General", "Loaded", "120 ms"], table.Rows[0].Cells);
        Assert.Equal("No answer in time", table.Rows[1].Cells[2]);
        Assert.Equal("-", table.Rows[1].Cells[3]);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[1].Emphasis);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[2].Emphasis);
    }

    [Fact]
    public void BuildSiteTables_NothingTriedGivesNoTable() =>
        Assert.Empty(BuildSiteTables([]));

    [Theory]
    [InlineData(SiteOutcome.DnsFailed, "Name lookup failed")]
    [InlineData(SiteOutcome.TlsFailed, "Secure connection failed")]
    [InlineData(SiteOutcome.OtherFailure, "Couldn't connect")]
    public void DescribeOutcome_SaysWhatHappenedInPlainWords(SiteOutcome outcome, string expected) =>
        Assert.Equal(expected, DescribeOutcome(outcome));

    [Fact]
    public void BuildHostsTables_ShowsBlocksAndRedirectsDifferently()
    {
        var entries = new[] { new HostsEntry("0.0.0.0", "ads.example.com"), new HostsEntry("203.0.113.9", "store.example.com") };

        var table = Assert.Single(BuildHostsTables(entries, maxRows: 25));

        Assert.Equal(["ads.example.com", "Blocked"], table.Rows[0].Cells);
        Assert.Equal(["store.example.com", "Sent to 203.0.113.9"], table.Rows[1].Cells);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[1].Emphasis);
    }

    [Fact]
    public void BuildHostsTables_ALongListIsCutAndSaysSo()
    {
        var entries = Enumerable.Range(1, 40).Select(index => new HostsEntry("0.0.0.0", $"site{index}.example.com")).ToList();

        var table = Assert.Single(BuildHostsTables(entries, maxRows: 25));

        Assert.Equal(25, table.Rows.Count);
        Assert.Contains("first 25 of 40", table.Note);
    }

    [Fact]
    public void BuildHostsTables_NoEntriesGivesNoTable() =>
        Assert.Empty(BuildHostsTables([], maxRows: 25));
}
