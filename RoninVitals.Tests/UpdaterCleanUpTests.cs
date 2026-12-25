using System.IO;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class UpdaterCleanUpTests
{
    [Fact]
    public void TheUpdaterCopyLeftInTheTempFolderIsRemoved()
    {
        var left = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), FinishMachine.UpdaterFolderPrefix + Guid.NewGuid().ToString("N"))).FullName;
        File.WriteAllText(Path.Combine(left, "RoninVitals-updater.exe"), "old");

        AppUpdateService.CleanUpPreviousVersion(Path.Combine(Path.GetTempPath(), "no-such-program.exe"));

        Assert.False(Directory.Exists(left));
    }
}
