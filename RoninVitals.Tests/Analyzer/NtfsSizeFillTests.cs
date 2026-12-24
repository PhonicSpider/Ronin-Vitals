using System.IO;
using RoninVitals.Analyzer;

namespace RoninVitals.Tests;

/// <summary>The fast scan's second pass, which lists each folder to get sizes. The listings are made up, so no drive is read.</summary>
public class NtfsSizeFillTests
{
    private static DiskNode Folder(string path, DiskNode? parent = null, bool isLink = false)
    {
        var folder = new DiskNode { Name = Path.GetFileName(path), FullPath = path, IsDirectory = true, IsLink = isLink, Parent = parent };
        parent?.Children.Add(folder);
        return folder;
    }

    private static DiskNode AddFile(DiskNode parent, string name)
    {
        var file = new DiskNode { Name = name, FullPath = Path.Combine(parent.FullPath, name), Parent = parent };
        parent.Children.Add(file);
        return file;
    }

    private static ListedItem Listed(string name, long size, FileAttributes attributes = FileAttributes.Normal) =>
        new(name, IsDirectory: false, size, new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc), attributes);

    private static void Fill(DiskNode root, Func<string, IReadOnlyList<ListedItem>> listFolder) =>
        NtfsVolumeScanner.FillSizes(root, listFolder, _ => { }, progress: null, CancellationToken.None);

    [Fact]
    public void AFileTakesItsSizeAndDateFromTheListing()
    {
        var root = Folder(@"C:\Data");
        var file = AddFile(root, "a.bin");

        Fill(root, _ => [Listed("a.bin", 512)]);

        Assert.Equal(512, file.SizeBytes);
        Assert.Equal(new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc), file.LastWriteUtc);
    }

    [Fact]
    public void AFolderThatReallyHasNothingInItIsEmpty()
    {
        var root = Folder(@"C:\Data");
        AddFile(root, "a.bin");
        var hollow = Folder(@"C:\Data\Hollow", root);

        Fill(root, path => path == root.FullPath ? [Listed("a.bin", 1)] : []);

        Assert.Equal([hollow], DiskAnalysis.FindEmptyFolders(root));
    }

    [Fact]
    public void AFolderThatCouldNotBeListedIsNotCalledEmpty()
    {
        var root = Folder(@"C:\Data");
        var locked = Folder(@"C:\Data\Locked", root);

        Fill(root, path => path == locked.FullPath ? throw new UnauthorizedAccessException() : []);

        Assert.True(locked.WasUnreadable);
        Assert.Empty(DiskAnalysis.FindEmptyFolders(root));
    }

    // The file table gives a file with several hard links one folder only, so its other folders have no records under them.
    // They get their rows from the listing.
    [Fact]
    public void AFolderHoldingOnlyHardLinksIsNotCalledEmpty()
    {
        var root = Folder(@"C:\Data");
        var linked = Folder(@"C:\Data\Linked", root);

        Fill(root, path => path == linked.FullPath ? [Listed("shared.dll", 4_096)] : []);

        Assert.Empty(DiskAnalysis.FindEmptyFolders(root));
    }

    [Fact]
    public void AFileTheFileTableListedElsewhereGetsARowHereToo()
    {
        var root = Folder(@"C:\Data");
        var linked = Folder(@"C:\Data\Linked", root);
        AddFile(linked, "own.txt");

        Fill(root, path => path == linked.FullPath ? [Listed("own.txt", 10), Listed("shared.dll", 4_096)] : []);
        MftTreeBuilder.AggregateSizes(root);

        var shared = Assert.Single(linked.Children, child => child.Name == "shared.dll");
        Assert.Equal(@"C:\Data\Linked\shared.dll", shared.FullPath);
        Assert.Same(linked, shared.Parent);
        Assert.Equal(new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc), shared.LastWriteUtc);
        Assert.Equal(4_106, root.SizeBytes);
    }

    [Fact]
    public void AFolderTheFileTableDidNotListIsNotAddedAsAFile()
    {
        var root = Folder(@"C:\Data");

        Fill(root, _ => [new ListedItem("New", IsDirectory: true, 0, default, FileAttributes.Directory)]);

        Assert.Empty(root.Children);
        Assert.True(root.HasUnlistedContents);
    }

    [Fact]
    public void ALinkIsNeverListedBecauseThatWouldFollowIt()
    {
        var root = Folder(@"C:\Data");
        Folder(@"C:\Data\Shortcut", root, isLink: true);
        var asked = new List<string>();

        Fill(root, path =>
        {
            lock (asked) asked.Add(path);
            return [];
        });

        Assert.Equal([root.FullPath], asked);
    }

    [Fact]
    public void TwoFilesWhoseNamesDifferOnlyInCaseEachGetTheirOwnSize()
    {
        var root = Folder(@"C:\Data");
        var lower = AddFile(root, "readme.txt");
        var upper = AddFile(root, "README.txt");

        Fill(root, _ => [Listed("readme.txt", 10), Listed("README.txt", 20)]);

        Assert.Equal(10, lower.SizeBytes);
        Assert.Equal(20, upper.SizeBytes);
    }

    // The duplicate search decides from these whether reading a file would download it from the cloud.
    [Fact]
    public void AFileTakesItsAttributesFromTheListing()
    {
        var root = Folder(@"C:\Data");
        var file = AddFile(root, "cloud.docx");

        Fill(root, _ => [Listed("cloud.docx", 100, (FileAttributes)0x400000)]);

        Assert.True(DuplicateFinder.IsCloudPlaceholder(file.Attributes));
    }
}
