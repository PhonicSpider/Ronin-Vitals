using RoninVitals.Modules;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class ModuleTrustTests
{
    private const string ModulePath = @"C:\App\RoninVitals.Pro.dll";

    private static FileSignature SignedBy(string? publisher) => publisher is null ? FileSignature.Untrusted : new FileSignature(true, publisher);

    private static bool Trusted(string? programPublisher, string? modulePublisher, bool allowUnsigned = false) =>
        ModuleTrust.IsTrusted(ModulePath, allowUnsigned, () => SignedBy(programPublisher), _ => SignedBy(modulePublisher));

    [Fact]
    public void AReleaseAcceptsAFileFromTheSamePublisher() => Assert.True(Trusted("CN=Acme", "CN=Acme"));

    [Theory]
    [InlineData("CN=Acme", "CN=Someone Else")]
    [InlineData("CN=Acme", null)]
    [InlineData(null, "CN=Acme")]
    [InlineData(null, null)]
    public void AReleaseRefusesAnythingElse(string? programPublisher, string? modulePublisher) =>
        Assert.False(Trusted(programPublisher, modulePublisher));

    [Fact]
    public void ADeveloperBuildLoadsWhatItIsGivenWithoutReadingAnySignature() =>
        Assert.True(ModuleTrust.IsTrusted(
            ModulePath,
            allowUnsigned: true,
            () => throw new InvalidOperationException("the program's signature isn't needed"),
            _ => throw new InvalidOperationException("the file's signature isn't needed")));

    [Fact]
    public void ThisTestBuildMatchesTheRuleForItsConfiguration()
    {
#if DEBUG
        Assert.True(ReleaseBuild.AllowsUnsignedAddOns);
#else
        Assert.False(ReleaseBuild.AllowsUnsignedAddOns);
#endif
    }
}
