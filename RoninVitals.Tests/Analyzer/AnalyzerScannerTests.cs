using System.Diagnostics;
using System.IO;
using RoninVitals.Analyzer;
using Xunit.Abstractions;

namespace RoninVitals.Tests;

public class AnalyzerScannerTests(ITestOutputHelper output)
{
    private static readonly AnalyzerTarget Drive = new(@"C:\", AnalyzerTargetKind.Drive, @"C:\");

    private static DiskNode Tree()
    {
        var root = new DiskNode { Name = @"C:\", FullPath = @"C:\", IsDirectory = true };
        var folder = new DiskNode { Name = "a", FullPath = @"C:\a", IsDirectory = true, Parent = root };
        folder.Children.Add(new DiskNode { Name = "f.bin", FullPath = @"C:\a\f.bin", SizeBytes = 5, Parent = folder });
        root.Children.Add(folder);
        root.Children.Add(new DiskNode { Name = "g.bin", FullPath = @"C:\g.bin", SizeBytes = 7, Parent = root });
        return root;
    }

    private static ScanEngine Returns(DiskNode root, List<string>? calls = null, string name = "engine") => async (_, _, _, _) =>
    {
        calls?.Add(name);
        await Task.Delay(5);
        return root;
    };

    private static ScanEngine Throws(Exception exception, List<string>? calls = null) => (_, _, _, _) =>
    {
        calls?.Add("ntfs-attempt");
        throw exception;
    };

    private static AnalyzerScanner Scanner(string? format, ScanEngine ntfs, ScanEngine walk) => new(ntfs, walk, _ => format);

    [Fact]
    public async Task AFolderReachedThroughAJunctionIsScannedByTheDirectoryWalkAndTheLogSaysWhy()
    {
        var real = Directory.CreateTempSubdirectory("analyzer-junction-real");
        var link = Path.Combine(Path.GetTempPath(), "analyzer-junction-" + Guid.NewGuid().ToString("N"));
        try
        {
            TestJunction.Create(link, real.FullName);
            var target = new AnalyzerTarget(link, AnalyzerTargetKind.Folder, Path.GetPathRoot(link)!);
            var calls = new List<string>();
            var log = new List<string>();
            var scanner = Scanner("NTFS", Returns(Tree(), calls, "ntfs"), Returns(Tree(), calls, "walk"));

            var outcome = await scanner.ScanAsync(target, log.Add, null, CancellationToken.None);

            Assert.Equal(["walk"], calls);
            Assert.Equal("Directory walk", outcome.EngineName);
            Assert.Contains(log, line => line.Contains("link") && line.Contains("directory walk"));
        }
        finally
        {
            TestJunction.Remove(link);
            real.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task AnNtfsDriveUsesTheFastScan()
    {
        var calls = new List<string>();
        var scanner = Scanner("NTFS", Returns(Tree(), calls, "ntfs"), Returns(Tree(), calls, "walk"));

        var outcome = await scanner.ScanAsync(Drive, _ => { }, null, CancellationToken.None);

        Assert.Equal(["ntfs"], calls);
        Assert.Equal("NTFS fast scan", outcome.EngineName);
    }

    [Theory]
    [InlineData("exFAT")]
    [InlineData("FAT32")]
    [InlineData("ReFS")]
    public async Task AnyOtherDriveFormatUsesTheDirectoryWalk(string format)
    {
        var calls = new List<string>();
        var scanner = Scanner(format, Returns(Tree(), calls, "ntfs"), Returns(Tree(), calls, "walk"));

        var outcome = await scanner.ScanAsync(Drive, _ => { }, null, CancellationToken.None);

        Assert.Equal(["walk"], calls);
        Assert.Equal("Directory walk", outcome.EngineName);
    }

    [Fact]
    public async Task AFailedFastScanIsLoggedAndTheDirectoryWalkTakesOver()
    {
        var log = new List<string>();
        var scanner = Scanner("NTFS", Throws(new InvalidOperationException("Cannot open volume")), Returns(Tree()));

        var outcome = await scanner.ScanAsync(Drive, log.Add, null, CancellationToken.None);

        Assert.Equal("Directory walk", outcome.EngineName);
        Assert.Contains(log, line => line.Contains("Cannot open volume"));
    }

    [Fact]
    public async Task RunningOutOfMemoryInTheFastScanIsHandledTheSameWayAndSaysSo()
    {
        var log = new List<string>();
        var scanner = Scanner("NTFS", Throws(new OutOfMemoryException()), Returns(Tree()));

        var outcome = await scanner.ScanAsync(Drive, log.Add, null, CancellationToken.None);

        Assert.Equal("Directory walk", outcome.EngineName);
        Assert.Contains(log, line => line.Contains("ran out of memory"));
    }

    [Fact]
    public async Task CancellingIsNeverSwallowedAndNeverFallsBack()
    {
        var calls = new List<string>();
        var scanner = Scanner("NTFS", Throws(new OperationCanceledException(), calls), Returns(Tree(), calls, "walk"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scanner.ScanAsync(Drive, _ => { }, null, CancellationToken.None));

        Assert.Equal(["ntfs-attempt"], calls);
    }

    [Fact]
    public async Task AFormatLookupThatFailsIsLoggedAndTheDirectoryWalkIsUsed()
    {
        var log = new List<string>();
        var calls = new List<string>();
        var scanner = new AnalyzerScanner(Returns(Tree(), calls, "ntfs"), Returns(Tree(), calls, "walk"), _ => throw new IOException("The device is not ready"));

        var outcome = await scanner.ScanAsync(Drive, log.Add, null, CancellationToken.None);

        Assert.Equal("Directory walk", outcome.EngineName);
        Assert.Contains(log, line => line.Contains("not ready"));
    }

    [Fact]
    public async Task TheOutcomeCountsEveryItemBelowTheRootAndTimesTheScan()
    {
        var scanner = Scanner("exFAT", Returns(Tree()), Returns(Tree()));

        var outcome = await scanner.ScanAsync(Drive, _ => { }, null, CancellationToken.None);

        Assert.Equal(3, outcome.ItemCount);
        Assert.True(outcome.Elapsed > TimeSpan.Zero);
        Assert.Equal(@"C:\", outcome.Root.FullPath);
    }

    [Fact]
    public async Task ALargeNtfsDriveOnThe32BitBuildUsesTheDirectoryWalkAndTheLogSaysWhy()
    {
        var calls = new List<string>();
        var log = new List<string>();
        var scanner = new AnalyzerScanner(Returns(Tree(), calls, "ntfs"), Returns(Tree(), calls, "walk"), _ => "NTFS",
            new ScanEnvironment(Is64BitProcess: false, Is64BitOperatingSystem: false), _ => 813L * 1024 * 1024 * 1024);

        var outcome = await scanner.ScanAsync(Drive, log.Add, null, CancellationToken.None);

        Assert.Equal(["walk"], calls);
        Assert.Equal("Directory walk", outcome.EngineName);
        Assert.Contains(log, line => line.Contains("32-bit") && line.Contains("directory walk"));
    }

    [Fact]
    public async Task ASmallNtfsDriveOnThe32BitBuildStillUsesTheFastScan()
    {
        var calls = new List<string>();
        var scanner = new AnalyzerScanner(Returns(Tree(), calls, "ntfs"), Returns(Tree(), calls, "walk"), _ => "NTFS",
            new ScanEnvironment(Is64BitProcess: false, Is64BitOperatingSystem: false), _ => 100L * 1024 * 1024 * 1024);

        await scanner.ScanAsync(Drive, _ => { }, null, CancellationToken.None);

        Assert.Equal(["ntfs"], calls);
    }

    [Fact]
    public async Task The32BitBuildOn64BitWindowsLogsTheRedirectionWarning()
    {
        var log = new List<string>();
        var scanner = new AnalyzerScanner(Returns(Tree()), Returns(Tree()), _ => "NTFS",
            new ScanEnvironment(Is64BitProcess: false, Is64BitOperatingSystem: true), _ => 1024);

        await scanner.ScanAsync(Drive, log.Add, null, CancellationToken.None);

        Assert.Contains(log, line => line.Contains("32-bit build on 64-bit Windows"));
    }

    [Fact]
    public async Task AUsedSpaceLookupThatFailsOnThe32BitBuildFallsBackToTheDirectoryWalk()
    {
        var calls = new List<string>();
        var log = new List<string>();
        var scanner = new AnalyzerScanner(Returns(Tree(), calls, "ntfs"), Returns(Tree(), calls, "walk"), _ => "NTFS",
            new ScanEnvironment(Is64BitProcess: false, Is64BitOperatingSystem: false), _ => throw new IOException("The device is not ready"));

        await scanner.ScanAsync(Drive, log.Add, null, CancellationToken.None);

        Assert.Equal(["walk"], calls);
        Assert.Contains(log, line => line.Contains("not ready"));
    }

    [Fact]
    public async Task AFileIsNotScannable()
    {
        var scanner = Scanner("NTFS", Returns(Tree()), Returns(Tree()));
        var file = new AnalyzerTarget(@"C:\a.txt", AnalyzerTargetKind.File, @"C:\");

        await Assert.ThrowsAsync<ArgumentException>(() => scanner.ScanAsync(file, _ => { }, null, CancellationToken.None));
    }

    // Manual check: set ANALYZER_MEASURE_ROOT to a drive or folder and run this test from an elevated shell.
    // It does nothing otherwise. Read-only.
    [Fact]
    public async Task MeasureARealScanWhenAskedTo()
    {
        var root = Environment.GetEnvironmentVariable("ANALYZER_MEASURE_ROOT");
        if (string.IsNullOrWhiteSpace(root)) return;

        var target = AnalyzerPathRules.Resolve(root).Target ?? throw new InvalidOperationException($"{root} is not a drive or folder");
        var log = new List<string>();

        // ANALYZER_MEASURE_ENGINE=walk forces the directory walk, to compare its memory with the fast scan's.
        var forceWalk = string.Equals(Environment.GetEnvironmentVariable("ANALYZER_MEASURE_ENGINE"), "walk", StringComparison.OrdinalIgnoreCase);
        var scanner = forceWalk
            ? new AnalyzerScanner(new NtfsVolumeScanner().ScanAsync, new DirectoryWalkScanner().ScanAsync, _ => "FAT32")
            : new AnalyzerScanner(useFastScan: true);

        var outcome = await scanner.ScanAsync(target, line => { log.Add(line); output.WriteLine(line); }, null, CancellationToken.None);

        output.WriteLine($"Engine: {outcome.EngineName}; items: {outcome.ItemCount:N0}; size: {SizeText.Describe(outcome.Root.SizeBytes)}; time: {outcome.Elapsed.TotalSeconds:F1} s");
        output.WriteLine($"Peak working set: {Process.GetCurrentProcess().PeakWorkingSet64 / 1_048_576:N0} MB; 64-bit process: {Environment.Is64BitProcess}");
    }
}
