using RoninVitals.Analyzer;

namespace RoninVitals.Tests;

public class AnalyzerToolCatalogTests
{
    [Fact]
    public void EveryToolHasAnIdATitleADescriptionAndAnIcon()
    {
        Assert.All(AnalyzerToolCatalog.All, tool =>
        {
            Assert.False(string.IsNullOrWhiteSpace(tool.Id), "a tool has no id");
            Assert.False(string.IsNullOrWhiteSpace(tool.Title), $"{tool.Id} has no title");
            Assert.False(string.IsNullOrWhiteSpace(tool.Description), $"{tool.Id} has no description");
            Assert.False(string.IsNullOrWhiteSpace(tool.IconPathData), $"{tool.Id} has no icon");
        });
    }

    [Fact]
    public void ToolIdsAreUnique() =>
        Assert.Equal(AnalyzerToolCatalog.All.Count, AnalyzerToolCatalog.All.Select(tool => tool.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());

    [Fact]
    public void AToolReadsAsItsTitle() =>
        Assert.Equal("Largest files", new AnalyzerTool("big", "Largest files", "Lists the biggest files.", "M0,0", NeedsScan: true, _ => new object()).ToString());
}
