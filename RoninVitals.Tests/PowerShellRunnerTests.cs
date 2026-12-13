using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class PowerShellRunnerTests
{
    [Fact]
    public void TheModuleSearchPathIsSetBeforeTheScriptRuns()
    {
        var command = PowerShellRunner.BuildCommand("Get-Date", @"C:\Program Files\WindowsPowerShell\Modules");

        Assert.True(command.IndexOf("$env:PSModulePath=", StringComparison.Ordinal) < command.IndexOf("Get-Date", StringComparison.Ordinal));
        Assert.Contains(@"$env:PSModulePath='C:\Program Files\WindowsPowerShell\Modules';", command);
        Assert.EndsWith("Get-Date", command);
    }

    [Fact]
    public void AQuoteInTheSearchPathCannotEndTheStringEarly() =>
        Assert.Contains("$env:PSModulePath='C:\\Bob''s modules';", PowerShellRunner.BuildCommand("x", @"C:\Bob's modules"));

    [Fact]
    public void TheMachinesOwnSettingIsUsedWhenThereIsOne() =>
        Assert.Equal(@"D:\Tools\Modules", PowerShellRunner.SystemModulePath(@"D:\Tools\Modules", @"C:\Program Files", @"C:\Windows"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void WithoutAMachineSettingTheTwoStandardSystemFoldersAreUsed(string? machineSetting) =>
        Assert.Equal(
            @"C:\Program Files\WindowsPowerShell\Modules;C:\Windows\System32\WindowsPowerShell\v1.0\Modules",
            PowerShellRunner.SystemModulePath(machineSetting, @"C:\Program Files", @"C:\Windows"));

    [Fact]
    public void TheUsersOwnDocumentsFolderIsNeverPartOfTheSearchPath() =>
        Assert.DoesNotContain("Documents", PowerShellRunner.SystemModulePath(), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void ARealRunStillFindsTheSystemsOwnCommands()
    {
        var result = PowerShellRunner.Run("(Get-NetFirewallProfile | Measure-Object).Count", TimeSpan.FromSeconds(60));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("3", result.Output);
    }
}
