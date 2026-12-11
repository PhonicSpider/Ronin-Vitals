using System.Runtime.InteropServices;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class AppUpdateRulesTests
{
    private const string Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string UpperHash = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private const string OtherHash = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string DownloadBase = "https://github.com/PhonicSpider/Ronin-Vitals/releases/download/v0.4.0/";

    private static readonly Version Current = new(0, 3, 0);

    private static ReleaseInfo Release(string tag = "v0.4.0", bool draft = false, bool prerelease = false, string? packageUrl = null, long size = 70_000_000, string? digest = null) =>
        new(tag, "https://github.com/PhonicSpider/Ronin-Vitals/releases/tag/v0.4.0", "Notes", prerelease, draft,
        [
            new ReleaseAsset("RoninVitals-0.4.0-win-x64.zip", packageUrl ?? DownloadBase + "RoninVitals-0.4.0-win-x64.zip", size, digest),
            new ReleaseAsset("RoninVitals-0.4.0-win-x64.zip.sha256", DownloadBase + "RoninVitals-0.4.0-win-x64.zip.sha256", 100, null),
        ]);

    [Theory]
    [InlineData("v0.4.0", "0.4.0")]
    [InlineData("0.4.0", "0.4.0")]
    [InlineData("V1.2", "1.2.0")]
    [InlineData("v1.2.3-beta.1", "1.2.3")]
    [InlineData("v1.2.3.4", "1.2.3")]
    public void ParseVersion_ReadsCommonTagShapes(string tag, string expected) =>
        Assert.Equal(Version.Parse(expected), AppUpdateRules.ParseVersion(tag));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("v1")]
    [InlineData("vX.Y.Z")]
    public void ParseVersion_NonVersionsAreNull(string? tag) =>
        Assert.Null(AppUpdateRules.ParseVersion(tag));

    [Fact]
    public void IsNewer_TreatsShortAndLongFormsOfTheSameVersionAsEqual()
    {
        Assert.False(AppUpdateRules.IsNewer(new Version(0, 3, 0), new Version(0, 3, 0, 0)));
        Assert.False(AppUpdateRules.IsNewer(new Version(0, 3), new Version(0, 3, 0)));
        Assert.True(AppUpdateRules.IsNewer(new Version(0, 3, 1), new Version(0, 3, 0, 0)));
        Assert.False(AppUpdateRules.IsNewer(new Version(0, 2, 9), new Version(0, 3, 0)));
    }

    [Theory]
    [InlineData(Architecture.X64, "win-x64")]
    [InlineData(Architecture.X86, "win-x86")]
    public void PlatformFor_NamesThePackagePublishedForTheRunningArchitecture(Architecture architecture, string expected) =>
        Assert.Equal(expected, AppUpdateRules.PlatformFor(architecture));

    [Theory]
    [InlineData(Architecture.Arm64)]
    [InlineData(Architecture.Arm)]
    public void PlatformFor_ArchitecturesWithoutAPackageGetNone(Architecture architecture) =>
        Assert.Null(AppUpdateRules.PlatformFor(architecture));

    [Theory]
    [InlineData("--skip-update-check", null, true)]
    [InlineData("--SKIP-UPDATE-CHECK", null, true)]
    [InlineData("", "1", true)]
    [InlineData("", "true", true)]
    [InlineData("", " TRUE ", true)]
    [InlineData("", "0", false)]
    [InlineData("", "", false)]
    [InlineData("", null, false)]
    [InlineData("--other", "no", false)]
    public void IsUpdateCheckDisabled_HonorsTheFlagAndTheMachineWideVariable(string argument, string? variable, bool expected) =>
        Assert.Equal(expected, AppUpdateRules.IsUpdateCheckDisabled(argument.Length == 0 ? [] : [argument], variable));

    [Fact]
    public void FindUpdate_ThirtyTwoBitInstallsAreOfferedTheThirtyTwoBitPackage()
    {
        var release = Release() with
        {
            Assets =
            [
                new ReleaseAsset("RoninVitals-0.4.0-win-x64.zip", DownloadBase + "RoninVitals-0.4.0-win-x64.zip", 70_000_000, null),
                new ReleaseAsset("RoninVitals-0.4.0-win-x86.zip", DownloadBase + "RoninVitals-0.4.0-win-x86.zip", 60_000_000, null),
            ],
        };

        var update = AppUpdateRules.FindUpdate(release, Current, Hash + "  RoninVitals-0.4.0-win-x86.zip", "win-x86");

        Assert.Equal(DownloadBase + "RoninVitals-0.4.0-win-x86.zip", update!.PackageUrl);
    }

    [Fact]
    public void FindUpdate_AReleaseWithOnlyAnotherPlatformsPackageIsNotOffered() =>
        Assert.Null(AppUpdateRules.FindUpdate(Release(), Current, Hash, "win-x86"));

    [Fact]
    public void PackageAndChecksumNames_FollowTheReleaseNamingScheme()
    {
        Assert.Equal("RoninVitals-0.4.0-win-x64.zip", AppUpdateRules.PackageName(new Version(0, 4, 0), "win-x64"));
        Assert.Equal("RoninVitals-1.2.0-win-x64.zip.sha256", AppUpdateRules.ChecksumName(new Version(1, 2), "win-x64"));
    }

    [Theory]
    [InlineData(DownloadBase + "RoninVitals-0.4.0-win-x64.zip", true)]
    [InlineData("http://github.com/PhonicSpider/Ronin-Vitals/releases/download/v0.4.0/a.zip", false)]
    [InlineData("https://github.com/Someone/Ronin-Vitals/releases/download/v0.4.0/a.zip", false)]
    [InlineData("https://github.com/PhonicSpider/Ronin-Vitals-evil/releases/download/v0.4.0/a.zip", false)]
    [InlineData("https://example.com/PhonicSpider/Ronin-Vitals/releases/download/v0.4.0/a.zip", false)]
    [InlineData("https://github.com/PhonicSpider/Ronin-Vitals/releases/download/../../../evil/a.zip", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsTrustedDownloadUrl_OnlyAcceptsThisProjectsReleaseFiles(string? url, bool expected) =>
        Assert.Equal(expected, AppUpdateRules.IsTrustedDownloadUrl(url));

    [Theory]
    [InlineData("https://github.com/PhonicSpider/Ronin-Vitals/releases/tag/v0.4.0", true)]
    [InlineData("https://github.com/PhonicSpider/Ronin-Vitals/issues/1", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("file:///C:/Windows/System32/cmd.exe", false)]
    public void IsTrustedPageUrl_OnlyAcceptsThisProjectsReleasePages(string url, bool expected) =>
        Assert.Equal(expected, AppUpdateRules.IsTrustedPageUrl(url));

    [Theory]
    [InlineData(Hash + "  RoninVitals-0.4.0-win-x64.zip")]
    [InlineData(Hash + " *RoninVitals-0.4.0-win-x64.zip")]
    [InlineData("SHA256 (RoninVitals-0.4.0-win-x64.zip) = " + Hash)]
    [InlineData(Hash)]
    [InlineData("\r\n" + UpperHash + "  RoninVitals-0.4.0-win-x64.zip\r\n")]
    public void ParseSha256_ReadsTheCommonChecksumLayouts(string text) =>
        Assert.Equal(Hash, AppUpdateRules.ParseSha256(text, "RoninVitals-0.4.0-win-x64.zip"));

    [Fact]
    public void ParseSha256_UsesTheLineForThisPackageNotAnotherFile()
    {
        var text = $"{OtherHash}  RoninVitals-0.3.0-win-x64.zip\n{Hash}  RoninVitals-0.4.0-win-x64.zip\n";

        Assert.Equal(Hash, AppUpdateRules.ParseSha256(text, "RoninVitals-0.4.0-win-x64.zip"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a checksum")]
    [InlineData("abc123  RoninVitals-0.4.0-win-x64.zip")]
    public void ParseSha256_WithoutAFullHashIsNull(string? text) =>
        Assert.Null(AppUpdateRules.ParseSha256(text, "RoninVitals-0.4.0-win-x64.zip"));

    [Fact]
    public void FindUpdate_ANewerPublishedReleaseWithAPackageAndChecksumIsOffered()
    {
        var update = AppUpdateRules.FindUpdate(Release(), Current, Hash + "  RoninVitals-0.4.0-win-x64.zip", "win-x64");

        Assert.NotNull(update);
        Assert.Equal(new Version(0, 4, 0), update.Version);
        Assert.Equal(Hash, update.Sha256);
        Assert.Equal(DownloadBase + "RoninVitals-0.4.0-win-x64.zip", update.PackageUrl);
    }

    [Theory]
    [InlineData("v0.3.0")]
    [InlineData("v0.2.0")]
    public void FindUpdate_TheSameOrAnOlderVersionIsNotOffered(string tag) =>
        Assert.Null(AppUpdateRules.FindUpdate(Release(tag), Current, Hash, "win-x64"));

    [Fact]
    public void FindUpdate_DraftsAndPrereleasesAreNotOffered()
    {
        Assert.Null(AppUpdateRules.FindUpdate(Release(draft: true), Current, Hash, "win-x64"));
        Assert.Null(AppUpdateRules.FindUpdate(Release(prerelease: true), Current, Hash, "win-x64"));
    }

    [Fact]
    public void FindUpdate_WithoutAChecksumNothingIsOffered() =>
        Assert.Null(AppUpdateRules.FindUpdate(Release(), Current, null, "win-x64"));

    [Fact]
    public void FindUpdate_AReleaseMissingItsPackageIsNotOffered()
    {
        var withoutPackage = Release() with { Assets = [] };

        Assert.Null(AppUpdateRules.FindUpdate(withoutPackage, Current, Hash, "win-x64"));
    }

    [Fact]
    public void FindUpdate_APackageFromAnotherAddressIsNotOffered() =>
        Assert.Null(AppUpdateRules.FindUpdate(Release(packageUrl: "https://example.com/RoninVitals-0.4.0-win-x64.zip"), Current, Hash, "win-x64"));

    [Theory]
    [InlineData(0)]
    [InlineData(AppUpdateRules.MaxPackageBytes + 1)]
    public void FindUpdate_AnImplausiblePackageSizeIsNotOffered(long size) =>
        Assert.Null(AppUpdateRules.FindUpdate(Release(size: size), Current, Hash, "win-x64"));

    [Fact]
    public void FindUpdate_GitHubsOwnDigestMustAgreeWithTheChecksumFile()
    {
        Assert.NotNull(AppUpdateRules.FindUpdate(Release(digest: "sha256:" + Hash), Current, Hash, "win-x64"));
        Assert.Null(AppUpdateRules.FindUpdate(Release(digest: "sha256:" + OtherHash), Current, Hash, "win-x64"));
    }

    [Fact]
    public void FindUpdate_AnUntrustedReleasePageFallsBackToTheProjectsLatestPage()
    {
        var release = Release() with { PageUrl = "https://example.com/phish" };

        Assert.Equal("https://github.com/PhonicSpider/Ronin-Vitals/releases/latest", AppUpdateRules.FindUpdate(release, Current, Hash, "win-x64")!.PageUrl);
    }

    [Fact]
    public void SummarizeNotes_DropsMarkdownMarksAndCutsLongText()
    {
        var notes = "## What's new\r\n* **Faster** start-up\r\n\r\n" + new string('x', 500);

        var summary = AppUpdateRules.SummarizeNotes(notes, maxLength: 60);

        Assert.StartsWith("What's new", summary);
        Assert.DoesNotContain("*", summary);
        Assert.DoesNotContain("#", summary);
        Assert.EndsWith("...", summary);
        Assert.True(summary.Length <= 63);
    }

    [Theory]
    [InlineData(73_400_320, "70 MB")]
    [InlineData(2048, "2 KB")]
    [InlineData(10, "1 KB")]
    public void DescribeSize_UsesTheNaturalUnit(long bytes, string expected) =>
        Assert.Equal(expected, AppUpdateRules.DescribeSize(bytes));
}
