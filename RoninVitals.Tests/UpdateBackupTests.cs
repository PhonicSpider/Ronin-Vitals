using System.IO;
using System.Net.Http;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>The old program an update moves aside is only put back if it is still the file that was moved.</summary>
public sealed class UpdateBackupTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ronin-backup-").FullName;

    private string Current => Path.Combine(_folder, "RoninVitals.exe");
    private string Backup => Current + ".old";

    // Refuses the new file, after doing something to the saved copy as another program might between the two.
    private AppUpdateService RefusingAfter(Action meddle)
    {
        var reads = 0;
        return new AppUpdateService(new HttpClient(), new Version(0, 3, 0), "win-x64", _ =>
        {
            if (++reads == 1) return new FileSignature(true, "signed-by-acme");
            meddle();
            return FileSignature.Untrusted;
        });
    }

    private UpdateException Replace(Action meddle)
    {
        File.WriteAllText(Current, "old program");
        var replacement = Path.Combine(_folder, "new.exe");
        File.WriteAllText(replacement, "new program");
        return Assert.Throws<UpdateException>(() => RefusingAfter(meddle).ReplaceAndVerifyExecutable(Current, replacement));
    }

    [Fact]
    public void ASavedCopyThatWasChangedIsNotPutBackAndTheRefusedFileIsRemoved()
    {
        var failure = Replace(() => File.WriteAllText(Backup, "planted program"));

        Assert.Contains("changed by another program", failure.Message);
        Assert.False(File.Exists(Current));
    }

    [Fact]
    public void ASavedCopyThatHasGoneIsReportedAsGone()
    {
        var failure = Replace(() => File.Delete(Backup));

        Assert.Contains("is gone", failure.Message);
        Assert.False(File.Exists(Current));
    }

    [Fact]
    public void AnUntouchedSavedCopyIsPutBack()
    {
        var failure = Replace(() => { });

        Assert.Contains("same publisher", failure.Message);
        Assert.Equal("old program", File.ReadAllText(Current));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
