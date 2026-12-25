using System.Diagnostics;
using System.IO;
using RoninVitals.Services;
using RoninVitals.Services.Admin;

namespace RoninVitals.Analyzer;

internal delegate Task<DiskNode> ScanEngine(string rootPath, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken);

/// <summary>
/// Picks how to scan: the fast NTFS scan where it works, the directory walk everywhere else and whenever the fast scan fails.
/// Everything it does is written to the log, so the person can see why a scan took the route it did.
/// </summary>
public sealed class AnalyzerScanner : IAnalyzerScanner
{
    internal const string FastScanName = "NTFS fast scan";
    internal const string DirectoryWalkName = "Directory walk";

    private readonly ScanEngine _scanNtfs;
    private readonly ScanEngine _scanDirectories;
    private readonly Func<string, string?> _formatOfDrive;
    private readonly ScanEnvironment _environment;
    private readonly Func<string, long> _usedBytesOfDrive;

    private readonly bool _useFastScan;

    /// <summary>The ordinary scan, which needs no special rights; with <paramref name="useFastScan"/>, the NTFS fast scan where it works.</summary>
    public AnalyzerScanner(bool useFastScan = false)
        : this(FastEngine(), new DirectoryWalkScanner().ScanAsync, DriveFormatOf, ScanEnvironment.Current, UsedBytes)
    {
        _useFastScan = useFastScan;
    }

    private static ScanEngine FastEngine() => ElevationService.IsElevated
        ? new NtfsVolumeScanner().ScanAsync
        : new RemoteFastScan(AdminAccess.Session).ScanAsync;

    internal AnalyzerScanner(ScanEngine scanNtfs, ScanEngine scanDirectories, Func<string, string?> formatOfDrive, bool useFastScan = true)
        : this(scanNtfs, scanDirectories, formatOfDrive, new ScanEnvironment(Is64BitProcess: true, Is64BitOperatingSystem: true), _ => 0)
    {
        _useFastScan = useFastScan;
    }

    internal AnalyzerScanner(ScanEngine scanNtfs, ScanEngine scanDirectories, Func<string, string?> formatOfDrive, ScanEnvironment environment, Func<string, long> usedBytesOfDrive)
    {
        _scanNtfs = scanNtfs;
        _scanDirectories = scanDirectories;
        _formatOfDrive = formatOfDrive;
        _environment = environment;
        _usedBytesOfDrive = usedBytesOfDrive;
        _useFastScan = true;
    }

    private static string DriveFormatOf(string root)
    {
        var drive = new DriveInfo(root);
        return DescribeFormat(drive.DriveType, () => drive.DriveFormat);
    }

    /// <summary>A mapped drive reports the far computer's format, but its file table can't be read from here.</summary>
    internal static string DescribeFormat(DriveType type, Func<string> format) =>
        type == DriveType.Network ? $"{format()} on another computer" : format();

    private static long UsedBytes(string driveRoot)
    {
        var drive = new DriveInfo(driveRoot);
        return drive.TotalSize - drive.TotalFreeSpace;
    }

    public async Task<ScanOutcome> ScanAsync(AnalyzerTarget target, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        if (target.Kind == AnalyzerTargetKind.File) throw new ArgumentException("A file can't be scanned. Give a drive or a folder.", nameof(target));

        var clock = Stopwatch.StartNew();
        var result = await ScanWithBestEngineAsync(target, writeLog, progress, cancellationToken);
        return new ScanOutcome(result.Root, result.EngineName, clock.Elapsed, CountBelow(result.Root));
    }

    private async Task<EngineResult> ScanWithBestEngineAsync(AnalyzerTarget target, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        if (target.Kind == AnalyzerTargetKind.Folder && FileSystemHelpers.PassesThroughLink(target.FullPath))
        {
            writeLog($"[Engine] {target.FullPath} is, or sits inside, a link or mount point, which the fast scan can't follow. Using the directory walk.");
        }
        else if (_useFastScan && ShouldUseFastScan(target.DriveRoot, writeLog))
        {
            writeLog($"[Engine] {target.DriveRoot} is NTFS. Using the fast scan.");
            try
            {
                return new EngineResult(await _scanNtfs(target.FullPath, writeLog, progress, cancellationToken), FastScanName);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (OutOfMemoryException)
            {
                writeLog("[Engine] The fast scan ran out of memory on this drive. Using the directory walk instead.");
            }
            catch (Exception exception)
            {
                writeLog($"[Engine] The fast scan failed ({exception.Message}). Using the directory walk instead.");
            }
        }

        return new EngineResult(await _scanDirectories(target.FullPath, writeLog, progress, cancellationToken), DirectoryWalkName);
    }

    private bool ShouldUseFastScan(string driveRoot, Action<string> writeLog)
    {
        try
        {
            var format = _formatOfDrive(driveRoot);
            writeLog($"[Engine] {driveRoot} is formatted as {format}.");
            var isNtfs = string.Equals(format, "NTFS", StringComparison.OrdinalIgnoreCase);

            // The size only matters to the 32-bit rule, so the 64-bit build never reads it.
            var usedBytes = isNtfs && !_environment.Is64BitProcess ? _usedBytesOfDrive(driveRoot) : 0;
            var advice = ScanPolicy.Advise(_environment, isNtfs, usedBytes, driveRoot);
            foreach (var note in advice.Notes) writeLog(note);
            return advice.UseFastScan;
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException)
        {
            writeLog($"[Engine] Could not read the format or size of {driveRoot} ({exception.Message}). Using the directory walk.");
            return false;
        }
    }

    private sealed record EngineResult(DiskNode Root, string EngineName);

    // Counts files and folders below the root, not the root itself.
    private static long CountBelow(DiskNode root)
    {
        long count = 0;
        var pending = new Stack<DiskNode>(root.Children);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            count++;
            foreach (var child in node.Children) pending.Push(child);
        }

        return count;
    }
}
