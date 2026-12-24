using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>A copy in the folder layout only runs when its own launcher started it.</summary>
public class StartGuardTests
{
    private const string Launcher = @"C:\Apps\Ronin Vitals\RoninVitals.exe";

    private static StartVerdict Judge(bool folderBuild, string? launcher, params string[] arguments) =>
        StartGuard.Judge(folderBuild, launcher, arguments, id => id == 10 ? Launcher : id == 11 ? @"C:\Other\tool.exe" : null);

    [Fact]
    public void ASingleFileOrDeveloperCopyJustRuns() => Assert.Equal(StartVerdict.Run, Judge(false, null));

    [Fact]
    public void StartedByTheLauncher_Runs() => Assert.Equal(StartVerdict.Run, Judge(true, Launcher, "--launched-by=10"));

    [Fact]
    public void OpenedDirectly_GoesThroughTheLauncher() => Assert.Equal(StartVerdict.StartThroughLauncher, Judge(true, Launcher));

    [Theory]
    [InlineData("--launched-by=11")]
    [InlineData("--launched-by=99")]
    [InlineData("--launched-by=x")]
    public void AFalseClaimIsRefused(string claim) => Assert.Equal(StartVerdict.Refuse, Judge(true, Launcher, claim));

    [Fact]
    public void WithNoLauncher_ItRefuses() => Assert.Equal(StartVerdict.Refuse, Judge(true, null));
}
