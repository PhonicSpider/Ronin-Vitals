using RoninVitals.Analyzer;
using static RoninVitals.Tests.TreeBuilder;

namespace RoninVitals.Tests;

public class WindowsSpaceRulesTests
{
    private static WindowsSpaceFinding Of(IEnumerable<WindowsSpaceFinding> findings, string id) => findings.Single(finding => finding.Location.Id == id);

    [Fact]
    public void EveryLocationHasAnIdATitleAnExplanationAndAdvice()
    {
        Assert.All(WindowsSpaceRules.Locations, location =>
        {
            Assert.False(string.IsNullOrWhiteSpace(location.Id));
            Assert.False(string.IsNullOrWhiteSpace(location.Title), $"{location.Id} has no title");
            Assert.False(string.IsNullOrWhiteSpace(location.Explanation), $"{location.Id} has no explanation");
            Assert.False(string.IsNullOrWhiteSpace(location.Advice), $"{location.Id} has no advice");
            Assert.False(string.IsNullOrWhiteSpace(location.RelativePath), $"{location.Id} has no path");
        });
        Assert.Equal(WindowsSpaceRules.Locations.Count, WindowsSpaceRules.Locations.Select(location => location.Id).Distinct().Count());
    }

    [Fact]
    public void ADriveScanFindsTheHibernationFileAndTheWindowsFoldersWithTheirSizes()
    {
        var root = Folder(@"C:\",
            File(@"C:\hiberfil.sys", 6_000),
            Folder(@"C:\Windows", Folder(@"C:\Windows\WinSxS", File(@"C:\Windows\WinSxS\a.dll", 9_000)), Folder(@"C:\Windows\Temp", File(@"C:\Windows\Temp\x.tmp", 40))));

        var findings = WindowsSpaceRules.Find(root);

        Assert.Equal(6_000, Of(findings, "hibernation").SizeBytes);
        Assert.Equal(9_000, Of(findings, "component-store").SizeBytes);
        Assert.Equal(40, Of(findings, "windows-temp").SizeBytes);
        Assert.True(Of(findings, "hibernation").WasFound);
    }

    [Fact]
    public void ALocationThatIsNotThereIsReportedAsNotFoundWithNoSize()
    {
        var findings = WindowsSpaceRules.Find(Folder(@"C:\", File(@"C:\readme.txt", 5)));

        var hibernation = Of(findings, "hibernation");
        Assert.False(hibernation.WasFound);
        Assert.Equal(0, hibernation.SizeBytes);
        Assert.Equal(WindowsSpaceRules.Locations.Count, findings.Count);
    }

    [Fact]
    public void AScanOfAFolderOutsideTheWindowsPlacesFindsNothingAndDoesNotGuess()
    {
        var root = Folder(@"C:\Users\Sam\Downloads", File(@"C:\Users\Sam\Downloads\big.iso", 50_000));

        Assert.All(WindowsSpaceRules.Find(root), finding => Assert.False(finding.WasFound));
    }

    [Fact]
    public void AScanOfTheWindowsFolderStillFindsThePlacesInsideIt()
    {
        var root = Folder(@"C:\Windows", Folder(@"C:\Windows\SoftwareDistribution", Folder(@"C:\Windows\SoftwareDistribution\Download", File(@"C:\Windows\SoftwareDistribution\Download\u.cab", 700))));

        Assert.Equal(700, Of(WindowsSpaceRules.Find(root), "update-download-cache").SizeBytes);
    }

    [Fact]
    public void NamesAreMatchedWithoutRegardToCase()
    {
        var root = Folder(@"C:\", File(@"C:\HIBERFIL.SYS", 12), Folder(@"C:\WINDOWS.OLD", File(@"C:\WINDOWS.OLD\a", 88)));

        var findings = WindowsSpaceRules.Find(root);

        Assert.Equal(12, Of(findings, "hibernation").SizeBytes);
        Assert.Equal(88, Of(findings, "previous-windows").SizeBytes);
    }

    [Fact]
    public void EveryPersonsTempFolderIsAddedUp()
    {
        var root = Folder(@"C:\", Folder(@"C:\Users",
            Folder(@"C:\Users\Sam", Folder(@"C:\Users\Sam\AppData", Folder(@"C:\Users\Sam\AppData\Local", Folder(@"C:\Users\Sam\AppData\Local\Temp", File(@"C:\Users\Sam\AppData\Local\Temp\a.tmp", 100))))),
            Folder(@"C:\Users\Alex", Folder(@"C:\Users\Alex\AppData", Folder(@"C:\Users\Alex\AppData\Local", Folder(@"C:\Users\Alex\AppData\Local\Temp", File(@"C:\Users\Alex\AppData\Local\Temp\b.tmp", 250)))))));

        var userTemp = Of(WindowsSpaceRules.Find(root), "user-temp");

        Assert.Equal(350, userTemp.SizeBytes);
        Assert.Equal(2, userTemp.Nodes.Count);
    }

    [Fact]
    public void ScanningOneUsersFolderStillFindsThatUsersTempFolder()
    {
        var root = Folder(@"C:\Users\Sam", Folder(@"C:\Users\Sam\AppData", Folder(@"C:\Users\Sam\AppData\Local", Folder(@"C:\Users\Sam\AppData\Local\Temp", File(@"C:\Users\Sam\AppData\Local\Temp\a.tmp", 100)))));

        var userTemp = Of(WindowsSpaceRules.Find(root), "user-temp");

        Assert.True(userTemp.WasFound);
        Assert.Equal(100, userTemp.SizeBytes);
    }

    [Fact]
    public void ScanningTheTempFolderItselfFindsIt()
    {
        var root = Folder(@"C:\Users\Sam\AppData\Local\Temp", File(@"C:\Users\Sam\AppData\Local\Temp\a.tmp", 100));

        Assert.Equal(100, Of(WindowsSpaceRules.Find(root), "user-temp").SizeBytes);
    }
}
