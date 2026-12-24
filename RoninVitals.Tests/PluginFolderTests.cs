using RoninVitals.Modules;
using RoninVitals.ViewModels;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>Add-ons live in a Plugins folder, and a skipped one is said out loud.</summary>
public class PluginFolderTests
{
    [Fact]
    public void AnInstalledCopyLooksOnlyInItsPluginsFolder() =>
        Assert.Equal([@"C:\Apps\Ronin Vitals\Plugins"], ModuleHost.FoldersFor(@"C:\Apps\Ronin Vitals", @"C:\Apps\Ronin Vitals\app"));

    [Fact]
    public void ASingleFileAlsoTakesOneBesideItself() =>
        Assert.Equal([@"C:\Downloads\Plugins", @"C:\Downloads"], ModuleHost.FoldersFor(null, @"C:\Downloads"));

    [Fact]
    public void ASkippedAddOnIsShownOnTheHomeScreen()
    {
        var home = new HomeViewModel(_ => { }, () => { }, addOnProblems: ["The add-on was not loaded."]);

        Assert.True(home.HasAddOnNotice);
        Assert.Equal("The add-on was not loaded.", home.AddOnNotice);
        Assert.False(home.CanCheckFiles);
    }
}
