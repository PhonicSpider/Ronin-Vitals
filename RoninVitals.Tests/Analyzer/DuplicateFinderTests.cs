using System.IO;
using System.Runtime.InteropServices;
using RoninVitals.Analyzer;

namespace RoninVitals.Tests;

public sealed class DuplicateFinderTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("duplicates");

    public void Dispose() => _folder.Delete(recursive: true);

    private DiskNode Write(string name, byte[] content)
    {
        var path = Path.Combine(_folder.FullName, name);
        File.WriteAllBytes(path, content);
        return new DiskNode { Name = name, FullPath = path, SizeBytes = content.Length };
    }

    private DiskNode Tree(params DiskNode[] files)
    {
        var root = new DiskNode { Name = "root", FullPath = _folder.FullName, IsDirectory = true };
        foreach (var file in files)
        {
            file.Parent = root;
            root.Children.Add(file);
        }

        return root;
    }

    private static DiskNode Plain(string name, long size) => new() { Name = name, FullPath = @"C:\" + name, SizeBytes = size };

    [Fact]
    public async Task AFileWhosePathWindowsRejectsIsLeftOutAndTheRestAreStillFound()
    {
        var content = new byte[] { 1, 2, 3, 4 };
        var rejected = new DiskNode { Name = "bad", FullPath = _folder.FullName + "\\bad\0name.bin", SizeBytes = 4 };
        var root = Tree(rejected, Write("one.bin", content), Write("two.bin", content));

        var groups = await DuplicateFinder.FindDuplicatesAsync(root);

        Assert.Equal(["one.bin", "two.bin"], Assert.Single(groups).Files.Select(file => file.Name).Order());
    }

    [Fact]
    public void OnlyFilesThatShareASizeAreCandidatesAndEmptyFilesAreLeftOut()
    {
        var files = new[] { Plain("a", 100), Plain("b", 100), Plain("c", 200), Plain("d", 300), Plain("e", 300), Plain("f", 300), Plain("empty", 0), Plain("empty2", 0) };

        var groups = DuplicateFinder.GroupBySizeCandidates(files);

        Assert.Equal(2, groups.Count);
        Assert.Contains(groups, group => group.Count == 2 && group[0].SizeBytes == 100);
        Assert.Contains(groups, group => group.Count == 3 && group[0].SizeBytes == 300);
    }

    [Fact]
    public void FilesBelowTheMinimumSizeAreNotCandidates()
    {
        var files = new[] { Plain("a", 100), Plain("b", 100), Plain("c", 5_000), Plain("d", 5_000) };

        var groups = DuplicateFinder.GroupBySizeCandidates(files, minimumBytes: 1_000);

        Assert.Equal(5_000, Assert.Single(groups)[0].SizeBytes);
    }

    [Fact]
    public async Task SmallIdenticalFilesAreSkippedWhenAMinimumSizeIsGiven()
    {
        var small = new byte[] { 1, 2, 3, 4 };
        var large = new byte[2_048];
        var root = Tree(Write("s1.bin", small), Write("s2.bin", small), Write("l1.bin", large), Write("l2.bin", large));

        var groups = await DuplicateFinder.FindDuplicatesAsync(root, minimumBytes: 1_024);

        Assert.Equal(2_048, Assert.Single(groups).SizeBytes);
    }

    [Fact]
    public async Task TwoIdenticalFilesAreOneGroupAndADifferentFileOfTheSameSizeIsNot()
    {
        var content = new byte[] { 1, 2, 3, 4 };
        var root = Tree(Write("one.bin", content), Write("two.bin", content), Write("other.bin", [9, 9, 9, 9]));

        var groups = await DuplicateFinder.FindDuplicatesAsync(root);

        var group = Assert.Single(groups);
        Assert.Equal(["one.bin", "two.bin"], group.Files.Select(file => file.Name).Order());
        Assert.Equal(4, group.WastedBytes);
        Assert.Equal(2, group.Count);
    }

    [Fact]
    public async Task TheBiggestWasteComesFirst()
    {
        var small = new byte[] { 1, 1 };
        var large = new byte[100];
        var root = Tree(Write("s1", small), Write("s2", small), Write("l1", large), Write("l2", large), Write("l3", large));

        var groups = await DuplicateFinder.FindDuplicatesAsync(root);

        Assert.Equal([200, 2], groups.Select(group => group.WastedBytes));
    }

    [Fact]
    public async Task ACancelledTokenThrows()
    {
        var content = new byte[] { 5, 5 };
        var root = Tree(Write("one.bin", content), Write("two.bin", content));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DuplicateFinder.FindDuplicatesAsync(root, null, cancellation.Token));
    }

    [Fact]
    public async Task AFileThatCannotBeReadIsSkippedAndTheRestStillGroup()
    {
        var content = new byte[] { 7, 7, 7 };
        var vanished = new DiskNode { Name = "gone.bin", FullPath = Path.Combine(_folder.FullName, "gone.bin"), SizeBytes = 3 };
        var root = Tree(Write("one.bin", content), Write("two.bin", content), vanished);

        var groups = await DuplicateFinder.FindDuplicatesAsync(root);

        Assert.Equal(2, Assert.Single(groups).Count);
    }

    [Fact]
    public async Task ProgressIsReportedWhileFilesAreHashed()
    {
        var content = new byte[] { 3 };
        var files = Enumerable.Range(0, 250).Select(number => Write($"f{number}", content)).ToArray();
        var messages = new List<string>();

        await DuplicateFinder.FindDuplicatesAsync(Tree(files), new Progress<string>(messages.Add));
        await Task.Delay(100);

        Assert.Contains(messages, message => message.StartsWith("Checked 200 of 250 files ("));
    }

    [Fact]
    public void ACloudPlaceholderIsNeverOpenedBecauseOpeningItWouldDownloadIt()
    {
        Assert.True(DuplicateFinder.IsCloudPlaceholder(FileAttributes.Offline));
        Assert.True(DuplicateFinder.IsCloudPlaceholder((FileAttributes)0x400000)); // recall on data access
        Assert.True(DuplicateFinder.IsCloudPlaceholder((FileAttributes)0x40000)); // recall on open
        Assert.False(DuplicateFinder.IsCloudPlaceholder(FileAttributes.Normal | FileAttributes.Archive));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string newFileName, string existingFileName, IntPtr securityAttributes);

    [Fact]
    public async Task PathsThatAreHardLinksToOneFileAreNotCountedAsCopiesOfEachOther()
    {
        var original = Write("original.bin", new byte[4_096]);
        var linkPath = Path.Combine(_folder.FullName, "link.bin");
        Assert.True(CreateHardLink(linkPath, original.FullPath, IntPtr.Zero), "the test hard link could not be made");
        var link = new DiskNode { Name = "link.bin", FullPath = linkPath, SizeBytes = 4_096 };
        var separateCopy = Write("copy.bin", new byte[4_096]);

        var groups = await DuplicateFinder.FindDuplicatesAsync(Tree(original, link, separateCopy));

        var group = Assert.Single(groups);
        Assert.Equal(2, group.Count);
        Assert.Equal(4_096, group.WastedBytes);
    }

    [Fact]
    public async Task TwoHardLinksAloneAreNotADuplicateGroupBecauseRemovingOneFreesNothing()
    {
        var original = Write("original.bin", new byte[4_096]);
        var linkPath = Path.Combine(_folder.FullName, "link.bin");
        Assert.True(CreateHardLink(linkPath, original.FullPath, IntPtr.Zero));
        var link = new DiskNode { Name = "link.bin", FullPath = linkPath, SizeBytes = 4_096 };

        Assert.Empty(await DuplicateFinder.FindDuplicatesAsync(Tree(original, link)));
    }

    [Fact]
    public async Task AFileTheScanMarkedAsACloudPlaceholderIsNotReadEvenWhenItWouldMatch()
    {
        var content = new byte[4_096];
        var local = Write("local.bin", content);
        var placeholder = Write("placeholder.bin", content);
        var other = Write("other.bin", content);
        placeholder = new DiskNode { Name = placeholder.Name, FullPath = placeholder.FullPath, SizeBytes = placeholder.SizeBytes, Attributes = FileAttributes.Offline };

        var group = Assert.Single(await DuplicateFinder.FindDuplicatesAsync(Tree(local, placeholder, other)));

        Assert.Equal(2, group.Count);
        Assert.DoesNotContain(group.Files, file => file.Name == "placeholder.bin");
    }
}
