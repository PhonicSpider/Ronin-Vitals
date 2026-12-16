using RoninVitals.Analyzer;
using RoninVitals.Analyzer.Tools;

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

    [Fact]
    public void TheFirstBatchOfToolsIsOfferedInTheAgreedOrder() =>
        Assert.Equal(["Largest files", "Old and unused", "File types", "Windows space", "Duplicates", "Export"], AnalyzerToolCatalog.All.Select(tool => tool.Title));

    [Fact]
    public void EveryToolWorksOnAFinishedScanSoNoneOpensWithoutOne() =>
        Assert.All(AnalyzerToolCatalog.All, tool => Assert.True(tool.NeedsScan, $"{tool.Id} should need a scan"));

    [Fact]
    public async Task EveryToolBuildsItsOwnKindOfPanelFromAScan()
    {
        var scan = TreeBuilder.Folder(@"C:", TreeBuilder.File(@"C:.bin", 10));
        var expected = new Dictionary<string, Type>
        {
            ["largest-files"] = typeof(LargestFilesPanel), ["old-and-unused"] = typeof(OldAndUnusedPanel), ["file-types"] = typeof(FileTypesPanel),
            ["windows-space"] = typeof(WindowsSpacePanel), ["duplicates"] = typeof(DuplicatesPanel), ["export"] = typeof(ExportPanel),
        };

        foreach (var tool in AnalyzerToolCatalog.All)
        {
            var panel = tool.CreatePanel(PanelTestKit.Context(scan));
            Assert.IsType(expected[tool.Id], panel);
            await ((AnalyzerPanelBase)panel).Loading;
        }
    }

    [Fact]
    public void EveryToolsDescriptionIsPlainWordsWithoutDashes() =>
        Assert.All(AnalyzerToolCatalog.All, tool => Assert.DoesNotContain('\u2014', tool.Description));
}
