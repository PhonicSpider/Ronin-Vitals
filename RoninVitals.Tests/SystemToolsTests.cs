using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class SystemToolsTests
{
    private const string WindowsFolder = @"C:\Windows";
    private const string System32 = @"C:\Windows\System32";

    [Theory]
    [InlineData("sfc.exe", @"C:\Windows\System32\sfc.exe")]
    [InlineData("dism", @"C:\Windows\System32\dism.exe")]
    [InlineData("netsh", @"C:\Windows\System32\netsh.exe")]
    [InlineData("POWERCFG", @"C:\Windows\System32\POWERCFG.exe")]
    public void ABareNameBecomesItsPlaceInTheSystemFolder(string tool, string expected) =>
        Assert.Equal(expected, SystemTools.Resolve(tool, System32));

    [Theory]
    [InlineData("powershell.exe")]
    [InlineData("powershell")]
    [InlineData("PowerShell.EXE")]
    public void PowerShellIsFoundInItsOwnFolder(string name) =>
        Assert.Equal(@"C:\Windows\System32\WindowsPowerShell\v1.0\" + (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe"), SystemTools.Resolve(name, System32));

    [Fact]
    public void AThirtyTwoBitAppOnSixtyFourBitWindowsGetsTheRealSystemTool()
    {
        var systemFolder = SystemTools.NativeSystemDirectoryFor(true, WindowsFolder, @"C:\Windows\SysWOW64");

        Assert.Equal(@"C:\Windows\Sysnative\sfc.exe", SystemTools.Resolve("sfc.exe", systemFolder));
    }

    [Fact]
    public void AToolThatIsNotInTheSystemFolderStillGetsThatPathSoItFailsInsteadOfBeingSearchedFor() =>
        Assert.Equal(@"C:\Windows\System32\notthere.exe", SystemTools.Resolve("notthere", System32));

    [Theory]
    [InlineData(@"C:\Tools\sfc.exe")]
    [InlineData(@"tools\sfc.exe")]
    [InlineData("C:/Tools/sfc.exe")]
    public void ANameThatAlreadyHasAFolderIsNeverRewritten(string path) =>
        Assert.Equal(path, SystemTools.Resolve(path, System32));

    [Fact]
    public void NativeSystemDirectory_AThirtyTwoBitAppOnSixtyFourBitWindowsUsesTheAliasForTheRealSystem32() =>
        Assert.Equal(@"C:\Windows\Sysnative", SystemTools.NativeSystemDirectoryFor(true, WindowsFolder, @"C:\Windows\SysWOW64"));

    [Fact]
    public void NativeSystemDirectory_EverythingElseUsesTheNormalSystemFolder() =>
        Assert.Equal(System32, SystemTools.NativeSystemDirectoryFor(false, WindowsFolder, System32));
}
