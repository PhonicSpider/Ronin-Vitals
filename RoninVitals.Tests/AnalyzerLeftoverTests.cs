using System.IO;
using RoninVitals.Analyzer;
using Xunit;

namespace RoninVitals.Tests;

public class AnalyzerLeftoverTests
{
    [Theory]
    [InlineData("//?/C:/Windows")]
    [InlineData("//./PhysicalDrive0")]
    [InlineData(@"\/?\C:\Windows")]
    public void DevicePathsTypedWithForwardSlashesAreRefusedToo(string typed)
    {
        var result = AnalyzerPathRules.Resolve(typed);

        Assert.Null(result.Target);
        Assert.StartsWith("That kind of path can't be scanned.", result.Problem);
    }

    [Fact]
    public void AMappedNetworkDriveIsNotTakenForALocalNtfsOne() =>
        Assert.Equal("NTFS on another computer", AnalyzerScanner.DescribeFormat(DriveType.Network, () => "NTFS"));

    [Fact]
    public void ALocalDriveKeepsItsFormat() => Assert.Equal("NTFS", AnalyzerScanner.DescribeFormat(DriveType.Fixed, () => "NTFS"));
}
