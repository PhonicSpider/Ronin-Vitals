using RoninVitals.Analyzer;

namespace RoninVitals.Tests;

public class SizeTextTests
{
    [Theory]
    [InlineData(0L, "0 KB")]
    [InlineData(1024L, "1 KB")]
    [InlineData(1536L, "2 KB")]
    [InlineData(1_048_576L, "1 MB")]
    [InlineData(1_073_741_824L, "1.0 GB")]
    [InlineData(8_700_000_000L, "8.1 GB")]
    [InlineData(1_099_511_627_776L, "1.0 TB")]
    public void SizesAreDescribedInBinaryUnitsTheWayExplorerShowsThem(long bytes, string expected) =>
        Assert.Equal(expected, SizeText.Describe(bytes));
}
