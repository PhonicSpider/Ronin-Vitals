using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.Tests;

public class NetworkDriverRulesTests
{
    private static readonly DateTime Today = new(2026, 12, 10);
    private const string WifiAdapter = "Intel(R) Wi-Fi 6 AX200 160MHz";

    private static NetworkAdapterDriver Driver(string name = WifiAdapter, int yearsOld = 1, int problemCode = 0, bool hasDate = true) =>
        new(name, "Intel Corporation", "22.250.1.2", hasDate ? Today.AddDays(-365 * yearsOld) : null, problemCode);

    // ── Which adapters count ─────────────────────────────────────────────────

    [Theory]
    [InlineData("Intel(R) Wi-Fi 6 AX200 160MHz", @"PCI\VEN_8086&DEV_2723&SUBSYS_00848086&REV_1A\4&2A5A1B0C&0&00E0", true)]
    [InlineData("Realtek PCIe 2.5GbE Family Controller", @"PCI\VEN_10EC&DEV_8125&SUBSYS_E0001458&REV_05\6&1A2B3C4D&0&0010020A", true)]
    [InlineData("Bluetooth Device (Personal Area Network)", @"BTH\MS_BTHPAN\7&1B5A9B5E&0&2", false)]
    [InlineData("Microsoft Wi-Fi Direct Virtual Adapter #2", @"{5D624F94-8850-40C3-A3FA-A4FD2080BAF3}\VWIFIMP_WFD\5&2F13A2E7&0&2", false)]
    [InlineData("Hyper-V Virtual Ethernet Adapter", @"ROOT\VMS_MP\0000", false)]
    [InlineData("Anything", "", false)]
    public void IsPhysicalHardware_KeepsRealAdaptersAndDropsTheVirtualOnes(string name, string pnpDeviceId, bool expected) =>
        Assert.Equal(expected, NetworkDriverRules.IsPhysicalHardware(name, pnpDeviceId));

    // ── Judging drivers ──────────────────────────────────────────────────────

    [Fact]
    public void Judge_NoAdaptersAtAllIsSaidPlainly() =>
        Assert.Equal(CheckStatus.Warn, NetworkDriverRules.Judge([], Today).Status);

    [Fact]
    public void Judge_ARecentDriverIsFine()
    {
        var result = NetworkDriverRules.Judge([Driver(yearsOld: 1)], Today);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("reasonably current", result.ResultText);
    }

    [Fact]
    public void Judge_ADriverOverTwoYearsOldIsWarnedAbout()
    {
        var result = NetworkDriverRules.Judge([Driver(yearsOld: 3)], Today);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("hasn't been updated since", result.ResultText);
        Assert.Contains(WifiAdapter, result.ResultText);
    }

    [Fact]
    public void Judge_AnAdapterWithADeviceManagerFaultIsAProblemWhateverItsAge()
    {
        var result = NetworkDriverRules.Judge([Driver(yearsOld: 0, problemCode: 10)], Today);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains(WifiAdapter, result.ResultText);
    }

    [Fact]
    public void Judge_AnAdapterYouSwitchedOffIsNotAFault() =>
        Assert.Equal(CheckStatus.Pass, NetworkDriverRules.Judge([Driver(yearsOld: 0, problemCode: 22)], Today).Status);

    [Fact]
    public void Judge_SeveralAdaptersAreJudgedTogetherAndTheOldestIsNamed()
    {
        var drivers = new[] { Driver(name: "Realtek PCIe 2.5GbE Family Controller", yearsOld: 1), Driver(yearsOld: 4) };

        var result = NetworkDriverRules.Judge(drivers, Today);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains(WifiAdapter, result.ResultText);
    }

    [Fact]
    public void Judge_SeveralCurrentAdaptersAreSummedUpInOneLine()
    {
        var drivers = new[] { Driver(name: "Realtek PCIe 2.5GbE Family Controller"), Driver() };

        Assert.Contains("All 2 network adapter drivers", NetworkDriverRules.Judge(drivers, Today).ResultText);
    }

    [Fact]
    public void Judge_AnUnreadableDateIsSaidPlainly() =>
        Assert.Equal(CheckStatus.NotChecked, NetworkDriverRules.Judge([Driver(hasDate: false)], Today).Status);

    [Fact]
    public void BuildTables_LabelsEachDriverAndMarksTheOnesNeedingAttention()
    {
        var drivers = new[] { Driver(name: "Realtek PCIe 2.5GbE Family Controller"), Driver(yearsOld: 4), Driver(name: "Broken adapter", problemCode: 10) };

        var table = Assert.Single(NetworkDriverRules.BuildTables(drivers, Today));

        Assert.Equal("OK", table.Rows[0].Cells[4]);
        Assert.Equal("Old", table.Rows[1].Cells[4]);
        Assert.Equal("Has a problem", table.Rows[2].Cells[4]);
        Assert.Equal(ReportRowEmphasis.Normal, table.Rows[0].Emphasis);
        Assert.Equal(ReportRowEmphasis.Notable, table.Rows[1].Emphasis);
    }

    // ── The adapter's own power setting ──────────────────────────────────────

    [Fact]
    public void JudgePower_NoReadableSettingIsNothingToChange() =>
        Assert.Equal(CheckStatus.Pass, NetworkDriverRules.JudgePower([]).Status);

    [Fact]
    public void JudgePower_WindowsMayTurnTheAdapterOffIsWarnedAbout()
    {
        var result = NetworkDriverRules.JudgePower([new AdapterPowerSetting(WifiAdapter, AllowsPowerOff: true)]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains(WifiAdapter, result.ResultText);
    }

    [Fact]
    public void JudgePower_PowerOffNotAllowedIsFine() =>
        Assert.Equal(CheckStatus.Pass, NetworkDriverRules.JudgePower([new AdapterPowerSetting(WifiAdapter, AllowsPowerOff: false)]).Status);
}
