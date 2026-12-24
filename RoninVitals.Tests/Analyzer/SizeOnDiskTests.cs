using System.IO;
using RoninVitals.Analyzer;
using Xunit;

namespace RoninVitals.Tests.Analyzer;

public class SizeOnDiskTests
{
    private const FileAttributes OnlineOnly = (FileAttributes)0x400000;

    [Fact]
    public void AnOrdinaryFile_TakesItsLength_AndIsNotAskedAbout() =>
        Assert.Equal(1000, SizeOnDisk.Of(@"C:\a.txt", 1000, FileAttributes.Archive, _ => throw new InvalidOperationException("asked")));

    [Theory]
    [InlineData(OnlineOnly)]
    [InlineData(FileAttributes.Compressed)]
    [InlineData(FileAttributes.SparseFile)]
    [InlineData(FileAttributes.Offline)]
    public void AFileThatCanTakeLessThanItsLength_IsAskedAbout(FileAttributes attributes) =>
        Assert.Equal(64, SizeOnDisk.Of(@"C:\a.bin", 1_000_000, attributes, _ => 64));

    [Fact]
    public void WhenWindowsWontSay_TheLengthStands() =>
        Assert.Equal(1000, SizeOnDisk.Of(@"C:\a.bin", 1000, FileAttributes.Compressed, _ => null));

    [Fact]
    public void ALongPathIsPrefixedSoWindowsCanFindIt()
    {
        var longPath = @"C:\" + new string('a', 300);
        string? asked = null;

        SizeOnDisk.Of(longPath, 10, FileAttributes.Compressed, path => { asked = path; return 1; });

        Assert.Equal(@"\\?\" + longPath, asked);
    }

    [Fact]
    public void ANodesLength_IsItsSizeUnlessSaidOtherwise()
    {
        Assert.Equal(50, new DiskNode { SizeBytes = 50 }.LengthBytes);
        Assert.Equal(900, new DiskNode { SizeBytes = 0, LengthBytes = 900 }.LengthBytes);
    }

    [Fact]
    public void Duplicates_AreMatchedByLength_NotBySpaceTaken()
    {
        var plain = new DiskNode { Name = "a", SizeBytes = 1000 };
        var compressed = new DiskNode { Name = "b", SizeBytes = 200, LengthBytes = 1000 };

        Assert.Single(DuplicateFinder.GroupBySizeCandidates([plain, compressed]));
    }

    [Fact]
    public void FreedSpace_CountsWhatTheExtraCopiesTakeOnDisk()
    {
        var group = new DuplicateFinder.DuplicateGroup(1000, "hash",
            [new DiskNode { SizeBytes = 1000 }, new DiskNode { SizeBytes = 200, LengthBytes = 1000 }]);

        Assert.Equal(200, group.WastedBytes);
    }

    [Fact]
    public void Coverage_ReportsWhatOnlineOnlyFilesWouldTakeIfDownloaded()
    {
        var root = new DiskNode { Name = "C:", IsDirectory = true };
        root.Children.Add(new DiskNode { Name = "cloud", SizeBytes = 0, LengthBytes = 5000, Attributes = OnlineOnly, Parent = root });

        Assert.Equal(5000, ScanCoverage.Of(root).OnlineOnlyBytes);
    }
}
