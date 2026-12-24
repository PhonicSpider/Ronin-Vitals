using RoninVitals.Models;
using RoninVitals.Services;
using RoninVitals.Services.Admin;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>What the helper will change: only values the built-in debloat list could write, and fixes with no free input.</summary>
public class AdminChangeTests
{
    private static readonly RegistrySetting MachineSetting = DebloatCatalog.Items.SelectMany(item => item.Settings)
        .First(setting => setting.Root == RegistryRoot.LocalMachine && setting.OffValue is int);

    private static readonly RegistrySetting TextSetting = DebloatCatalog.Items.SelectMany(item => item.Settings)
        .First(setting => setting.Root == RegistryRoot.LocalMachine && setting.OffValue is string);

    [Fact]
    public void EveryCatalogSettingCanBeNamed_AndReadBack()
    {
        foreach (var setting in DebloatCatalog.Items.SelectMany(item => item.Settings))
            foreach (var value in new[] { setting.OffValue, setting.WindowsDefault, null })
            {
                var argument = DebloatAdminRules.Encode(setting.Root, setting.KeyPath, setting.ValueName, value);

                var change = DebloatAdminRules.Decode(argument!);

                Assert.Equal((setting.Root, setting.KeyPath, setting.ValueName), (change!.Setting.Root, change.Setting.KeyPath, change.Setting.ValueName));
                Assert.Equal(value, change.Value);
            }
    }

    [Fact]
    public void AValueThatIsNotOnTheList_CannotBeNamed() =>
        Assert.Null(DebloatAdminRules.Encode(RegistryRoot.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon", "Shell", "evil.exe"));

    [Theory]
    [InlineData("")]
    [InlineData("no.such.item|0|absent")]
    [InlineData("location.services|9|absent")]
    [InlineData("location.services|0|s:C:\\evil.exe")]
    [InlineData("location.services|0|i:1")]
    [InlineData("location.services|0|absent|more")]
    public void AChangeTheCatalogCouldNotMake_IsRefused(string argument) => Assert.Null(DebloatAdminRules.Decode(argument));

    [Fact]
    public void TextIsLimitedToWhatTheCatalogWrites()
    {
        var argument = DebloatAdminRules.Encode(TextSetting.Root, TextSetting.KeyPath, TextSetting.ValueName, "anything else");

        Assert.Null(argument is null ? null : DebloatAdminRules.Decode(argument));
    }

    [Fact]
    public void ANumberCanBePutBackAsItWas()
    {
        var argument = DebloatAdminRules.Encode(MachineSetting.Root, MachineSetting.KeyPath, MachineSetting.ValueName, 3);

        Assert.Equal(3, DebloatAdminRules.Decode(argument!)!.Value);
    }

    [Theory]
    [InlineData(false, @"Software\Microsoft\Windows", false)]
    [InlineData(false, @"Software\Policies\Microsoft\Windows\Explorer", true)]
    [InlineData(true, @"SOFTWARE\Microsoft\Windows", true)]
    public void OnlyMachineWideAndPolicyValuesNeedTheHelper(bool machine, string keyPath, bool needs) =>
        Assert.Equal(needs, DebloatAdminRules.NeedsAdmin(machine ? RegistryRoot.LocalMachine : RegistryRoot.CurrentUser, keyPath));

    [Theory]
    [InlineData("0,0", true)]
    [InlineData("3,1", true)]
    [InlineData("4,0", false)]
    [InlineData("0", false)]
    [InlineData("0,0,0", false)]
    [InlineData("-1,0", false)]
    public void WifiPowerSavingTakesTwoModesFromZeroToThree(string argument, bool accepted) =>
        Assert.Equal(accepted, AdminJobs.IsPowerModes(argument));

    [Theory]
    [InlineData(AdminJobs.FlushDns, "x")]
    [InlineData(AdminJobs.RenewIp, "adapter")]
    [InlineData(AdminJobs.WifiPower, null)]
    [InlineData(AdminJobs.MachineSetting, "junk")]
    public void TheRealJobListRefusesBadValuesBeforeDoingAnything(string job, string? argument)
    {
        var reply = AdminJobs.ForThisPc().Run(new AdminRequest(job, argument), _ => { }, CancellationToken.None).Reply;

        Assert.Equal(AdminJobs.ValueRefused, reply.Error);
    }
}
