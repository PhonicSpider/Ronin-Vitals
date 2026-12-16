using RoninVitals.Analyzer;

namespace RoninVitals.Tests;

public sealed class DuplicateProgressTests
{
    private const long Megabyte = 1024 * 1024;
    private const long Gigabyte = 1024 * Megabyte;

    [Fact]
    public void TheLineShowsHowManyFilesAndHowMuchDataHaveBeenChecked()
    {
        var text = DuplicateProgress.Describe(checkedFiles: 2_440, totalFiles: 31_914, checkedBytes: 7 * Gigabyte, totalBytes: 217 * Gigabyte);

        Assert.Equal("Checked 2,440 of 31,914 files (7.0 GB of 217.0 GB)", text);
    }

    [Fact]
    public void ALongPauseOnOneHugeFileStillTriggersAReportByDataSize()
    {
        Assert.True(DuplicateProgress.IsDue(filesSinceReport: 3, bytesSinceReport: 300 * Megabyte));
    }

    [Fact]
    public void ManySmallFilesTriggerAReportByFileCount()
    {
        Assert.True(DuplicateProgress.IsDue(filesSinceReport: 200, bytesSinceReport: 50_000));
    }

    [Fact]
    public void ANewReportIsNotDueAfterAFewSmallFiles()
    {
        Assert.False(DuplicateProgress.IsDue(filesSinceReport: 10, bytesSinceReport: 10 * Megabyte));
    }
}
