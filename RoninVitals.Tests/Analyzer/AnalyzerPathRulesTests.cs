using System.IO;
using RoninVitals.Analyzer;

namespace RoninVitals.Tests;

public sealed class AnalyzerPathRulesTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("analyzer-path");

    public void Dispose() => _folder.Delete(recursive: true);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NothingTypedAsksTheUserToPickOrType(string? typed)
    {
        var result = AnalyzerPathRules.Resolve(typed);

        Assert.Null(result.Target);
        Assert.Contains("Pick a drive", result.Problem);
    }

    [Theory]
    [InlineData("C:")]
    [InlineData("c:")]
    [InlineData(@"C:\")]
    public void ABareDriveLetterIsTheWholeDriveNotTheCurrentFolderOnIt(string typed)
    {
        var result = AnalyzerPathRules.Resolve(typed);

        Assert.Null(result.Problem);
        Assert.Equal(AnalyzerTargetKind.Drive, result.Target!.Kind);
        Assert.Equal(@"C:\", result.Target.FullPath, ignoreCase: true);
        Assert.Equal(@"C:\", result.Target.DriveRoot, ignoreCase: true);
    }

    [Fact]
    public void APathPastedFromCopyAsPathWithQuotesAndSpacesScansLikeTheBarePath()
    {
        var bare = AnalyzerPathRules.Resolve(_folder.FullName);

        var quoted = AnalyzerPathRules.Resolve($"  \"{_folder.FullName}\"  ");

        Assert.Null(quoted.Problem);
        Assert.Equal(bare.Target, quoted.Target);
    }

    [Fact]
    public void AnExistingFolderIsAFolderOnItsDrive()
    {
        var result = AnalyzerPathRules.Resolve(_folder.FullName);

        Assert.Equal(AnalyzerTargetKind.Folder, result.Target!.Kind);
        Assert.Equal(Path.TrimEndingDirectorySeparator(_folder.FullName), result.Target.FullPath);
        Assert.Equal(Path.GetPathRoot(_folder.FullName), result.Target.DriveRoot);
    }

    [Fact]
    public void AnExistingFileIsAFileNotAScan()
    {
        var file = Path.Combine(_folder.FullName, "note.txt");
        System.IO.File.WriteAllText(file, "hi");

        var result = AnalyzerPathRules.Resolve(file);

        Assert.Equal(AnalyzerTargetKind.File, result.Target!.Kind);
        Assert.Equal(file, result.Target.FullPath);
    }

    [Fact]
    public void APathThatDoesNotExistNamesThePathInTheProblem()
    {
        var missing = Path.Combine(_folder.FullName, "nope");

        var result = AnalyzerPathRules.Resolve(missing);

        Assert.Null(result.Target);
        Assert.Contains(missing, result.Problem);
    }

    [Theory]
    [InlineData(@"\\.\C:")]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData(@"\\?\GLOBALROOT\Device\HarddiskVolume1")]
    [InlineData(@"\\?\C:\Windows")]
    public void DevicePathsAreRefused(string typed)
    {
        var result = AnalyzerPathRules.Resolve(typed);

        Assert.Null(result.Target);
        Assert.Contains("normal folder path", result.Problem);
    }

    [Theory]
    [InlineData("%TEMP%")]
    [InlineData("Documents")]
    [InlineData(@"..\Users")]
    public void OnlyAFullPathIsAcceptedSoNothingIsExpandedOrGuessed(string typed)
    {
        var result = AnalyzerPathRules.Resolve(typed);

        Assert.Null(result.Target);
        Assert.Contains("full path", result.Problem);
    }

    [Theory]
    [InlineData("C:\\bad|name")]
    [InlineData("C:\\bad<name>")]
    public void CharactersWindowsDoesNotAllowGiveAPlainProblemInsteadOfAnError(string typed)
    {
        var result = AnalyzerPathRules.Resolve(typed);

        Assert.Null(result.Target);
        Assert.NotNull(result.Problem);
    }

    [Fact]
    public async Task ANetworkShareThatIsNotThereGivesAProblemAndDoesNotHang()
    {
        var result = await Task.Run(() => AnalyzerPathRules.Resolve($@"\\localhost\analyzer-no-such-share-{Guid.NewGuid():N}"))
            .WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Null(result.Target);
        Assert.Contains("can't find", result.Problem);
    }
}
