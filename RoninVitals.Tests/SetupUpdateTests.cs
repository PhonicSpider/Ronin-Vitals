using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>Updating an installed copy, and moving a single-file copy to it, both by running the release's signed setup.</summary>
public class SetupUpdateTests
{
    private const string Download = "https://github.com/PhonicSpider/Ronin-Vitals/releases/download/v0.5.0/";
    private static readonly string Hash = new('a', 64);

    private static ReleaseInfo Release(params string[] names) => new("v0.5.0",
        "https://github.com/PhonicSpider/Ronin-Vitals/releases/tag/v0.5.0", "", false, false,
        [.. names.Select(name => new ReleaseAsset(name, Download + name, 100, null))]);

    [Fact]
    public void TheSetupHasItsOwnName_SoOldCopiesNeverDownloadIt()
    {
        var setup = AppUpdateRules.SetupName(new Version(0, 5, 0), "win-x64");

        Assert.Equal("RoninVitals-0.5.0-win-x64-setup.exe", setup);
        Assert.NotEqual(AppUpdateRules.PackageName(new Version(0, 5, 0), "win-x64"), setup);
    }

    [Fact]
    public void AChecksumLineForAnotherSetupIsIgnored() =>
        Assert.Null(AppUpdateRules.ParseSha256($"{Hash}  RoninVitals-0.5.0-win-x86-setup.exe", "RoninVitals-0.5.0-win-x64-setup.exe"));

    [Theory]
    [InlineData("0.4.0", true)]
    [InlineData("0.5.0", false)]
    public void AnInstalledCopyIsOfferedOnlyANewerSetup(string running, bool offered)
    {
        var update = AppUpdateRules.FindSetup(Release("RoninVitals-0.5.0-win-x64-setup.exe"), Version.Parse(running), Hash, "win-x64", move: false);

        Assert.Equal(offered, update is { IsSetup: true, IsMove: false });
    }

    [Theory]
    [InlineData("0.5.0", true)]
    [InlineData("0.6.0", false)]
    public void ASingleFileCopyIsOfferedTheMove_EvenToTheSameVersion_ButNeverBackwards(string running, bool offered)
    {
        var update = AppUpdateRules.FindSetup(Release("RoninVitals-0.5.0-win-x64-setup.exe"), Version.Parse(running), Hash, "win-x64", move: true);

        Assert.Equal(offered, update is { IsSetup: true, IsMove: true });
    }

    [Fact]
    public void UpdatingAnInstalledCopyIsSilent_AndKeepsItWhereItIs()
    {
        var arguments = SetupRules.Arguments(new SetupTarget(@"D:\Tools\Ronin Vitals", Portable: false, AddOnFolder: null));

        Assert.Equal(["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", @"/DIR=D:\Tools\Ronin Vitals", "/TASKS="], arguments);
        Assert.Contains("/TASKS=portable", SetupRules.Arguments(new SetupTarget(@"E:\Ronin Vitals", Portable: true, AddOnFolder: null)));
    }

    [Fact]
    public void MovingAsksWhereToInstall_AndBringsAddOnsAlong()
    {
        var arguments = SetupRules.Arguments(new SetupTarget(ExistingRoot: null, Portable: false, AddOnFolder: @"C:\Users\A\Downloads"));

        Assert.Equal([@"/ADDONS=C:\Users\A\Downloads"], arguments);
    }
}
