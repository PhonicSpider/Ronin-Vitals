using RoninVitals.Analyzer;
using static RoninVitals.Tests.TreeBuilder;

namespace RoninVitals.Tests;

public class ScanReportTests
{
    private static readonly DateTimeOffset Made = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

    private static DiskNode SampleScan() => Folder(@"C:\",
        Folder(@"C:\Videos", File(@"C:\Videos\holiday.mkv", 5_368_709_120), File(@"C:\Videos\clip.mp4", 1_048_576)),
        File(@"C:\hiberfil.sys", 2_147_483_648),
        File(@"C:\notes.txt", 2_048));

    [Fact]
    public void TheTextReportNamesTheScanTheTotalTheBiggestThingsAndTheFileTypes()
    {
        var text = ScanReport.BuildText(SampleScan(), Made);

        Assert.Contains(@"Disk report for C:\", text);
        Assert.Contains("2026-12-14", text);
        Assert.Contains("7.0 GB", text);
        Assert.Contains(@"C:\Videos\holiday.mkv", text);
        Assert.Contains(".mkv", text);
        Assert.Contains("Hibernation file", text);
    }

    [Fact]
    public void TheTextReportLeavesOutWindowsPlacesThatWereNotInTheScan()
    {
        var text = ScanReport.BuildText(Folder(@"C:\Users\Sam", File(@"C:\Users\Sam\a.bin", 10)), Made);

        Assert.DoesNotContain("Where Windows keeps space", text);
    }

    [Fact]
    public void TheTextReportSaysItOnlyReadsAndUsesPlainPunctuation()
    {
        var text = ScanReport.BuildText(SampleScan(), Made);

        Assert.Contains("nothing was changed", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain('\u2014', text);
    }

    [Fact]
    public void TheCsvHasAHeaderThenTheLargestFilesWithBytesAndAnIsoDate()
    {
        var root = Folder(@"C:\", File(@"C:\small.txt", 10, new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc)), File(@"C:\big.iso", 900));

        var lines = ScanReport.BuildFileListCsv(root, count: 10).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("Path,Size on disk (bytes),Last written (UTC)", lines[0]);
        Assert.Equal(@"C:\big.iso,900,", lines[1]);
        Assert.Equal(@"C:\small.txt,10,2020-01-02 03:04:05", lines[2]);
    }

    [Fact]
    public void ACsvFieldWithACommaOrAQuoteIsQuotedSoItStaysOneColumn()
    {
        var root = Folder(@"C:\", File(@"C:\a,b ""c"".txt", 7));

        var lines = ScanReport.BuildFileListCsv(root, count: 10).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("\"C:\\a,b \"\"c\"\".txt\",7,", lines[1]);
    }

    // Excel splits on semicolons in many countries, which would turn the rest of the name into its own cell.
    [Fact]
    public void ACsvFieldWithASemicolonIsQuotedSoItStaysOneColumn()
    {
        var root = Folder(@"C:\", File(@"C:\a;=1+1.txt", 7));

        var lines = ScanReport.BuildFileListCsv(root, count: 10).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("\"C:\\a;=1+1.txt\",7,", lines[1]);
    }

    [Fact]
    public void TheCsvStopsAtTheRequestedNumberOfFiles()
    {
        var root = Folder(@"C:\", File(@"C:\a", 3), File(@"C:\b", 2), File(@"C:\c", 1));

        Assert.Equal(3, ScanReport.BuildFileListCsv(root, count: 2).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
    }
}
