using System.IO;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class ExtractedLibraryRulesTests
{
    private const string ExtractionFolder = @"C:\Users\sam\AppData\Local\Temp\.net\RoninVitals\HB3M5zv0ew9Z";
    private const string ProgramFolder = @"D:\Tools\Vitals";
    private static readonly FileSignature Microsoft = new(true, "CN=.NET, O=Microsoft Corporation, L=Redmond, S=Washington, C=US");
    private static readonly FileSignature Ours = new(true, "CN=Sam Example, O=Sam Example, C=US");
    private static readonly FileSignature Stranger = new(true, "CN=Other Co, O=Other Co, C=US");

    private static ExtractedFile File(string name, FileSignature signature, bool held = true) => new(Path.Combine(ExtractionFolder, name), held, signature);

    [Fact]
    public void FoldersToCheck_KeepsTheUnpackedFolderAndDropsTheProgramsOwnFolder()
    {
        var property = $@"{ExtractionFolder}\;{ProgramFolder}\;{ExtractionFolder}";

        var folders = ExtractedLibraryRules.FoldersToCheck(property, ProgramFolder);

        Assert.Equal([ExtractionFolder], folders);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FoldersToCheck_IsEmptyWhenThereIsNothingToCheck(string? property) =>
        Assert.Empty(ExtractedLibraryRules.FoldersToCheck(property, ProgramFolder));

    [Fact]
    public void FoldersToCheck_IgnoresRelativeEntriesAndFollowsNoMatterWhereTheProgramIs()
    {
        var folders = ExtractedLibraryRules.FoldersToCheck($@"relative\path;{ExtractionFolder}", @"C:\Anywhere\At All\");

        Assert.Equal([ExtractionFolder], folders);
    }

    [Theory]
    [InlineData("CN=.NET, O=Microsoft Corporation, L=Redmond, S=Washington, C=US", true)]
    [InlineData("CN=Microsoft Windows, O=Microsoft Corporation, L=Redmond", true)]
    [InlineData("CN=Microsoft Corporation, O=Evil Ltd, C=US", false)]
    [InlineData("CN=x, O=Microsoft Corporation Fake, C=US", false)]
    [InlineData("", false)]
    public void IsMicrosoft_LooksAtTheOrganizationTheCertificateWasIssuedTo(string publisher, bool expected) =>
        Assert.Equal(expected, ExtractedLibraryRules.IsMicrosoft(publisher));

    [Fact]
    public void Rejected_AcceptsHeldFilesSignedByMicrosoft() =>
        Assert.Empty(ExtractedLibraryRules.Rejected([File("wpfgfx_cor3.dll", Microsoft)], () => FileSignature.Untrusted));

    [Fact]
    public void Rejected_AcceptsAFileFromTheProgramsOwnPublisher() =>
        Assert.Empty(ExtractedLibraryRules.Rejected([File("ours.dll", Ours)], () => Ours));

    [Fact]
    public void Rejected_RefusesUnsignedFilesAndOtherPublishers()
    {
        var rejected = ExtractedLibraryRules.Rejected(
            [File("planted.dll", FileSignature.Untrusted), File("stranger.dll", Stranger), File("wpfgfx_cor3.dll", Microsoft)], () => Ours);

        Assert.Equal(2, rejected.Count);
        Assert.All(rejected, path => Assert.DoesNotContain("wpfgfx", path));
    }

    [Fact]
    public void Rejected_RefusesAFileThatCouldNotBeHeldEvenIfItLooksSigned() =>
        Assert.Single(ExtractedLibraryRules.Rejected([File("wpfgfx_cor3.dll", Microsoft, held: false)], () => Ours));

    [Fact]
    public void Rejected_NeverReadsTheProgramsOwnSignatureWhenMicrosoftFilesAreAllThatIsThere()
    {
        var readTheProgram = false;

        ExtractedLibraryRules.Rejected([File("a.dll", Microsoft), File("b.dll", Microsoft)], () => { readTheProgram = true; return Ours; });

        Assert.False(readTheProgram);
    }

    [Fact]
    public void FailureMessage_NamesTheFilesAndTheFolderToDelete()
    {
        var message = ExtractedLibraryRules.FailureMessage([Path.Combine(ExtractionFolder, "runtimes", "x", "WebView2Loader.dll")], [ExtractionFolder]);

        Assert.Contains("WebView2Loader.dll", message);
        Assert.Contains(ExtractionFolder, message);
    }
}

public sealed class ExtractedLibraryGuardTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vitals-extract-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly List<FileStream> _held = [];

    public ExtractedLibraryGuardTests() => Directory.CreateDirectory(Path.Combine(_folder, "runtimes"));

    public void Dispose()
    {
        foreach (var handle in _held) handle.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void AnUnsignedFileInsideTheUnpackedFolderIsRejected_EvenInASubfolder()
    {
        var planted = Path.Combine(_folder, "runtimes", "planted.dll");
        File.WriteAllBytes(planted, [1, 2, 3]);

        var rejected = ExtractedLibraryGuard.Check([_folder], () => FileSignature.Untrusted, _held);

        Assert.Equal([planted], rejected);
    }

    [Fact]
    public void AFolderWithNothingInItPasses() =>
        Assert.Empty(ExtractedLibraryGuard.Check([_folder], () => FileSignature.Untrusted, _held));

    [Fact]
    public void AFolderThatIsNotThereIsLeftAlone() =>
        Assert.Empty(ExtractedLibraryGuard.Check([_folder + "-missing"], () => FileSignature.Untrusted, _held));

    [Fact]
    public void EveryFileThatCanBeOpenedStaysHeldSoItCannotBeSwappedBeforeItLoads()
    {
        var file = Path.Combine(_folder, "lib.dll");
        File.WriteAllBytes(file, [1, 2, 3]);

        ExtractedLibraryGuard.Check([_folder], () => FileSignature.Untrusted, _held);

        Assert.Single(_held);
        Assert.ThrowsAny<IOException>(() => File.WriteAllBytes(file, [9]));
    }

    private static string SignedMicrosoftLibrary() =>
        Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Private.CoreLib.dll");

    [Fact]
    public void ARealMicrosoftSignedLibraryPasses()
    {
        File.Copy(SignedMicrosoftLibrary(), Path.Combine(_folder, "System.Private.CoreLib.dll"));

        Assert.Empty(ExtractedLibraryGuard.Check([_folder], () => FileSignature.Untrusted, _held));
    }

    [Fact]
    public void ARealMicrosoftLibraryThatWasChangedAfterwardsIsRejected()
    {
        var tampered = Path.Combine(_folder, "System.Private.CoreLib.dll");
        File.Copy(SignedMicrosoftLibrary(), tampered);
        using (var stream = new FileStream(tampered, FileMode.Append)) stream.WriteByte(0);

        Assert.Equal([tampered], ExtractedLibraryGuard.Check([_folder], () => FileSignature.Untrusted, _held));
    }
}
