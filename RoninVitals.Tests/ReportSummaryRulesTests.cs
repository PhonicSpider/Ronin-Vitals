using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class ReportSummaryRulesTests
{
    [Fact]
    public void ACleanRunSaysEverythingCameBackClear() =>
        Assert.Equal("Everything checked came back clear.", ReportSummaryRules.Verdict(totalChecks: 5, needLook: 0, notChecked: 0));

    [Fact]
    public void ACleanRunWithUnreadableChecksIsNotCalledAllClear()
    {
        var verdict = ReportSummaryRules.Verdict(totalChecks: 5, needLook: 0, notChecked: 2);

        Assert.Contains("2 checks could not be run", verdict);
        Assert.Contains("not a full all-clear", verdict);
        Assert.DoesNotContain("Everything", verdict);
    }

    [Fact]
    public void OneUnreadableCheckIsPutInTheSingular() =>
        Assert.Contains("1 check could not be run", ReportSummaryRules.Verdict(totalChecks: 5, needLook: 0, notChecked: 1));

    [Fact]
    public void FindingsAreStatedFirstAndUnreadableChecksAreAddedAfterThem()
    {
        var verdict = ReportSummaryRules.Verdict(totalChecks: 6, needLook: 2, notChecked: 1);

        Assert.StartsWith("2 of 6 checks need a look.", verdict);
        Assert.EndsWith("Also, 1 check could not be run.", verdict);
    }

    [Fact]
    public void NoChecksAtAllSaysSo() =>
        Assert.Equal("No checks were run.", ReportSummaryRules.Verdict(totalChecks: 0, needLook: 0, notChecked: 0));

    [Fact]
    public void ACardWithNothingWrongAndNothingMissedIsClear()
    {
        var summary = ReportSummaryRules.CardVerdict(issues: 0, notChecked: 0);

        Assert.False(summary.HasIssues);
        Assert.StartsWith("Everything checks out", summary.Text);
    }

    [Fact]
    public void ACardWithUnreadableChecksIsShownAsAWarningNotAsClear()
    {
        var summary = ReportSummaryRules.CardVerdict(issues: 0, notChecked: 3);

        Assert.True(summary.HasIssues);
        Assert.Contains("3 checks couldn't be run", summary.Text);
        Assert.DoesNotContain("Everything", summary.Text);
    }

    [Theory]
    [InlineData(1, "Found 1 thing worth fixing above.")]
    [InlineData(4, "Found 4 things worth fixing above.")]
    public void ACardWithFindingsCountsThem(int issues, string expected) =>
        Assert.Equal(expected, ReportSummaryRules.CardVerdict(issues, notChecked: 0).Text);

    [Fact]
    public void ACardWithFindingsAndUnreadableChecksMentionsBoth() =>
        Assert.Equal("Found 2 things worth fixing above. Also, 1 check couldn't be run.", ReportSummaryRules.CardVerdict(issues: 2, notChecked: 1).Text);

    [Fact]
    public void ANotCheckedResultIsNeverOfferedAFix()
    {
        var definition = new CheckDefinition { Label = "x", ScriptedStatus = CheckStatus.NotChecked, ResultText = "y", FixLabel = "Fix it" };
        var viewModel = new RoninVitals.ViewModels.CheckItemViewModel(definition);
        viewModel.Status = CheckStatus.NotChecked;
        viewModel.ShowResult = true;

        Assert.False(viewModel.ShowFixArea);
    }
}
