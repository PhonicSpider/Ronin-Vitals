using System.IO;
using RoninVitals.Analyzer;
using static RoninVitals.Tests.TreeBuilder;

namespace RoninVitals.Tests;

public class AnalyzerAdditionRulesTests
{
    private static DiskNode Project() => Folder(@"C:\p",
        File(@"C:\p\a.txt", 1),
        Folder(@"C:\p\many",
            File(@"C:\p\many\1", 1), File(@"C:\p\many\2", 1),
            Folder(@"C:\p\many\deep", File(@"C:\p\many\deep\3", 1), File(@"C:\p\many\deep\4", 1), File(@"C:\p\many\deep\5", 1))),
        Folder(@"C:\p\none"));

    [Fact]
    public void MostFilesCountsEverythingInsideAndLeavesOutTheScannedFolder()
    {
        var ranked = FolderRanking.MostFiles(Project(), 10, includeSubfolders: true);

        Assert.Equal([("many", 5), ("deep", 3)], ranked.Select(entry => (entry.Folder.Name, entry.FileCount)));
    }

    [Fact]
    public void MostFilesCanCountOnlyWhatIsDirectlyInAFolder()
    {
        var ranked = FolderRanking.MostFiles(Project(), 2, includeSubfolders: false);

        Assert.Equal([("deep", 3), ("many", 2)], ranked.Select(entry => (entry.Folder.Name, entry.FileCount)));
    }

    [Fact]
    public void CoverageListsUnreadableFoldersLinksAndOnlineOnlyFiles()
    {
        var locked = Folder(@"C:\locked");
        locked.WasUnreadable = true;
        var link = new DiskNode { Name = "link", FullPath = @"C:\link", IsDirectory = true, IsLink = true };
        var online = File(@"C:\cloud.bin", 500);
        online.Attributes = FileAttributes.Offline;

        var coverage = ScanCoverage.Of(Folder(@"C:\", locked, link, online, File(@"C:\here.bin", 7)));

        Assert.False(coverage.IsComplete);
        Assert.Equal([locked], coverage.UnreadableFolders);
        Assert.Equal([link], coverage.Links);
        Assert.Equal((1, 500L), (coverage.OnlineOnlyFiles, coverage.OnlineOnlyBytes));
    }

    [Fact]
    public void DownloadsFindsOnlyInstallersImagesAndArchivesOldestFirst()
    {
        var older = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var newer = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var downloads = Folder(@"C:\Users\a\Downloads",
            File(@"C:\Users\a\Downloads\new.MSI", 10, newer),
            File(@"C:\Users\a\Downloads\photo.jpg", 10, older),
            File(@"C:\Users\a\Downloads\undated.zip", 10),
            File(@"C:\Users\a\Downloads\old.iso", 10, older));
        var drive = Folder(@"C:\", Folder(@"C:\Users", Folder(@"C:\Users\a", downloads)));

        var scope = DownloadsRules.FindScope(drive, @"C:\Users\a\Downloads\");

        Assert.Same(downloads, scope);
        Assert.Equal(["old.iso", "new.MSI", "undated.zip"], DownloadsRules.Find(scope!).Select(found => found.Node.Name));
    }

    [Fact]
    public void DownloadsScopeIsTheScanWhenInsideDownloadsAndNothingWhenElsewhere()
    {
        var inside = Folder(@"C:\Users\a\Downloads\sub");
        var elsewhere = Folder(@"C:\Users\a\Downloads2");

        Assert.Same(inside, DownloadsRules.FindScope(inside, @"C:\Users\a\Downloads"));
        Assert.Null(DownloadsRules.FindScope(elsewhere, @"C:\Users\a\Downloads"));
    }

    [Fact]
    public void BigStoresAreNamedByKindAndNothingIsCountedTwice()
    {
        var scan = Folder(@"C:\",
            Folder(@"C:\x",
                File(@"C:\x\ext4.vhdx", 90), File(@"C:\x\machine.vmdk", 80), File(@"C:\x\mail.pst", 70), File(@"C:\x\notes.txt", 999)),
            Folder(@"C:\Steam",
                Folder(@"C:\Steam\steamapps", Folder(@"C:\Steam\steamapps\common", File(@"C:\Steam\steamapps\common\disk.vhdx", 60)))),
            Folder(@"C:\code",
                Folder(@"C:\code\node_modules", Folder(@"C:\code\node_modules\a", Folder(@"C:\code\node_modules\a\node_modules", File(@"C:\code\node_modules\a\node_modules\f", 50))))));

        var found = BigStoreRules.Find(scan);

        Assert.Equal(
            [("linux-disks", "ext4.vhdx"), ("vm-disks", "machine.vmdk"), ("outlook", "mail.pst"), ("games", "common"), ("node-modules", "node_modules")],
            found.Select(store => (store.Kind.Id, store.Node.Name)));
    }

    [Fact]
    public void RestorePointsTakeTheirSizeFromWindowsAndOnlyForAWholeDrive()
    {
        var drive = WindowsSpaceRules.Find(Folder(@"C:\"), root => root == @"C:\" ? 1234 : null);
        var folder = WindowsSpaceRules.Find(Folder(@"C:\Users"), _ => 1234);

        var found = drive.Single(finding => finding.Location.Id == WindowsSpaceRules.RestorePointsId);
        Assert.True(found.WasFound);
        Assert.Equal(1234, found.SizeBytes);
        Assert.False(folder.Single(finding => finding.Location.Id == WindowsSpaceRules.RestorePointsId).WasFound);
    }

    [Theory]
    [InlineData("upgrade-files")]
    [InlineData("upgrade-media")]
    [InlineData("search-index")]
    [InlineData("delivery-optimization")]
    [InlineData("driver-store")]
    [InlineData("package-cache")]
    [InlineData("servicing-logs")]
    public void TheNewWindowsPlacesAreListed(string id) => Assert.Contains(WindowsSpaceRules.Locations, location => location.Id == id);
}
