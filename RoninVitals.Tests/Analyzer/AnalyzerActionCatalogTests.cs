using RoninVitals.Analyzer;

namespace RoninVitals.Tests;

public class AnalyzerActionCatalogTests
{
    [Fact]
    public void EveryActionHasAnIdATitleADescriptionAndAnIcon() =>
        Assert.All(AnalyzerActionCatalog.All, action =>
        {
            Assert.False(string.IsNullOrWhiteSpace(action.Id), "an action has no id");
            Assert.False(string.IsNullOrWhiteSpace(action.Title), $"{action.Id} has no title");
            Assert.False(string.IsNullOrWhiteSpace(action.Description), $"{action.Id} has no description");
            Assert.False(string.IsNullOrWhiteSpace(action.IconPathData), $"{action.Id} has no icon");
            Assert.DoesNotContain('\u2014', action.Description);
        });

    [Fact]
    public void ActionIdsAreUnique() =>
        Assert.Equal(AnalyzerActionCatalog.All.Count, AnalyzerActionCatalog.All.Select(action => action.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());

    [Fact]
    public void TheActionsAreOfferedInTheAgreedOrderAndOnlyTheViewSwitchesAreToggles()
    {
        Assert.Equal(["Copy path", "Show in Explorer", "Sort by name", "Empty folders", "Collapse all", "Show duplicates", "Treemap"], AnalyzerActionCatalog.All.Select(action => action.Title));
        Assert.Equal(["sort-by-name", "empty-folders", "treemap"], AnalyzerActionCatalog.All.Where(action => action.IsToggle).Select(action => action.Id));
    }

    [Fact]
    public void OnlyCopyPathAndShowInExplorerNeedAPickedRow() =>
        Assert.Equal(["copy-path", "show-in-explorer"], AnalyzerActionCatalog.All.Where(action => action.Needs == AnalyzerActionNeeds.Selection).Select(action => action.Id));
}
