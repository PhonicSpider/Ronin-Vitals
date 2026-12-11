using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class SystemToolsTests
{
    private const string WindowsFolder = @"C:\Windows";

    private static bool Everything(string path) => true;
    private static bool Nothing(string path) => false;

    [Theory]
    [InlineData("sfc.exe", @"C:\Windows\Sysnative\sfc.exe")]
    [InlineData("dism", @"C:\Windows\Sysnative\dism.exe")]
    [InlineData("netsh", @"C:\Windows\Sysnative\netsh.exe")]
    public void AThirtyTwoBitAppOnSixtyFourBitWindowsLaunchesTheRealSystemTool(string tool, string expected) =>
        Assert.Equal(expected, SystemTools.Resolve(tool, isThirtyTwoBitOnSixtyFourBit: true, WindowsFolder, Everything));

    [Fact]
    public void PowerShellIsFoundInItsOwnFolderUnderTheAlias() =>
        Assert.Equal(
            @"C:\Windows\Sysnative\WindowsPowerShell\v1.0\powershell.exe",
            SystemTools.Resolve("powershell.exe", true, WindowsFolder, path => path.Contains("WindowsPowerShell")));

    [Theory]
    [InlineData(false)]
    public void EverythingElseKeepsTheNameAsGiven(bool isThirtyTwoBitOnSixtyFourBit) =>
        Assert.Equal("sfc.exe", SystemTools.Resolve("sfc.exe", isThirtyTwoBitOnSixtyFourBit, WindowsFolder, Everything));

    [Fact]
    public void AToolThatIsNotThereKeepsItsNameSoTheNormalErrorShows() =>
        Assert.Equal("sfc.exe", SystemTools.Resolve("sfc.exe", true, WindowsFolder, Nothing));

    [Fact]
    public void AFullPathIsNeverRewritten() =>
        Assert.Equal(@"C:\Tools\sfc.exe", SystemTools.Resolve(@"C:\Tools\sfc.exe", true, WindowsFolder, Everything));

    [Fact]
    public void NativeSystemDirectory_AThirtyTwoBitAppOnSixtyFourBitWindowsUsesTheAliasForTheRealSystem32() =>
        Assert.Equal(@"C:\Windows\Sysnative", SystemTools.NativeSystemDirectoryFor(true, WindowsFolder, @"C:\Windows\SysWOW64"));

    [Fact]
    public void NativeSystemDirectory_EverythingElseUsesTheNormalSystemFolder() =>
        Assert.Equal(@"C:\Windows\System32", SystemTools.NativeSystemDirectoryFor(false, WindowsFolder, @"C:\Windows\System32"));
}
