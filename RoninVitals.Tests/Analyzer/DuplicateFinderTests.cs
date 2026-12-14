using System.IO;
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
    public void OnlyFilesThatShareASizeAreCandidatesAndEmptyFilesAreLeftOut()
    {
        var files = new[] { Plain("a", 100), Plain("b", 100), Plain("c", 200), Plain("d", 300), Plain("e", 300), Plain("f", 300), Plain("empty", 0), Plain("empty2", 0) };

        var groups = DuplicateFinder.GroupBySizeCandidates(files);

        Assert.Equal(2, groups.Count);
        Assert.Contains(groups, group => group.Count == 2 && group[0].SizeBytes == 100);
        Assert.Contains(groups, group => group.Count == 3 && group[0].SizeBytes == 300);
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

        Assert.Contains(messages, message => message.StartsWith("Hashing "));
    }
}
