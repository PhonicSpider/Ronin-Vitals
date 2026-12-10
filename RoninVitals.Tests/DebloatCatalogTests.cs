using System.Text.RegularExpressions;
using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.Tests;

/// <summary>Guard rails for the item list, so a later addition can't break Windows or leave a line unexplained.</summary>
public class DebloatCatalogTests
{
    private static IReadOnlyList<DebloatItem> Items => DebloatCatalog.Items;

    [Fact]
    public void EveryItem_HasAUniqueId() =>
        Assert.Equal(Items.Count, Items.Select(item => item.Id).Distinct().Count());

    [Fact]
    public void EveryItem_SaysWhatItIsAndWhatYouLose() =>
        Assert.All(Items, item =>
        {
            Assert.False(string.IsNullOrWhiteSpace(item.Name), item.Id);
            Assert.False(string.IsNullOrWhiteSpace(item.Description), item.Id);
            Assert.False(string.IsNullOrWhiteSpace(item.WhatYouLose), item.Id);
        });

    [Fact]
    public void EveryItem_IsEitherAnAppOrASetting() =>
        Assert.All(Items, item => Assert.True(item.PackageNames.Count > 0 ^ item.Settings.Count > 0, item.Id));

    [Fact]
    public void EveryGroup_HasSomethingInIt() =>
        Assert.All(Enum.GetValues<DebloatGroup>(), group => Assert.Contains(Items, item => item.Group == group));

    [Fact]
    public void PackageNames_AreSafeToPutInACommand() =>
        Assert.All(Items.SelectMany(item => item.PackageNames), name =>
            Assert.Matches(new Regex(@"^[A-Za-z0-9][A-Za-z0-9._-]*\*?$"), name));

    [Theory]
    [InlineData("Microsoft.WindowsStore")]
    [InlineData("Microsoft.MicrosoftEdge.Stable")]
    [InlineData("Microsoft.SecHealthUI")]
    [InlineData("Microsoft.XboxIdentityProvider")]
    [InlineData("Microsoft.XboxGamingOverlay")]
    [InlineData("Microsoft.GetHelp")]
    [InlineData("Microsoft.DesktopAppInstaller")]
    [InlineData("Microsoft.WindowsCalculator")]
    [InlineData("Microsoft.Windows.Photos")]
    public void AppsWindowsNeeds_AreNeverRemoved(string essentialPackage) =>
        Assert.DoesNotContain(Items, item => DebloatService.MatchesAny(essentialPackage, item.PackageNames));

    [Theory]
    [InlineData(@"\WindowsUpdate")]
    [InlineData(@"\Windows Defender")]
    [InlineData(@"\Services\")]
    public void NoSetting_TouchesUpdatesProtectionOrServices(string forbiddenPath) =>
        Assert.DoesNotContain(Items.SelectMany(item => item.Settings),
            setting => setting.KeyPath.Contains(forbiddenPath, StringComparison.OrdinalIgnoreCase));
}
