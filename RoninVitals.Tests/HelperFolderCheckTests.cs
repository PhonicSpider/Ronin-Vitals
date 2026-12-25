using RoninVitals.Models;
using RoninVitals.Services.Admin;
using Xunit;

namespace RoninVitals.Tests;

public class HelperFolderCheckTests
{
    private const string Root = @"C:\Vitals";

    [Fact]
    public void ACopyWithoutALauncherHasNothingToCheck() =>
        Assert.Null(InstalledFiles.Problem(null, _ => false, _ => throw new InvalidOperationException()));

    [Fact]
    public void FilesTheLauncherAcceptsAreNoProblem() => Assert.Null(InstalledFiles.Problem(Root, _ => true, _ => 0));

    [Fact]
    public void ALauncherFromSomeoneElseIsNotRun() =>
        Assert.Contains("publisher", InstalledFiles.Problem(Root, _ => false, _ => throw new InvalidOperationException()));

    [Fact]
    public void ChangedFilesSayToOpenItAgainToRepair() => Assert.Contains("repair", InstalledFiles.Problem(Root, _ => true, _ => 2));

    [Fact]
    public void ACheckThatDoesNotFinishSaysSo() => Assert.Contains("in time", InstalledFiles.Problem(Root, _ => true, _ => null));

    [Fact]
    public void AHelperWithBadFilesRefusesEveryJobAndSaysWhyAfterCheckingOnce()
    {
        var checks = 0;
        var ran = false;
        var jobs = AdminJobs.Checked(new Dictionary<string, AdminJobs.Job> { ["look"] = new(_ => { ran = true; return new AdminReply(); }) })
            .Behind(() => { checks++; return "Changed files."; });

        var first = jobs.Run(new AdminRequest("look"), _ => { }, default);
        var second = jobs.Run(new AdminRequest("look"), _ => { }, default);

        Assert.Equal("Changed files.", first.Reply.Error);
        Assert.Equal("Changed files.", second.Reply.Error);
        Assert.False(ran);
        Assert.Equal(1, checks);
    }

    [Fact]
    public void TheReasonTheHelperGaveIsShownWithTheResult()
    {
        var unavailable = new CheckResult(CheckStatus.NotChecked, "Needs administrator rights.", "tool");

        var shown = AdminAccess.WithoutResult(unavailable, new AdminReply(Error: "Changed files."));
        var declined = AdminAccess.WithoutResult(unavailable, new AdminReply(Error: AdminReply.Declined));

        Assert.Equal("Needs administrator rights. Changed files.", shown.ResultText);
        Assert.Equal(unavailable.ResultText, declined.ResultText);
        Assert.Equal("The administrator prompt was declined.", declined.TechDetail);
    }
}
