using RoninVitals.Analyzer;
using RoninVitals.Analyzer.Tools;
using RoninVitals.Services;
using RoninVitals.ViewModels;
using static RoninVitals.Tests.TreeBuilder;

namespace RoninVitals.Tests;

public class AnalyzerAdditionPanelTests
{
    private const string Downloads = @"C:\Users\a\Downloads";

    private static DiskNode Scan() => Folder(@"C:\",
        Folder(@"C:\Users", Folder(@"C:\Users\a", Folder(Downloads, File($@"{Downloads}\setup.exe", 40), File($@"{Downloads}\a.zip", 30)))),
        Folder(@"C:\Apps", Folder(@"C:\Apps\Tool", File(@"C:\Apps\Tool\tool.bin", 20))),
        File(@"C:\disk.vmdk", 500));

    [Fact]
    public async Task CleanUpShowsEachViewAndKeepsItOnceOpened()
    {
        var panel = new CleanUpPanel(PanelTestKit.Context(Scan()) with { DownloadsFolder = Downloads });
        var windows = Assert.IsType<WindowsSpacePanel>(panel.CurrentPanel);

        panel.SelectedView = panel.Views[1];
        await panel.Loading;
        Assert.Equal(2, Assert.IsType<DownloadsPanel>(panel.CurrentPanel).Rows.Count);

        panel.SelectedView = panel.Views[2];
        await panel.Loading;
        Assert.Equal("disk.vmdk", Assert.Single(Assert.IsType<BigStoresPanel>(panel.CurrentPanel).Rows).Name);

        panel.SelectedView = panel.Views[0];
        Assert.Same(windows, panel.CurrentPanel);
    }

    [Fact]
    public async Task DownloadsFiltersByKindAndSaysWhenTheScanMissesTheFolder()
    {
        var panel = new DownloadsPanel(PanelTestKit.Context(Scan()) with { DownloadsFolder = Downloads });
        await panel.Loading;
        panel.SelectedKind = panel.KindChoices[1];
        await panel.Loading;
        Assert.Equal("setup.exe", Assert.Single(panel.Rows).Name);

        var elsewhere = new DownloadsPanel(PanelTestKit.Context(Folder(@"C:\Apps")) with { DownloadsFolder = Downloads });
        await elsewhere.Loading;
        Assert.Contains("does not include Downloads", elsewhere.SummaryText);
    }

    [Fact]
    public async Task ProgramsAreListedBiggestFirstWithUnknownSizesLastAndPickingOneFindsItsFolder()
    {
        DiskNode? selected = null;
        var panel = new ProgramsPanel(PanelTestKit.Context(Scan(), select: node => selected = node), () =>
        [
            new("Unknown", null, null),
            new("Tool", "Maker", "1.0") { EstimatedBytes = 2048, InstallFolder = @"C:\Apps\Tool\" },
            new("Part", null, null) { EstimatedBytes = 999999, IsSystemComponent = true },
        ]);
        await panel.Loading;

        Assert.Equal(["Tool", "Unknown"], panel.Rows.Select(row => row.Name));
        Assert.Equal("Size not given", panel.Rows[1].Amount);
        panel.SelectedRow = panel.Rows[0];
        Assert.Equal(@"C:\Apps\Tool", selected?.FullPath);
    }

    [Fact]
    public async Task MostFilesAndCoverageBuildTheirRows()
    {
        var most = new MostFilesPanel(PanelTestKit.Context(Scan()));
        await most.Loading;
        Assert.Equal("Downloads", most.Rows[0].Name);

        var locked = Folder(@"C:\locked");
        locked.WasUnreadable = true;
        var coverage = new ScanCoveragePanel(PanelTestKit.Context(Folder(@"C:\", locked)));
        await coverage.Loading;
        Assert.Equal("Not read", Assert.Single(coverage.Rows).Amount);
        Assert.Contains("could not be read", coverage.SummaryText);
    }

    [Fact]
    public void TheWebReportEncodesNamesAndLoadsNothing()
    {
        var page = ScanReportHtml.Build(Folder(@"C:\", File("C:\\<script>&.txt", 5)), DateTimeOffset.UnixEpoch);

        Assert.DoesNotContain("<script", page);
        Assert.Contains("&lt;script&gt;&amp;.txt", page);
        Assert.Contains("default-src 'none'", page);
        Assert.DoesNotContain("http://", page);
        Assert.DoesNotContain("https://", page);
    }

    [Fact]
    public void TheTreemapOpensFoldersGoesBackUpAndPointsAtTheTree()
    {
        DiskNode? selected = null;
        var scan = Scan();
        var treemap = new TreemapViewModel(node => selected = node);
        treemap.Resize(400, 300);
        treemap.Show(scan);

        Assert.Equal("disk.vmdk", treemap.Boxes[0].Name);
        Assert.False(treemap.UpCommand.CanExecute(null));

        var users = treemap.Boxes.Single(box => box.Name == "Users");
        treemap.SelectedBox = users;
        Assert.Same(users.Node, selected);

        treemap.OpenCommand.Execute(users);
        Assert.Equal("a", Assert.Single(treemap.Boxes).Name);
        treemap.UpCommand.Execute(null);
        Assert.Same(scan, treemap.Folder);
    }

    [Fact]
    public void ItemsPastTheTreemapsLimitShareOneBoxSoTheOthersKeepTheirTrueSize()
    {
        var files = Enumerable.Range(0, TreemapLayout.MaxTiles + 100).Select(index => File($@"C:\{index}", 10)).ToArray();

        var tiles = TreemapLayout.Compute(Folder(@"C:\", files), 1000, 1000);

        var rest = Assert.Single(tiles, tile => tile.IsRest);
        Assert.Equal(101 * 10, rest.Node.SizeBytes);
        Assert.Equal(TreemapLayout.MaxTiles, tiles.Count);
    }
}
