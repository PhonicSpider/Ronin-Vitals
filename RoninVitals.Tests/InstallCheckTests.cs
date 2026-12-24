using System.IO;
using System.Security.Cryptography;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>The launcher's check: what is in the app folder has to be exactly what the release was made with.</summary>
public sealed class InstallCheckTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "RoninVitalsInstall-" + Guid.NewGuid().ToString("N"));
    private string App => Path.Combine(_root, "app");

    public InstallCheckTests()
    {
        Directory.CreateDirectory(Path.Combine(App, "runtimes"));
        File.WriteAllText(Path.Combine(App, "RoninVitals.dll"), "program");
        File.WriteAllText(Path.Combine(App, "runtimes", "native.dll"), "native");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static InstallFile Entry(string path, string text) =>
        new(path, text.Length, Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))).ToLowerInvariant());

    private static InstallManifest Manifest() => new("1.2.3", [Entry("RoninVitals.dll", "program"), Entry("runtimes/native.dll", "native")]);

    private IReadOnlyList<InstallProblem> Check()
    {
        using var result = InstallCheck.Run(App, Manifest());
        return result.Problems;
    }

    [Fact]
    public void AnUntouchedInstallPasses() => Assert.Empty(Check());

    [Fact]
    public void AChangedFileOfTheSameSizeIsFound()
    {
        File.WriteAllText(Path.Combine(App, "RoninVitals.dll"), "PROGRAM");

        Assert.Equal(new InstallProblem("RoninVitals.dll", InstallFault.Changed), Assert.Single(Check()));
    }

    [Fact]
    public void AMissingFileIsFound()
    {
        File.Delete(Path.Combine(App, "runtimes", "native.dll"));

        Assert.Equal(InstallFault.Missing, Assert.Single(Check()).Fault);
    }

    [Fact]
    public void OnlyShippedFilesAreChecked_SoAnExtraFileDoesNotStopTheApp()
    {
        File.WriteAllText(Path.Combine(App, "RoninVitals.Other.dll"), "unsigned add-on");

        Assert.Empty(Check());
    }

    [Fact]
    public void CheckedFilesCannotBeSwappedWhileTheResultIsHeld()
    {
        using var result = InstallCheck.Run(App, Manifest());

        Assert.ThrowsAny<IOException>(() => File.WriteAllText(Path.Combine(App, "RoninVitals.dll"), "swapped"));
    }

    [Theory]
    [InlineData(@"..\outside.dll")]
    [InlineData(@"C:\Windows\notepad.exe")]
    [InlineData("")]
    public void AListThatPointsOutsideTheFolderIsRefused(string path)
    {
        var json = $$"""{"Version":"1.0.0","Files":[{"Path":{{System.Text.Json.JsonSerializer.Serialize(path)}},"Size":1,"Sha256":"{{new string('a', 64)}}"}]}""";

        Assert.Null(InstallManifest.Parse(json));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"Version":"1.0.0","Files":[]}""")]
    [InlineData("""{"Files":[{"Path":"a","Size":1,"Sha256":"short"}]}""")]
    public void AnUnusableListIsRefused(string json) => Assert.Null(InstallManifest.Parse(json));

    [Fact]
    public void TheDataFolderOfAPortableCopyIsBesideTheLauncher_NotInTheCheckedFolder()
    {
        File.WriteAllText(Path.Combine(_root, "RoninVitals.exe"), "launcher");
        Assert.Null(PortableCopy.DataFolder(AppLayout.Root(App)));

        File.WriteAllText(Path.Combine(_root, "portable.txt"), "");

        Assert.Equal(_root, AppLayout.Root(App));
        Assert.Equal(Path.Combine(_root, "Data"), PortableCopy.DataFolder(AppLayout.Root(App)));
    }

    [Fact]
    public void AFolderThatMerelyHappensToBeCalledApp_IsItsOwnRoot() => Assert.Equal(App, AppLayout.Root(App));
}
