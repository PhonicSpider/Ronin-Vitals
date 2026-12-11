using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class RuntimeRulesTests
{
    private static RuntimeLibrary Cpp(string name, string version = "14.44.35211.00") => new(RuntimeRules.VisualCppFamily, name, version);

    private static readonly RuntimeLibrary Framework = new(RuntimeRules.DotNetFrameworkFamily, ".NET Framework 4.x", "4.8.1");

    [Theory]
    [InlineData(533509, "4.8.1")]
    [InlineData(533320, "4.8.1")]
    [InlineData(528040, "4.8")]
    [InlineData(461808, "4.7.2")]
    [InlineData(394802, "4.6.2")]
    [InlineData(378389, "4.5")]
    [InlineData(378388, null)]
    [InlineData(0, null)]
    public void NameDotNetFramework_PicksTheHighestVersionTheReleaseReaches(int release, string? expected) =>
        Assert.Equal(expected, RuntimeRules.NameDotNetFramework(release));

    [Theory]
    [InlineData("Microsoft Visual C++ 2013 Redistributable (x64) - 12.0.40664", true)]
    [InlineData("Microsoft Visual C++ 2008 Redistributable - x86 9.0.30729.6161", true)]
    [InlineData("Microsoft Visual C++ 2013 x64 Additional Runtime - 12.0.40664", false)]
    [InlineData("Microsoft Visual C++ 2013 x64 Minimum Runtime - 12.0.40664", false)]
    [InlineData("Microsoft Visual C++ 2022 X64 Debug Runtime - 14.51.36247", false)]
    [InlineData("Microsoft Edge", false)]
    public void IsOlderVisualCppRedistributable_SeparatesTheRedistributableFromItsParts(string name, bool expected) =>
        Assert.Equal(expected, RuntimeRules.IsOlderVisualCppRedistributable(name));

    [Fact]
    public void CleanVersion_DropsTheLeadingV() =>
        Assert.Equal("14.44.35211.00", RuntimeRules.CleanVersion("v14.44.35211.00"));

    [Fact]
    public void Judge_BothVisualCppRuntimesPresentIsAPassThatNamesTheVersions()
    {
        var result = RuntimeRules.Judge([Cpp(RuntimeRules.VisualCpp64Bit), Cpp(RuntimeRules.VisualCpp32Bit), Framework], is64BitWindows: true);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("14.44.35211.00", result.ResultText);
        Assert.Contains(".NET Framework 4.8.1", result.ResultText);
    }

    [Fact]
    public void Judge_ALackOfTheSixtyFourBitRuntimeIsAWarningThatSaysWhich()
    {
        var result = RuntimeRules.Judge([Cpp(RuntimeRules.VisualCpp32Bit)], is64BitWindows: true);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("(64-bit)", result.ResultText);
        Assert.DoesNotContain("32-bit", result.ResultText);
    }

    [Fact]
    public void Judge_NeitherRuntimeNamesBoth() =>
        Assert.Contains("(64-bit and 32-bit)", RuntimeRules.Judge([], is64BitWindows: true).ResultText);

    [Fact]
    public void Judge_A32BitWindowsOnlyNeedsTheThirtyTwoBitRuntime() =>
        Assert.Equal(CheckStatus.Pass, RuntimeRules.Judge([Cpp(RuntimeRules.VisualCpp32Bit)], is64BitWindows: false).Status);

    [Fact]
    public void BuildTables_ListsVisualCppBeforeDotNet()
    {
        var table = Assert.Single(RuntimeRules.BuildTables([Framework, new RuntimeLibrary(RuntimeRules.DotNetFamily, ".NET Runtime", "9.0.2"), Cpp(RuntimeRules.VisualCpp64Bit)]));

        Assert.Equal(["Visual C++", ".NET Framework", ".NET"], table.Rows.Select(row => row.Cells[0]));
        Assert.False(table.StartsCollapsed);
        Assert.Empty(RuntimeRules.BuildTables([]));
    }

    [Fact]
    public void BuildTables_ALongListStartsFoldedAway()
    {
        var many = Enumerable.Range(1, 13).Select(number => new RuntimeLibrary(RuntimeRules.DotNetFamily, ".NET Runtime", $"9.0.{number}")).ToList();

        Assert.True(Assert.Single(RuntimeRules.BuildTables(many)).StartsCollapsed);
    }
}
