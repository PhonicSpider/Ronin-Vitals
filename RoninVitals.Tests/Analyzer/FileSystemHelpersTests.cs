using System.IO;
using RoninVitals.Analyzer;

namespace RoninVitals.Tests;

public class FileSystemHelpersTests
{
    [Theory]
    [InlineData("Readme.txt", "readme", true)]
    [InlineData("Readme.txt", "ME.T", true)]
    [InlineData("Readme.txt", "xyz", false)]
    [InlineData("photo.JPG", "*.jpg", true)]
    [InlineData("photo.png", "*.jpg", false)]
    [InlineData("save01.sav", "save0?.sav", true)]
    [InlineData("save12.sav", "save0?.sav", false)]
    public void AQueryMatchesNamesBySubstringOrWildcardIgnoringCase(string name, string query, bool expected) =>
        Assert.Equal(expected, FileSystemHelpers.MatchesQuery(name, query));

    [Fact]
    public void AFolderBelowAJunctionPassesThroughALinkAndAPlainFolderDoesNot()
    {
        var real = Directory.CreateTempSubdirectory("analyzer-link-real");
        var below = Directory.CreateDirectory(Path.Combine(real.FullName, "sub"));
        var link = Path.Combine(Path.GetTempPath(), "analyzer-link-" + Guid.NewGuid().ToString("N"));
        try
        {
            TestJunction.Create(link, real.FullName);

            Assert.True(FileSystemHelpers.PassesThroughLink(link));
            Assert.True(FileSystemHelpers.PassesThroughLink(Path.Combine(link, "sub")));
            Assert.False(FileSystemHelpers.PassesThroughLink(below.FullName));
            Assert.False(FileSystemHelpers.PassesThroughLink(Path.GetPathRoot(real.FullName)!));
        }
        finally
        {
            TestJunction.Remove(link);
            real.Delete(recursive: true);
        }
    }

    [Fact]
    public void AnEmptyNameNeverMatches() => Assert.False(FileSystemHelpers.MatchesQuery("", "anything"));

    [Fact]
    public void ALegacyLimitPathIsFlaggedAtTwoHundredSixtyCharacters()
    {
        Assert.True(FileSystemHelpers.ExceedsLegacyMaxPath(new string('x', 260)));
        Assert.False(FileSystemHelpers.ExceedsLegacyMaxPath(new string('x', 259)));
        Assert.False(FileSystemHelpers.ExceedsLegacyMaxPath(""));
    }

    [Theory]
    [InlineData(@"C:\a\b", @"\\?\C:\a\b")]
    [InlineData(@"\\?\C:\a", @"\\?\C:\a")]
    [InlineData(@"\\server\share\f", @"\\server\share\f")]
    [InlineData(@"sub\file.txt", @"sub\file.txt")]
    public void OnlyARootedLocalPathGetsTheExtendedPrefix(string path, string expected) =>
        Assert.Equal(expected, FileSystemHelpers.ToExtendedPath(path));

    [Fact]
    public void AnOrdinaryFolderIsNotAReparsePoint()
    {
        var folder = Directory.CreateTempSubdirectory("analyzer-reparse");
        try
        {
            Assert.False(FileSystemHelpers.IsReparsePoint(folder));
        }
        finally
        {
            folder.Delete();
        }
    }

    [Fact]
    public void AnEntryWhoseAttributesCannotBeReadCountsAsAReparsePointSoItIsSkipped() =>
        Assert.True(FileSystemHelpers.IsReparsePoint(new DirectoryInfo(Path.Combine(Path.GetTempPath(), "analyzer-missing-" + Guid.NewGuid()))));
}
