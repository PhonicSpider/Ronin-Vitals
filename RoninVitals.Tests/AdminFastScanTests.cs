using System.IO;
using RoninVitals.Analyzer;
using RoninVitals.Models;
using RoninVitals.Services.Admin;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>The fast scan run by the helper: the tree has to arrive as it left, and Cancel has to reach the scan.</summary>
public class AdminFastScanTests
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    private static DiskNode Sample()
    {
        var root = new DiskNode { Name = @"C:\", FullPath = @"C:\", IsDirectory = true, SizeBytes = 30 };
        var folder = new DiskNode { Name = "Users", FullPath = @"C:\Users", IsDirectory = true, SizeBytes = 30, Parent = root, WasUnreadable = true, HasUnlistedContents = true };
        var file = new DiskNode { Name = "a.bin", FullPath = @"C:\Users\a.bin", SizeBytes = 30, Parent = folder, Attributes = FileAttributes.Compressed, LastWriteUtc = new DateTime(2026, 5, 4, 3, 2, 1, DateTimeKind.Utc) };
        file.LengthBytes = 100;
        var link = new DiskNode { Name = "Link", FullPath = @"C:\Users\Link", IsDirectory = true, IsLink = true, Parent = folder };
        folder.Children.Add(file);
        folder.Children.Add(link);
        root.Children.Add(folder);
        return root;
    }

    private static object Facts(DiskNode node) => (node.Name, node.FullPath, node.IsDirectory, node.IsLink, node.WasUnreadable,
        node.HasUnlistedContents, node.Attributes, node.SizeBytes, node.LengthBytes, node.LastWriteUtc, node.Parent?.FullPath);

    private static List<object> Flatten(DiskNode node) => [Facts(node), .. node.Children.SelectMany(Flatten)];

    [Fact]
    public void TheTreeArrivesAsItLeft()
    {
        using var stream = new MemoryStream();

        DiskTreeWire.Write(stream, Sample());
        stream.Position = 0;

        Assert.Equal(Flatten(Sample()), Flatten(DiskTreeWire.Read(stream, CancellationToken.None)));
    }

    [Fact]
    public void AVeryDeepTreeDoesNotRunOutOfStack()
    {
        var root = new DiskNode { Name = @"C:\", FullPath = @"C:\", IsDirectory = true };
        var parent = root;
        for (var depth = 0; depth < 5_000; depth++)
        {
            var child = new DiskNode { Name = "d", IsDirectory = true, Parent = parent };
            parent.Children.Add(child);
            parent = child;
        }

        using var stream = new MemoryStream();
        DiskTreeWire.Write(stream, root);
        stream.Position = 0;

        var read = DiskTreeWire.Read(stream, CancellationToken.None);
        var levels = 0;
        while (read.Children.Count > 0) { read = read.Children[0]; levels++; }
        Assert.Equal(5_000, levels);
    }

    [Theory]
    [InlineData(@"C:\", true)]
    [InlineData(@"d:\", true)]
    [InlineData(@"C:\Users", false)]
    [InlineData(@"\\server\share", false)]
    [InlineData("C:", false)]
    public void OnlyAWholeDriveCanBeAskedFor(string path, bool accepted) => Assert.Equal(accepted, AdminJobs.IsDriveRoot(path));

    [Fact]
    public void AFolderIsCutFromTheDriveScan()
    {
        var folder = RemoteFastScan.Under(Sample(), @"C:\users\");

        Assert.Equal(@"C:\Users", folder.FullPath);
        Assert.Null(folder.Parent);
        Assert.Equal(2, folder.Children.Count);
        Assert.Throws<DirectoryNotFoundException>(() => RemoteFastScan.Under(Sample(), @"C:\Nowhere"));
    }

    private static AdminSession SessionWith(Func<string, Action<AdminReply>, CancellationToken, AdminOutcome> scan) =>
        new(new AdminHelperTests.InProcessHelper(AdminJobs.Checked(new Dictionary<string, AdminJobs.Job>
        {
            [AdminJobs.FastScan] = new(Stream: (argument, send, cancel) => scan(argument!, send, cancel), Accepts: AdminJobs.IsDriveRoot),
        })));

    [Fact]
    public async Task AScanRunsInTheHelper_WithItsLogAndItsTree()
    {
        using var session = SessionWith((_, send, _) =>
        {
            send(new AdminReply(Progress: "[MFT] reading"));
            send(new AdminReply(Progress: "items", Count: 2));
            return new AdminOutcome(new AdminReply(ExitCode: 0), stream => DiskTreeWire.Write(stream, Sample()));
        });
        var log = new List<string>();
        var counts = new List<long>();

        var root = await new RemoteFastScan(session).ScanAsync(@"C:\Users", log.Add, new Collect(counts), CancellationToken.None);

        Assert.Equal(@"C:\Users", root.FullPath);
        Assert.Contains("[MFT] reading", log);
        Assert.Equal([2], counts);
        Assert.True(session.IsOn);
    }

    private sealed class Collect(List<long> counts) : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value) => counts.Add(value.ItemsCounted);
    }

    [Fact]
    public async Task CancelReachesTheScan_AndTheHelperStaysForTheNextJob()
    {
        var runs = 0;
        using var started = new ManualResetEventSlim();
        using var session = SessionWith((_, _, cancel) =>
        {
            if (++runs > 1) return new AdminOutcome(new AdminReply(ExitCode: 0), stream => DiskTreeWire.Write(stream, Sample()));
            started.Set();
            cancel.WaitHandle.WaitOne(Soon);
            cancel.ThrowIfCancellationRequested();
            return new AdminOutcome(new AdminReply(Error: "was not cancelled"));
        });
        using var stop = new CancellationTokenSource();
        var scanner = new RemoteFastScan(session);

        var scan = scanner.ScanAsync(@"C:\", _ => { }, null, stop.Token);
        Assert.True(started.Wait(Soon));
        stop.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scan.WaitAsync(Soon));
        Assert.Equal(@"C:\", (await scanner.ScanAsync(@"C:\", _ => { }, null, CancellationToken.None).WaitAsync(Soon)).FullPath);
    }

    [Fact]
    public async Task ADeclinedPrompt_IsAnError_SoTheOrdinaryScanCanTakeOver()
    {
        var helper = new AdminHelperTests.InProcessHelper(AdminJobs.Checked(new Dictionary<string, AdminJobs.Job>())) { Declines = true };
        using var session = new AdminSession(helper);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new RemoteFastScan(session).ScanAsync(@"C:\", _ => { }, null, CancellationToken.None));

        Assert.Contains("declined", error.Message);
    }

    [Fact]
    public async Task TheOrdinaryScanIsTheDefault()
    {
        var calls = new List<string>();
        ScanEngine Engine(string name) => (_, _, _, _) => { calls.Add(name); return Task.FromResult(Sample()); };
        var scanner = new AnalyzerScanner(Engine("ntfs"), Engine("walk"), _ => "NTFS", useFastScan: false);

        await scanner.ScanAsync(new AnalyzerTarget(@"C:\", AnalyzerTargetKind.Drive, @"C:\"), _ => { }, null, CancellationToken.None);

        Assert.Equal(["walk"], calls);
    }
}
