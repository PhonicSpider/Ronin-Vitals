using RoninVitals.Analyzer;

namespace RoninVitals.Tests;

public class DiskAnalysisTests
{
    private static DiskNode File(string name, long size) => new() { Name = name, FullPath = @"C:\" + name, SizeBytes = size };

    private static DiskNode Folder(string name, params DiskNode[] children)
    {
        var folder = new DiskNode { Name = name, FullPath = @"C:\" + name, IsDirectory = true };
        foreach (var child in children)
        {
            child.Parent = folder;
            folder.Children.Add(child);
        }

        return folder;
    }

    [Fact]
    public void ExtensionsAreGroupedAndLargestTotalComesFirst()
    {
        var root = Folder("root", File("a.log", 100), File("b.log", 200), File("c.txt", 50), File("readme", 10));

        var stats = DiskAnalysis.ExtensionBreakdown(root);

        Assert.Equal(".log", stats[0].Extension);
        Assert.Equal(2, stats[0].FileCount);
        Assert.Equal(300, stats[0].TotalBytes);
        Assert.Contains(stats, stat => stat.Extension == ".txt" && stat.FileCount == 1 && stat.TotalBytes == 50);
        Assert.Contains(stats, stat => stat.Extension == "(no extension)" && stat.FileCount == 1);
    }

    [Fact]
    public void ExtensionsIgnoreCase()
    {
        var stats = DiskAnalysis.ExtensionBreakdown(Folder("root", File("A.LOG", 100), File("b.log", 100)));

        Assert.Equal(2, Assert.Single(stats).FileCount);
    }

    [Fact]
    public void ExtensionSizesReadInTheSameUnitsAsTheRestOfTheScreen() =>
        Assert.Equal("2 KB", DiskAnalysis.ExtensionBreakdown(Folder("root", File("a.bin", 2048)))[0].SizeDisplay);

    [Fact]
    public void OnlyFoldersWithNothingInThemAreEmpty()
    {
        var root = Folder("root", Folder("empty1"), Folder("hasFile", File("x.bin", 10)), Folder("empty2"));

        var empties = DiskAnalysis.FindEmptyFolders(root);

        Assert.Equal(["empty1", "empty2"], empties.Select(folder => folder.Name));
    }

    [Fact]
    public void AFolderHoldingOnlyAnEmptyFolderIsNotCountedAsEmpty()
    {
        var root = Folder("root", Folder("outer", Folder("inner")));

        Assert.Equal(["inner"], DiskAnalysis.FindEmptyFolders(root).Select(folder => folder.Name));
    }

    [Fact]
    public void EveryFileIsListedAndNoFolder()
    {
        var root = Folder("root", File("a", 1), Folder("sub", File("b", 2), File("c", 3)));

        var files = DiskAnalysis.EnumerateFiles(root).ToList();

        Assert.Equal(3, files.Count);
        Assert.All(files, file => Assert.False(file.IsDirectory));
    }

    [Fact]
    public void AVeryDeepTreeDoesNotOverflowTheStack()
    {
        var deepest = File("leaf.bin", 5);
        var node = Folder("level0", deepest);
        for (var depth = 1; depth < 20_000; depth++) node = Folder($"level{depth}", node);

        Assert.Single(DiskAnalysis.EnumerateFiles(node));
        Assert.Empty(DiskAnalysis.FindEmptyFolders(node));
        Assert.Single(DiskAnalysis.ExtensionBreakdown(node));
    }

    [Fact]
    public void ALinkOrAFolderThatCouldNotBeReadIsNeverCalledEmpty()
    {
        var link = new DiskNode { Name = "Application Data", FullPath = "root\\Application Data", IsDirectory = true, IsLink = true };
        var unreadable = new DiskNode { Name = "Locked", FullPath = "root\\Locked", IsDirectory = true, WasUnreadable = true };
        var root = Folder("root", link, unreadable, Folder("reallyEmpty"));

        Assert.Equal(["reallyEmpty"], DiskAnalysis.FindEmptyFolders(root).Select(folder => folder.Name));
    }
}
