using Microsoft.Win32;
using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>The real machine behind Debloat, exercised on a scratch registry key of its own (never a real Windows setting).</summary>
public sealed class WindowsDebloatMachineTests : IDisposable
{
    private readonly string _scratchKey = @"Software\RoninVitalsTests\" + Guid.NewGuid().ToString("N")[..8];
    private readonly WindowsDebloatMachine _machine = new();

    public void Dispose() =>
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\RoninVitalsTests", throwOnMissingSubKey: false);

    [Fact]
    public void AValueWrittenForTheSignedInPersonCanBeReadThenDeleted()
    {
        _machine.WriteValue(RegistryRoot.CurrentUser, _scratchKey, "Setting", 1);

        Assert.Equal(1, _machine.ReadValue(RegistryRoot.CurrentUser, _scratchKey, "Setting"));

        _machine.DeleteValue(RegistryRoot.CurrentUser, _scratchKey, "Setting");

        Assert.Null(_machine.ReadValue(RegistryRoot.CurrentUser, _scratchKey, "Setting"));
    }

    [Fact]
    public void TheWriteLandsInThe64BitRegistryNotTheRedirectedOne()
    {
        _machine.WriteValue(RegistryRoot.CurrentUser, _scratchKey, "Setting", 7);

        using var view64 = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64).OpenSubKey(_scratchKey);
        Assert.Equal(7, view64?.GetValue("Setting"));
    }

    [Fact]
    public void DeletingAValueThatIsNotThereIsNotAnError()
    {
        _machine.DeleteValue(RegistryRoot.CurrentUser, _scratchKey, "NeverSet");
        _machine.DeleteValue(RegistryRoot.CurrentUser, _scratchKey + "-missing", "NeverSet");
    }

    [Fact]
    public void WhenTheSignedInPersonIsTheRunningAccountNothingIsLocked() =>
        Assert.Null(_machine.OtherSignedInUser);

    [Theory]
    [InlineData("name'; Remove-Item C:\\ -Recurse; '")]
    [InlineData("name with space")]
    [InlineData("$(whoami)")]
    [InlineData("")]
    public void AnythingButAPlainPackageNameIsRefusedBeforeACommandIsBuilt(string packageName) =>
        Assert.Throws<ArgumentException>(() => _machine.RemoveApps([packageName]));
}
