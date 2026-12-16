using RoninVitals.Analyzer;
using static RoninVitals.Tests.TreeBuilder;

namespace RoninVitals.Tests;

public class FileRankingTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void TheLargestFilesComeBiggestFirstAndFoldersAreNotCounted()
    {
        var root = Folder(@"C:\", Folder(@"C:\Videos", File(@"C:\Videos\a.mkv", 900), File(@"C:\Videos\b.mkv", 300)), File(@"C:\notes.txt", 50));

        var largest = FileRanking.Largest(root, count: 2);

        Assert.Equal([@"C:\Videos\a.mkv", @"C:\Videos\b.mkv"], largest.Select(file => file.FullPath));
    }

    [Fact]
    public void FilesOfTheSameSizeAreListedInPathOrderSoTheListDoesNotShuffle()
    {
        var root = Folder(@"C:\", File(@"C:\b.bin", 10), File(@"C:\a.bin", 10), File(@"C:\c.bin", 10));

        Assert.Equal([@"C:\a.bin", @"C:\b.bin", @"C:\c.bin"], FileRanking.Largest(root, count: 3).Select(file => file.FullPath));
    }

    [Fact]
    public void AskingForMoreFilesThanThereAreReturnsThemAllAndAskingForNoneReturnsNone()
    {
        var root = Folder(@"C:\", File(@"C:\a.bin", 1), File(@"C:\b.bin", 2));

        Assert.Equal(2, FileRanking.Largest(root, count: 50).Count);
        Assert.Empty(FileRanking.Largest(root, count: 0));
        Assert.Empty(FileRanking.Largest(root, count: -5));
    }

    [Fact]
    public void OldFilesMustBeOlderThanTheCutOffAndAtLeastTheMinimumSize()
    {
        var root = Folder(@"C:\",
            File(@"C:\old-big.iso", 5_000, Now.AddYears(-3)),
            File(@"C:\old-small.txt", 10, Now.AddYears(-3)),
            File(@"C:\new-big.iso", 5_000, Now.AddMonths(-2)),
            File(@"C:\old-medium.zip", 800, Now.AddYears(-4)));

        var stale = FileRanking.Stale(root, olderThanUtc: Now.AddYears(-2), minimumBytes: 100, count: 10);

        Assert.Equal([@"C:\old-big.iso", @"C:\old-medium.zip"], stale.Select(file => file.FullPath));
    }

    [Fact]
    public void AFileWhoseDateWindowsDidNotGiveIsLeftOutBecauseItsAgeIsUnknown()
    {
        var root = Folder(@"C:\", File(@"C:\undated.bin", 5_000), File(@"C:\old.bin", 1_000, Now.AddYears(-9)));

        var stale = FileRanking.Stale(root, Now.AddYears(-1), minimumBytes: 0, count: 10);

        Assert.Equal(@"C:\old.bin", Assert.Single(stale).FullPath);
    }

    [Fact]
    public void OldFilesAreCappedAtTheCountBiggestFirst()
    {
        var root = Folder(@"C:\", File(@"C:\a.bin", 1, Now.AddYears(-5)), File(@"C:\b.bin", 3, Now.AddYears(-5)), File(@"C:\c.bin", 2, Now.AddYears(-5)));

        var stale = FileRanking.Stale(root, Now.AddYears(-1), minimumBytes: 0, count: 2);

        Assert.Equal([@"C:\b.bin", @"C:\c.bin"], stale.Select(file => file.FullPath));
    }
}
