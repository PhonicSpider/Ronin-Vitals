using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class SmartSilentDriveTests
{
    private static SmartDrive Answering(string name) => new(name, false, []);
    private static SmartDrive Silent(string name) => new(name, null, []);

    [Fact]
    public void ADriveThatGaveNoAnswerIsNamedAndNotCountedAsHealthy()
    {
        var result = SmartRules.Judge([Answering("Alpha"), Answering("Beta"), Silent("Gamma")]);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Equal("2 drives report no failure warning and no bad sectors. No answer from Gamma, so it wasn't judged.", result.ResultText);
    }

    [Fact]
    public void SeveralSilentDrivesAreAllNamed() =>
        Assert.EndsWith("No answer from Beta, Gamma, so they weren't judged.", SmartRules.Judge([Answering("Alpha"), Silent("Beta"), Silent("Gamma")]).ResultText);

    [Fact]
    public void WhenNoDriveAnswersNothingIsPassed() => Assert.Equal(CheckStatus.NotChecked, SmartRules.Judge([Silent("Gamma")]).Status);

    [Fact]
    public void ASilentDriveIsAlsoNamedBesideAProblem() =>
        Assert.Contains("No answer from Gamma", SmartRules.Judge([new SmartDrive("Alpha", true, []), Silent("Gamma")]).ResultText);

    [Fact]
    public void DrivesWindowsKnowsOfButGotNoAnswerFromAreAdded()
    {
        var drives = SmartRules.WithSilentDrives([Answering("Alpha")], ["Alpha", "Gamma"]);

        Assert.Equal(["Alpha", "Gamma"], drives.Select(drive => drive.Name));
        Assert.Null(drives[1].FailurePredicted);
    }
}
