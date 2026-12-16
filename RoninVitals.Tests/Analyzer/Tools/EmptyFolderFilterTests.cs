using RoninVitals.Analyzer;
using static RoninVitals.Tests.TreeBuilder;

namespace RoninVitals.Tests;

public class EmptyFolderFilterTests
{
    [Fact]
    public void EmptyFoldersAndTheFoldersAboveThemAreKeptAndEverythingElseIsNot()
    {
        var empty = Folder(@"C:\Data\Old\Nothing");
        var busy = Folder(@"C:\Data\Busy", File(@"C:\Data\Busy\a.txt", 5));
        var old = Folder(@"C:\Data\Old", empty, File(@"C:\Data\Old\b.txt", 5));
        var data = Folder(@"C:\Data", old, busy);
        var root = Folder(@"C:\", data, File(@"C:\c.txt", 1));

        var kept = EmptyFolderFilter.Build(root);

        Assert.Contains(empty, kept);
        Assert.Contains(old, kept);
        Assert.Contains(data, kept);
        Assert.Contains(root, kept);
        Assert.DoesNotContain(busy, kept);
    }

    [Fact]
    public void WhenNothingIsEmptyNothingIsKept()
    {
        var root = Folder(@"C:\", Folder(@"C:\Data", File(@"C:\Data\a.txt", 5)));

        Assert.Empty(EmptyFolderFilter.Build(root));
    }
}
