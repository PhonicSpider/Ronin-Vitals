using System.Diagnostics;
using System.IO;
using RoninVitals.Analyzer;

namespace RoninVitals.Tests;

public sealed class SearchEngineTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("search");

    public void Dispose()
    {
        foreach (var junction in Directory.GetDirectories(_folder.FullName, "link*"))
            Directory.Delete(junction);
        _folder.Delete(recursive: true);
    }

    private string Make(string relativePath, int bytes = 0)
    {
        var path = Path.Combine(_folder.FullName, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    private List<SearchResult> Search(string query) => SearchEngine.SearchFolder(_folder.FullName, query, null, CancellationToken.None);

    [Fact]
    public void ATextQueryMatchesPartOfANameIgnoringCaseInFilesAndFolders()
    {
        Make(@"Reports\Quarterly Report.TXT");
        Make(@"other.bin");
        Directory.CreateDirectory(Path.Combine(_folder.FullName, "old reports"));

        var hits = Search("report");

        Assert.Equal(["old reports", "Quarterly Report.TXT", "Reports"], hits.Select(hit => hit.Name).Order());
    }

    [Fact]
    public void WildcardsMatchTheWholeName()
    {
        Make("a.log");
        Make("b.log.bak");
        Make("c.txt");

        Assert.Equal(["a.log"], Search("*.log").Select(hit => hit.Name));
        Assert.Equal(["a.log"], Search("?.log").Select(hit => hit.Name));
    }

    [Fact]
    public void AHitCarriesItsPathSizeTypeAndDriveRoot()
    {
        var path = Make(@"sub\data.csv", bytes: 2048);
        Directory.CreateDirectory(Path.Combine(_folder.FullName, "folderhit"));

        var file = Search("data").Single();
        var folder = Search("folderhit").Single();

        Assert.Equal(path, file.FullPath);
        Assert.Equal(2048, file.SizeBytes);
        Assert.Equal("CSV File", file.FileType);
        Assert.False(file.IsDirectory);
        Assert.Equal(Path.GetPathRoot(path), file.DriveRoot);
        Assert.True(folder.IsDirectory);
        Assert.Equal("File Folder", folder.FileType);
        Assert.Equal(0, folder.SizeBytes);
    }

    [Fact]
    public void AFileWithNoExtensionIsJustAFile()
    {
        Make("README");

        Assert.Equal("File", Search("readme").Single().FileType);
    }

    [Fact]
    public void ABlankQueryFindsNothing()
    {
        Make("a.txt");

        Assert.Empty(Search("   "));
        Assert.Empty(Search(""));
    }

    [Fact]
    public void ANestedFolderIsSearchedToItsDepth()
    {
        Make(@"a\b\c\d\needle.txt");

        Assert.Single(Search("needle"));
    }

    [Fact]
    public void AJunctionIsNotFollowed()
    {
        Make(@"real\target.txt");
        var link = Path.Combine(_folder.FullName, "link1");
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{Path.Combine(_folder.FullName, "real")}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        process.WaitForExit();

        var hits = Search("target");

        Assert.Single(hits);
    }

    [Fact]
    public void ACancelledTokenThrows()
    {
        Make("a.txt");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => SearchEngine.SearchFolder(_folder.FullName, "a", null, cancellation.Token));
    }

    [Fact]
    public void AFolderThatDoesNotExistFindsNothing() =>
        Assert.Empty(SearchEngine.SearchFolder(Path.Combine(_folder.FullName, "missing"), "a", null, CancellationToken.None));

    [Fact]
    public void ProgressNamesTheTopLevelFoldersBeingSearched()
    {
        Make(@"sub\a.txt");
        var messages = new List<string>();

        SearchEngine.SearchFolder(_folder.FullName, "zzz", new SyncProgress(messages), CancellationToken.None);

        Assert.Contains(messages, message => message.StartsWith("Searching "));
    }

    private sealed class SyncProgress(List<string> messages) : IProgress<string>
    {
        public void Report(string value) => messages.Add(value);
    }
}
