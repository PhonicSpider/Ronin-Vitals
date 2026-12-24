using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class NewSymptomCardsTests
{
    private static Symptom Card(string id) =>
        VitalsCatalog.Sections.SelectMany(section => section.Symptoms).Single(symptom => symptom.Id == id);

    public static TheoryData<string, Func<CheckResult>> CardsAndTheirOwnCheck => new()
    {
        { "sound", AudioDiagnosticsService.CheckDefaultOutput },
        { "sound", ServiceHealthService.CheckSoundServices },
        { "printer", PrinterDiagnosticsService.CheckPrinters },
        { "printer", PrinterDiagnosticsService.CheckPrintQueue },
        { "printer", ServiceHealthService.CheckPrintService },
        { "devices", ConnectedDeviceDiagnosticsService.CheckBluetoothAdapter },
        { "devices", ConnectedDeviceDiagnosticsService.CheckUsbPowerSaving },
        { "display", DisplayDiagnosticsService.CheckRefreshRate },
        { "display", DisplayDiagnosticsService.CheckGraphicsDriver },
        { "games", DisplayDiagnosticsService.CheckRefreshRate },
        { "sleep", SleepDiagnosticsService.CheckSleepBlockers },
        { "sleep", SleepDiagnosticsService.CheckWakeDevices },
        { "sleep", SleepDiagnosticsService.CheckRecentWakes },
        { "freeze", EventLogDiagnosticsService.CheckHardwareErrors },
        { "protection", ProtectionDiagnosticsService.CheckFirewallOn },
        { "protection", ProtectionDiagnosticsService.CheckAdminPrompts },
        { "protection", ProtectionDiagnosticsService.CheckRemoteDesktop },
        { "nointernet", ServiceHealthService.CheckNetworkServices },
        { "wifidrop", ServiceHealthService.CheckWifiServices },
    };

    [Theory]
    [MemberData(nameof(CardsAndTheirOwnCheck))]
    public void TheCardRunsTheCheck(string id, Func<CheckResult> check) =>
        Assert.Contains(Card(id).Checks, definition => definition.RealCheck == check);

    [Theory]
    [InlineData("games")]
    [InlineData("freeze")]
    [InlineData("sound")]
    [InlineData("printer")]
    [InlineData("devices")]
    [InlineData("display")]
    [InlineData("sleep")]
    public void NewHardwareCards_ComeBeforeCheckEverything(string id)
    {
        var ids = VitalsCatalog.GetSection(SectionKey.Hardware).Symptoms.Select(symptom => symptom.Id).ToList();

        Assert.InRange(ids.IndexOf(id), 0, ids.IndexOf("hwall") - 1);
    }
}
