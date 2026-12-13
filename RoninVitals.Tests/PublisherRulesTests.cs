using System.IO;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class PublisherRulesTests
{
    private static FileSignature SignedBy(string publisher) => new(true, publisher);

    [Fact]
    public void TheSamePublisherMatches() =>
        Assert.True(PublisherRules.IsSamePublisher(SignedBy("CN=Acme, O=Acme"), SignedBy("CN=Acme, O=Acme")));

    [Fact]
    public void TheNameIsComparedWithoutRegardToCase() =>
        Assert.True(PublisherRules.IsSamePublisher(SignedBy("CN=Acme, O=Acme"), SignedBy("cn=ACME, o=acme")));

    [Fact]
    public void ADifferentPublisherDoesNotMatch() =>
        Assert.False(PublisherRules.IsSamePublisher(SignedBy("CN=Acme"), SignedBy("CN=Someone Else")));

    [Fact]
    public void ACandidateWindowsDoesNotTrustDoesNotMatchEvenWithTheRightName() =>
        Assert.False(PublisherRules.IsSamePublisher(SignedBy("CN=Acme"), new FileSignature(false, "CN=Acme")));

    [Fact]
    public void AKnownFileWindowsDoesNotTrustCanVouchForNothing() =>
        Assert.False(PublisherRules.IsSamePublisher(FileSignature.Untrusted, SignedBy("CN=Acme")));

    [Fact]
    public void TwoUnsignedFilesAreNotTheSamePublisher() =>
        Assert.False(PublisherRules.IsSamePublisher(FileSignature.Untrusted, FileSignature.Untrusted));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void ASignatureWithNoPublisherNameNeverMatches(string? name) =>
        Assert.False(PublisherRules.IsSamePublisher(new FileSignature(true, name), new FileSignature(true, name)));

    [Fact]
    public void ReadingAFileThatIsNotSignedOrIsMissingGivesUntrustedWithoutThrowing()
    {
        var path = Path.Combine(Path.GetTempPath(), "RoninVitalsTests-" + Guid.NewGuid().ToString("N") + ".exe");
        File.WriteAllText(path, "not a program");
        try
        {
            Assert.False(FileSignatures.Read(path).IsValid);
            Assert.False(FileSignatures.Read(path + ".missing").IsValid);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ReadingAFileMicrosoftSignedReportsItsPublisher()
    {
        // The .NET runtime's core library carries its own signature (many Windows files are only signed through a catalog).
        var signature = FileSignatures.Read(typeof(object).Assembly.Location);

        Assert.True(signature.IsValid);
        Assert.Contains("Microsoft", signature.Publisher, StringComparison.OrdinalIgnoreCase);
    }
}
