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
}
