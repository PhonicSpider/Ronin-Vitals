using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class NativeLibrarySearchTests
{
    private const string System32 = @"C:\Windows\System32";

    private static bool Exists(string path) => path is @"C:\Windows\System32\wintrust.dll" or @"C:\Windows\System32\pdh.dll";

    [Theory]
    [InlineData("wintrust.dll")]
    [InlineData("wintrust")]
    [InlineData("WINTRUST.DLL")]
    public void ALibraryThatIsInTheSystemFolderIsLoadedFromThere(string name) =>
        Assert.Equal(@"C:\Windows\System32\" + (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name : name + ".dll"), SystemLibraryResolver.PathInSystemFolder(name, System32, _ => true));

    [Fact]
    public void ALibraryTheAppCarriesItselfIsLeftToDotNet() =>
        Assert.Null(SystemLibraryResolver.PathInSystemFolder("WebView2Loader.dll", System32, Exists));

    [Theory]
    [InlineData(@"C:\Somewhere\wintrust.dll")]
    [InlineData(@"..\wintrust.dll")]
    [InlineData("")]
    [InlineData("   ")]
    public void ANameWithAFolderInItOrNoNameIsLeftToDotNet(string name) =>
        Assert.Null(SystemLibraryResolver.PathInSystemFolder(name, System32, _ => true));

    [Fact]
    public void ThePathIsCheckedAgainstTheRealFilesPresent() =>
        Assert.Equal(@"C:\Windows\System32\pdh.dll", SystemLibraryResolver.PathInSystemFolder("pdh", System32, Exists));

    [Fact]
    public void TheResolverIsActiveForTheAppsOwnLibraryImports()
    {
        // The resolver is installed when the app's assembly loads, so a second registration for it must be refused.
        Assert.Throws<InvalidOperationException>(() =>
            System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(typeof(AuthenticodeVerifier).Assembly, (_, _, _) => IntPtr.Zero));
    }
}
