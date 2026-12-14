using System.IO;
using RoninVitals.Analyzer;

namespace RoninVitals.Tests;

public class DriveChoiceRulesTests
{
    [Theory]
    [InlineData(DriveType.Fixed, true, 1000L, true)]
    [InlineData(DriveType.Removable, true, 1000L, true)]
    [InlineData(DriveType.Fixed, false, 1000L, false)]
    [InlineData(DriveType.Fixed, true, 0L, false)]
    [InlineData(DriveType.Removable, true, 0L, false)]
    [InlineData(DriveType.Network, true, 1000L, false)]
    [InlineData(DriveType.CDRom, true, 1000L, false)]
    [InlineData(DriveType.Ram, true, 1000L, false)]
    [InlineData(DriveType.NoRootDirectory, true, 1000L, false)]
    public void OnlyReadyLocalDrivesWithRoomAreOffered(DriveType type, bool isReady, long totalBytes, bool expected) =>
        Assert.Equal(expected, DriveChoiceRules.IsScannable(type, isReady, totalBytes));

    [Fact]
    public void ADriveThatIsNotLocalIsRejectedWithoutBeingReadAtAll()
    {
        var choice = DriveChoiceRules.ChooseOne(DriveType.CDRom, () => throw new Xunit.Sdk.XunitException("the disc was read"), () => 1, () => @"D:\", () => "Disc");

        Assert.Null(choice);
    }

    [Fact]
    public void AReadyFixedDriveIsOffered()
    {
        var choice = DriveChoiceRules.ChooseOne(DriveType.Fixed, () => true, () => 1_000, () => @"C:\", () => "Windows");

        Assert.Equal(@"C:\", choice!.Root);
    }

    [Fact]
    public void ADriveReadsWithItsLabelAndSize() =>
        Assert.Equal(@"C:\ (Windows, 500.0 GB)", DriveChoiceRules.Describe(@"C:\", "Windows", 536_870_912_000).ToString());

    [Fact]
    public void ADriveWithNoLabelReadsWithJustItsSize() =>
        Assert.Equal(@"D:\ (500.0 GB)", DriveChoiceRules.Describe(@"D:\", "", 536_870_912_000).ToString());

    [Fact]
    public void ListingTheRealDrivesDoesNotThrowAndKeepsOnlyScannableOnesInLetterOrder()
    {
        var choices = DriveChoiceRules.Choose(DriveInfo.GetDrives());

        Assert.All(choices, choice => Assert.True(choice.TotalBytes > 0));
        Assert.Equal(choices.OrderBy(choice => choice.Root, StringComparer.OrdinalIgnoreCase).Select(choice => choice.Root), choices.Select(choice => choice.Root));
    }
}
