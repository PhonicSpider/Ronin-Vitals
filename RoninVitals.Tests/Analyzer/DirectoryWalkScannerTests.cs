using System.Diagnostics;
using System.IO;
using RoninVitals.Analyzer;

namespace RoninVitals.Tests;

public sealed class DirectoryWalkScannerTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("analyzer-walk");

    public void Dispose()
    {
        try
        {
            _root.Delete(recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string Folder(string name)
    {
        var path = Path.Combine(_root.FullName, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static void File(string folder, string name, int bytes) => System.IO.File.WriteAllBytes(Path.Combine(folder, name), new byte[bytes]);

    private static Task<DiskNode> Scan(string path, List<string>? log = null, IProgress<ScanProgress>? progress = null, CancellationToken cancellationToken = default) =>
        new DirectoryWalkScanner().ScanAsync(path, (log ?? []).Add, progress, cancellationToken);

    [Fact]
    public void ATreeThousandsOfLevelsDeepIsWalkedWithoutOverflowingASmallStack()
    {
        var deepest = _root.FullName;
        var segments = Enumerable.Repeat("d", 1_500).ToArray();
        deepest = Path.Combine([deepest, .. segments]);
        Directory.CreateDirectory(deepest);
        System.IO.File.WriteAllBytes(Path.Combine(deepest, "bottom.bin"), new byte[40]);

        DiskNode? root = null;
        Exception? failure = null;
        var worker = new Thread(() =>
        {
            try { root = DirectoryWalkScanner.Scan(_root.FullName, _ => { }, null, CancellationToken.None); }
            catch (Exception exception) { failure = exception; }
        }, maxStackSize: 256 * 1024);
        worker.Start();
        worker.Join();

        Assert.Null(failure);
        Assert.Equal(40, root!.SizeBytes);
    }

    [Fact]
    public async Task ProgressIsReportedInBatchesNotOncePerFolder()
    {
        for (var number = 0; number < 1_200; number++) Folder($"folder{number}");
        var progress = new RecordedProgress();

        await Scan(_root.FullName, progress: progress);

        Assert.InRange(progress.Reports.Count, 2, 8);
        Assert.Equal(1_200, progress.Reports[^1].ItemsCounted);
    }

    [Fact]
    public async Task FolderSizesAddUpEverythingUnderThem()
    {
        var logs = Folder("logs");
        File(_root.FullName, "a.bin", 100);
        File(logs, "b.bin", 250);
        File(Folder(@"logs\old"), "c.bin", 50);

        var root = await Scan(_root.FullName);

        Assert.Equal(400, root.SizeBytes);
        Assert.Equal(300, root.Children.Single(child => child.Name == "logs").SizeBytes);
        Assert.Equal(50, root.Children.Single(child => child.Name == "logs").Children.Single(child => child.Name == "old").SizeBytes);
        Assert.All(root.Children.Single(child => child.Name == "logs").Children, child => Assert.Equal("logs", child.Parent!.Name));
    }

    [Fact]
    public async Task AnEmptyFolderHasNoSizeAndNoChildren()
    {
        Folder("empty");

        var root = await Scan(_root.FullName);

        var empty = root.Children.Single();
        Assert.True(empty.IsDirectory);
        Assert.Equal(0, empty.SizeBytes);
        Assert.Empty(empty.Children);
    }

    [Fact]
    public async Task ACancelledTokenStopsTheScan()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Scan(_root.FullName, cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task ProgressEndsWithTheCountOfEveryFileAndFolderFound()
    {
        File(_root.FullName, "a.bin", 10);
        File(Folder("sub"), "b.bin", 20);
        var progress = new RecordedProgress();

        await Scan(_root.FullName, progress: progress);

        Assert.NotEmpty(progress.Reports);
        Assert.Equal(3, progress.Reports[^1].ItemsCounted);
        Assert.Equal(30, progress.Reports[^1].BytesCounted);
    }

    [Fact]
    public async Task APathThatDoesNotExistGivesAnEmptyRootAndOneLogLine()
    {
        var log = new List<string>();

        var root = await Scan(Path.Combine(_root.FullName, "missing"), log);

        Assert.Equal(0, root.SizeBytes);
        Assert.Empty(root.Children);
        Assert.Single(log);
        Assert.Contains("missing", log[0]);
    }

    [Fact]
    public async Task AFolderThatCannotBeReadIsLoggedAndTheRestIsStillCounted()
    {
        File(_root.FullName, "readable.bin", 100);
        var locked = Folder("locked");
        File(locked, "hidden.bin", 999);
        if (!RunIcacls($"\"{locked}\" /deny *S-1-1-0:(OI)(CI)(RD)")) return;

        try
        {
            // An elevated host reads past a deny entry through its backup privilege, so there is nothing to see there.
            if (CanList(locked)) return;

            var log = new List<string>();

            var root = await Scan(_root.FullName, log);

            Assert.Equal(100, root.SizeBytes);
            Assert.Contains(log, line => line.Contains("locked"));
        }
        finally
        {
            RunIcacls($"\"{locked}\" /remove:d *S-1-1-0");
        }
    }

    [Fact]
    public async Task AFileGivenInPlaceOfAFolderIsLoggedOnceAndGivesAnEmptyRoot()
    {
        File(_root.FullName, "not-a-folder.bin", 10);
        var log = new List<string>();

        var root = await Scan(Path.Combine(_root.FullName, "not-a-folder.bin"), log);

        Assert.Equal(0, root.SizeBytes);
        Assert.Single(log);
        Assert.Contains("not-a-folder.bin", log[0]);
    }

    [Fact]
    public async Task AJunctionIsNotEnteredSoItsFilesAreNotCountedTwice()
    {
        var real = Folder("real");
        File(real, "big.bin", 500);
        var link = Path.Combine(_root.FullName, "link");
        if (!RunCmd($"mklink /J \"{link}\" \"{real}\"")) return;

        var root = await Scan(_root.FullName);

        Assert.Equal(500, root.SizeBytes);
        var junction = root.Children.Single(child => child.Name == "link");
        Assert.Equal(0, junction.SizeBytes);
        Assert.Empty(junction.Children);
        Assert.True(junction.IsLink, "a junction must be marked so it is not taken for an empty folder");
    }

    private static bool CanList(string folder)
    {
        try
        {
            _ = Directory.EnumerateFileSystemEntries(folder).FirstOrDefault();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool RunIcacls(string arguments) => Run("icacls.exe", arguments);

    private static bool RunCmd(string command) => Run("cmd.exe", $"/c {command}");

    private static bool Run(string program, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
        process!.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0;
    }

    private sealed class RecordedProgress : IProgress<ScanProgress>
    {
        public List<ScanProgress> Reports { get; } = [];

        public void Report(ScanProgress value) => Reports.Add(value);
    }

    [Fact]
    public async Task EachFileNodeKeepsTheAttributesWindowsGaveWithTheFolderListing()
    {
        var folder = Folder("attrs");
        File(folder, "locked.bin", 10);
        System.IO.File.SetAttributes(Path.Combine(folder, "locked.bin"), FileAttributes.ReadOnly);

        var root = await Scan(_root.FullName);

        var file = root.Children.Single().Children.Single();
        Assert.True(file.Attributes.HasFlag(FileAttributes.ReadOnly));
        System.IO.File.SetAttributes(Path.Combine(folder, "locked.bin"), FileAttributes.Normal);
    }
}
