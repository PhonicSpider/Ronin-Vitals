using RoninVitals.Analyzer;

namespace RoninVitals.Tests;

public class ScanPolicyTests
{
    private const long Gigabyte = 1024L * 1024 * 1024;
    private static readonly ScanEnvironment Process64 = new(Is64BitProcess: true, Is64BitOperatingSystem: true);
    private static readonly ScanEnvironment Process32On64 = new(Is64BitProcess: false, Is64BitOperatingSystem: true);
    private static readonly ScanEnvironment Process32On32 = new(Is64BitProcess: false, Is64BitOperatingSystem: false);

    [Fact]
    public void The64BitBuildAlwaysUsesTheFastScanOnNtfsHoweverBigTheDrive()
    {
        var advice = ScanPolicy.Advise(Process64, isNtfs: true, usedBytes: 8000 * Gigabyte, driveRoot: @"D:\");

        Assert.True(advice.UseFastScan);
        Assert.Empty(advice.Notes);
    }

    [Fact]
    public void ADriveThatIsNotNtfsNeverUsesTheFastScan() =>
        Assert.False(ScanPolicy.Advise(Process64, isNtfs: false, usedBytes: Gigabyte, driveRoot: @"E:\").UseFastScan);

    [Fact]
    public void The32BitBuildKeepsTheFastScanForADriveWithModestUse()
    {
        var advice = ScanPolicy.Advise(Process32On32, isNtfs: true, usedBytes: 200 * Gigabyte, driveRoot: @"C:\");

        Assert.True(advice.UseFastScan);
        Assert.Empty(advice.Notes);
    }

    [Fact]
    public void The32BitBuildSendsALargeNtfsDriveToTheDirectoryWalkAndSaysWhy()
    {
        var advice = ScanPolicy.Advise(Process32On32, isNtfs: true, usedBytes: 813 * Gigabyte, driveRoot: @"C:\");

        Assert.False(advice.UseFastScan);
        var note = Assert.Single(advice.Notes);
        Assert.Contains("32-bit", note);
        Assert.Contains("C:\\", note);
        Assert.Contains("directory walk", note);
    }

    [Fact]
    public void TheLimitIsFiveHundredGigabytesOfUsedSpace()
    {
        Assert.True(ScanPolicy.Advise(Process32On32, true, ScanPolicy.FastScanLimitFor32BitBytes, @"C:\").UseFastScan);
        Assert.False(ScanPolicy.Advise(Process32On32, true, ScanPolicy.FastScanLimitFor32BitBytes + 1, @"C:\").UseFastScan);
        Assert.Equal(500 * Gigabyte, ScanPolicy.FastScanLimitFor32BitBytes);
    }

    [Fact]
    public void The32BitBuildOn64BitWindowsWarnsThatSystemFoldersAreRedirected()
    {
        var advice = ScanPolicy.Advise(Process32On64, isNtfs: true, usedBytes: 100 * Gigabyte, driveRoot: @"C:\");

        Assert.True(advice.UseFastScan);
        var note = Assert.Single(advice.Notes);
        Assert.Contains("32-bit build on 64-bit Windows", note);
        Assert.Contains("System32", note);
    }

    [Fact]
    public void ALargeDriveOn32BitOn64BitWindowsGetsBothNotes()
    {
        var advice = ScanPolicy.Advise(Process32On64, isNtfs: true, usedBytes: 900 * Gigabyte, driveRoot: @"C:\");

        Assert.False(advice.UseFastScan);
        Assert.Equal(2, advice.Notes.Count);
    }
}
