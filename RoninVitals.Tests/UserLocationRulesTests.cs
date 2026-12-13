using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>Folders for the signed-in person must come from their profile, never from the administrator Vitals runs as.</summary>
public class UserLocationRulesTests
{
    private const string Profile = @"C:\Users\sam";
    private const string Default = @"C:\Users\sam\Default";

    [Theory]
    [InlineData(@"%USERPROFILE%\Downloads", @"C:\Users\sam\Downloads")]
    [InlineData(@"%LOCALAPPDATA%\Temp", @"C:\Users\sam\AppData\Local\Temp")]
    [InlineData(@"%APPDATA%\Microsoft\Startup", @"C:\Users\sam\AppData\Roaming\Microsoft\Startup")]
    [InlineData(@"D:\Redirected\Documents", @"D:\Redirected\Documents")]
    public void StoredPathsAreFilledInFromTheirProfile(string stored, string expected) =>
        Assert.Equal(expected, UserLocationRules.Expand(stored, Profile, Default));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"%NOSUCHVARIABLE%\x")]
    [InlineData(@"relative\folder")]
    public void AMissingOrUnusablePathFallsBackToTheDefault(string? stored) =>
        Assert.Equal(Default, UserLocationRules.Expand(stored, Profile, Default));

    [Fact]
    public void TheDefaultTempAndStartupSitInsideTheirProfile()
    {
        Assert.Equal(@"C:\Users\sam\AppData\Local\Temp", UserLocationRules.DefaultTemp(Profile));
        Assert.Equal(@"C:\Users\sam\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup", UserLocationRules.DefaultStartup(Profile));
    }

    [Fact]
    public void WhenTheSignedInPersonIsTheRunningAccountTheirOwnFoldersAreUsed()
    {
        using var user = UserLocations.Resolve();

        // In the test run the signed-in desktop user and the running account are the same person.
        Assert.NotNull(user);
        Assert.True(user.IsRunningAccount);
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), user.ProfileFolder);
    }

    [Fact]
    public void AnUnresolvableProfileIsReportedAsNotChecked()
    {
        var result = UserLocations.Unavailable("Get-ChildItem");

        Assert.Equal(RoninVitals.Models.CheckStatus.NotChecked, result.Status);
        Assert.Contains("couldn't find the signed-in person's profile", result.ResultText);
    }

    [Fact]
    public void ReadingAnAccountThroughItsSidFindsTheSameFoldersWindowsGivesThatAccount()
    {
        // The other-account path, pointed at the account running the tests: it must agree with what Windows reports for it.
        using var viaSid = UserLocations.ForOtherAccount(Environment.UserName, Environment.UserDomainName);
        using var direct = UserLocations.Resolve();

        Assert.NotNull(viaSid);
        Assert.NotNull(direct);
        Assert.False(viaSid.IsRunningAccount);
        Assert.NotNull(viaSid.Sid);
        Assert.Equal(direct.ProfileFolder, viaSid.ProfileFolder, ignoreCase: true);
        Assert.Equal(direct.Downloads, viaSid.Downloads, ignoreCase: true);
        Assert.Equal(direct.Desktop, viaSid.Desktop, ignoreCase: true);
        Assert.Equal(direct.StartupFolder, viaSid.StartupFolder, ignoreCase: true);
        Assert.Equal(direct.Temp.TrimEnd('\\'), viaSid.Temp.TrimEnd('\\'), ignoreCase: true);
    }

    [Fact]
    public void ReadingAnAccountThroughItsSidReadsTheSameSettingsAsItsOwnHive()
    {
        using var viaSid = UserLocations.ForOtherAccount(Environment.UserName, Environment.UserDomainName);

        Assert.NotNull(viaSid);
        using var explorer = viaSid.Hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer");
        Assert.NotNull(explorer);
    }

    [Fact]
    public void AnAccountThatDoesNotExistGivesNoLocations() =>
        Assert.Null(UserLocations.ForOtherAccount("no-such-person-4f9a", Environment.UserDomainName));
}
