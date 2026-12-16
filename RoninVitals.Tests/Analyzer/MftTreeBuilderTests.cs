using System.IO;
using RoninVitals.Analyzer;

namespace RoninVitals.Tests;

public class MftTreeBuilderTests
{
    private const string Volume = @"C:\";
    private const ulong VolumeRootRecord = 5;

    // The volume root's own record (5) is never in the list, as on a real volume.
    private static Dictionary<ulong, MftEntry> Volume1() => new()
    {
        [10] = new MftEntry(10, VolumeRootRecord, "Users", IsDirectory: true),
        [11] = new MftEntry(11, 10, "Alice", IsDirectory: true),
        [12] = new MftEntry(12, 11, "a.txt", IsDirectory: false),
        [13] = new MftEntry(13, VolumeRootRecord, "Windows", IsDirectory: true),
        [14] = new MftEntry(14, 13, "b.dll", IsDirectory: false),
    };

    private static List<string> AllPaths(DiskNode root)
    {
        var paths = new List<string>();
        var pending = new Stack<DiskNode>([root]);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            paths.Add(node.FullPath);
            foreach (var child in node.Children) pending.Push(child);
        }

        return paths;
    }

    [Fact]
    public void ScanningAFolderKeepsOnlyThatBranch()
    {
        var root = MftTreeBuilder.Build(Volume1(), Volume, @"C:\Users");

        var paths = AllPaths(root);
        Assert.Equal(@"C:\Users", root.FullPath);
        Assert.Contains(@"C:\Users\Alice\a.txt", paths);
        Assert.DoesNotContain(paths, path => path.Contains("Windows"));
    }

    [Fact]
    public void ScanningTheWholeDriveKeepsEverythingAndLinksParents()
    {
        var root = MftTreeBuilder.Build(Volume1(), Volume, @"C:\");

        var paths = AllPaths(root);
        Assert.Contains(@"C:\Users\Alice\a.txt", paths);
        Assert.Contains(@"C:\Windows\b.dll", paths);
        var file = FindByPath(root, @"C:\Windows\b.dll");
        Assert.False(file.IsDirectory);
        Assert.Equal("Windows", file.Parent!.Name);
    }

    [Fact]
    public void AJunctionIsMarkedAsALinkSoItIsNotCalledEmpty()
    {
        var entries = Volume1();
        entries[20] = new MftEntry(20, VolumeRootRecord, "Documents and Settings", IsDirectory: true, FileAttributes.Directory | FileAttributes.ReparsePoint);

        var root = MftTreeBuilder.Build(entries, Volume, @"C:\");

        Assert.True(FindByPath(root, @"C:\Documents and Settings").IsLink);
        Assert.DoesNotContain(DiskAnalysis.FindEmptyFolders(root), folder => folder.Name == "Documents and Settings");
    }

    [Fact]
    public void AFileWithAReparsePointIsStillAnOrdinaryFile()
    {
        var entries = Volume1();
        entries[21] = new MftEntry(21, 13, "app.exe", IsDirectory: false, FileAttributes.ReparsePoint);

        var root = MftTreeBuilder.Build(entries, Volume, @"C:\");

        Assert.False(FindByPath(root, @"C:\Windows\app.exe").IsLink);
    }

    [Fact]
    public void NamesKeepTheirCase()
    {
        var root = MftTreeBuilder.Build(Volume1(), Volume, @"C:\Users");

        Assert.Equal("Alice", FindByPath(root, @"C:\Users\Alice").Name);
    }

    [Fact]
    public void AnEntryWhoseParentRecordIsMissingIsPlacedUnderTheDriveRoot()
    {
        var entries = Volume1();
        entries[15] = new MftEntry(15, 99, "orphan.txt", IsDirectory: false);

        var root = MftTreeBuilder.Build(entries, Volume, @"C:\");

        Assert.Contains(@"C:\orphan.txt", AllPaths(root));
    }

    [Fact]
    public async Task ALoopInTheParentLinksNeitherHangsNorAppears()
    {
        var entries = Volume1();
        entries[20] = new MftEntry(20, 21, "loopA", IsDirectory: true);
        entries[21] = new MftEntry(21, 20, "loopB", IsDirectory: true);

        var root = await Task.Run(() => MftTreeBuilder.Build(entries, Volume, @"C:\")).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.DoesNotContain(AllPaths(root), path => path.Contains("loop"));
        Assert.Contains(@"C:\Users\Alice\a.txt", AllPaths(root));
    }

    [Fact]
    public void AFolderThatIsNotInTheFileTableIsAFailureNotAnEmptyResult() =>
        Assert.Throws<InvalidOperationException>(() => MftTreeBuilder.Build(Volume1(), Volume, @"C:\Games"));

    [Fact]
    public void CancellingStopsTheBuild()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => MftTreeBuilder.Build(Volume1(), Volume, @"C:\", cancellation.Token));
    }

    [Fact]
    public void FolderSizesAddUpTheirFilesAfterAggregation()
    {
        var root = MftTreeBuilder.Build(Volume1(), Volume, @"C:\");
        FindByPath(root, @"C:\Users\Alice\a.txt").SizeBytes = 300;
        FindByPath(root, @"C:\Windows\b.dll").SizeBytes = 200;

        MftTreeBuilder.AggregateSizes(root);

        Assert.Equal(300, FindByPath(root, @"C:\Users").SizeBytes);
        Assert.Equal(500, root.SizeBytes);
    }

    private static DiskNode FindByPath(DiskNode root, string path)
    {
        var pending = new Stack<DiskNode>([root]);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (string.Equals(node.FullPath, path, StringComparison.OrdinalIgnoreCase)) return node;
            foreach (var child in node.Children) pending.Push(child);
        }

        throw new Xunit.Sdk.XunitException($"No node at {path}");
    }

    [Fact]
    public void AnEntrysAttributesCarryOverToItsNode()
    {
        var entries = Volume1();
        entries[12] = new MftEntry(12, 11, "a.txt", IsDirectory: false, Attributes: FileAttributes.Offline);

        var root = MftTreeBuilder.Build(entries, Volume, Volume);

        var file = AllNodes(root).Single(node => node.Name == "a.txt");
        Assert.True(file.Attributes.HasFlag(FileAttributes.Offline));
    }

    private static List<DiskNode> AllNodes(DiskNode root)
    {
        var nodes = new List<DiskNode>();
        var pending = new Stack<DiskNode>([root]);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            nodes.Add(node);
            foreach (var child in node.Children) pending.Push(child);
        }

        return nodes;
    }
}
