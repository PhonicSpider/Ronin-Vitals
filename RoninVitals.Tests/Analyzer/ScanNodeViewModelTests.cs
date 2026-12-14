using RoninVitals.Analyzer;
using RoninVitals.ViewModels;

namespace RoninVitals.Tests;

public class ScanNodeViewModelTests
{
    private static DiskNode Folder(string name, params DiskNode[] children)
    {
        var folder = new DiskNode { Name = name, FullPath = @"C:\" + name, IsDirectory = true };
        foreach (var child in children)
        {
            child.Parent = folder;
            folder.Children.Add(child);
        }

        folder.SizeBytes = children.Sum(child => child.SizeBytes);
        return folder;
    }

    private static DiskNode File(string name, long bytes) => new() { Name = name, FullPath = @"C:\" + name, SizeBytes = bytes };

    [Fact]
    public void ChildrenComeBackLargestFirstThenByName()
    {
        var node = new ScanNodeViewModel(Folder("root", File("b.bin", 10), File("a.bin", 10), File("big.bin", 500)), parentBytes: 0);

        Assert.Equal(["big.bin", "a.bin", "b.bin"], node.Children.Select(child => child.Name));
    }

    [Fact]
    public void ChildrenAreOnlyBuiltTheFirstTimeTheyAreRead()
    {
        var node = new ScanNodeViewModel(Folder("root", File("a.bin", 1)), parentBytes: 0);

        var first = node.Children;

        Assert.Same(first, node.Children);
    }

    [Fact]
    public void AFolderReadsAsItsNameKindSizeAndShareOfItsParent()
    {
        var gigabytes = 1_073_741_824L;
        var downloads = Folder("Downloads", File("big.iso", 8 * gigabytes));

        var node = new ScanNodeViewModel(downloads, parentBytes: 64 * gigabytes);

        Assert.Equal("Downloads, folder, 8.0 GB, 13 percent of its parent", node.AutomationName);
        Assert.Equal(node.AutomationName, node.ToString());
    }

    [Fact]
    public void AFileSaysFileAndATopLevelNodeHasNoShare()
    {
        var file = new ScanNodeViewModel(File("a.bin", 2048), parentBytes: 4096);
        var top = new ScanNodeViewModel(Folder("C:"), parentBytes: 0);

        Assert.Equal("a.bin, file, 2 KB, 50 percent of its parent", file.AutomationName);
        Assert.Equal("C:, folder, 0 KB", top.AutomationName);
    }

    [Fact]
    public void AZeroSizeParentGivesNoShareAndNeverDividesByZero()
    {
        var node = new ScanNodeViewModel(File("a.bin", 0), parentBytes: 0);

        Assert.Equal(0, node.ShareFraction);
    }

    [Fact]
    public void ATinyShareReadsAsUnderOnePercent()
    {
        var node = new ScanNodeViewModel(File("tiny.bin", 1), parentBytes: 1_000_000);

        Assert.Equal("tiny.bin, file, 0 KB, under 1 percent of its parent", node.AutomationName);
    }
}
