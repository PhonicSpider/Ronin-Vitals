using System.ServiceProcess;
using RoninVitals.Models;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class NewSymptomRulesTests
{
    private static readonly DateTime Today = new(2026, 12, 23);

    private static ServiceReading Running(string name) => new(name, name, ServiceControllerStatus.Running, ServiceStartMode.Automatic, MustBeRunning: true);

    // ── Services ────────────────────────────────────────────────────────────

    [Fact]
    public void Services_AllRunning_Pass() =>
        Assert.Equal(CheckStatus.Pass, ServiceHealthRules.Judge("sound", [Running("Windows Audio")]).Status);

    [Fact]
    public void Services_SwitchedOff_IsBadAndNamed()
    {
        var off = Running("Windows Audio") with { Status = ServiceControllerStatus.Stopped, StartMode = ServiceStartMode.Disabled };
        var result = ServiceHealthRules.Judge("sound", [off]);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("Windows Audio", result.ResultText);
    }

    [Fact]
    public void Services_NeededButStopped_IsBad() =>
        Assert.Equal(CheckStatus.Bad, ServiceHealthRules.Judge("sound", [Running("Windows Audio") with { Status = ServiceControllerStatus.Stopped }]).Status);

    [Fact]
    public void Services_StartOnDemandAndStopped_Pass()
    {
        var idle = Running("Bluetooth") with { Status = ServiceControllerStatus.Stopped, StartMode = ServiceStartMode.Manual, MustBeRunning = false };

        Assert.Equal(CheckStatus.Pass, ServiceHealthRules.Judge("Bluetooth", [idle]).Status);
    }

    [Fact]
    public void Services_NoneInstalled_IsNotChecked() =>
        Assert.Equal(CheckStatus.NotChecked, ServiceHealthRules.Judge("sound", [Running("Windows Audio") with { Status = null }]).Status);

    // ── Sound ───────────────────────────────────────────────────────────────

    [Fact]
    public void Sound_NoOutputDevice_IsBad() =>
        Assert.Equal(CheckStatus.Bad, AudioRules.JudgeOutput(null).Status);

    [Theory]
    [InlineData(true, 80, CheckStatus.Bad)]
    [InlineData(false, 0, CheckStatus.Bad)]
    [InlineData(false, 8, CheckStatus.Warn)]
    [InlineData(false, 60, CheckStatus.Pass)]
    public void Sound_JudgesMuteAndVolume(bool muted, int volume, CheckStatus expected) =>
        Assert.Equal(expected, AudioRules.JudgeOutput(new AudioOutput("Speakers", muted, volume)).Status);

    // ── Printers ────────────────────────────────────────────────────────────

    private static PrinterState Printer(string name, bool isDefault = true, bool offline = false, int errorState = 0) =>
        new(name, isDefault, offline, errorState);

    [Fact]
    public void Printers_NoneInstalled_IsBad() =>
        Assert.Equal(CheckStatus.Bad, PrinterRules.JudgePrinters([]).Status);

    [Fact]
    public void Printers_DefaultOffline_IsBad() =>
        Assert.Equal(CheckStatus.Bad, PrinterRules.JudgePrinters([Printer("Office", offline: true)]).Status);

    [Fact]
    public void Printers_OutOfPaper_SaysSo()
    {
        var result = PrinterRules.JudgePrinters([Printer("Office", errorState: 4)]);

        Assert.Equal(CheckStatus.Bad, result.Status);
        Assert.Contains("paper", result.ResultText);
    }

    [Fact]
    public void Printers_DefaultReady_Passes() =>
        Assert.Equal(CheckStatus.Pass, PrinterRules.JudgePrinters([Printer("Office"), Printer("Spare", isDefault: false, offline: true)]).Status);

    [Fact]
    public void Printers_DefaultThatOnlyMakesFiles_Warns() =>
        Assert.Equal(CheckStatus.Warn, PrinterRules.JudgePrinters([Printer("Microsoft Print to PDF")]).Status);

    [Theory]
    [InlineData(0, 0, CheckStatus.Pass)]
    [InlineData(1, 2, CheckStatus.Pass)]
    [InlineData(2, 45, CheckStatus.Warn)]
    public void PrintQueue_OldJobsAreStuck(int jobs, int oldestMinutes, CheckStatus expected)
    {
        var submitted = Enumerable.Range(0, jobs).Select(_ => Today.AddMinutes(-oldestMinutes)).ToList();

        Assert.Equal(expected, PrinterRules.JudgeQueue(submitted, Today).Status);
    }

    // ── Bluetooth and USB ───────────────────────────────────────────────────

    [Fact]
    public void Bluetooth_NoHardware_IsNotChecked() =>
        Assert.Equal(CheckStatus.NotChecked, ConnectedDeviceRules.JudgeBluetooth([]).Status);

    [Theory]
    [InlineData(0, CheckStatus.Pass)]
    [InlineData(22, CheckStatus.Bad)]
    [InlineData(43, CheckStatus.Bad)]
    public void Bluetooth_JudgesTheAdaptersProblemCode(int problemCode, CheckStatus expected) =>
        Assert.Equal(expected, ConnectedDeviceRules.JudgeBluetooth([new BluetoothDevice("Radio", problemCode)]).Status);

    [Fact]
    public void UsbSleep_On_IsInformationNotAFault()
    {
        var result = ConnectedDeviceRules.JudgeUsbSleep(pluggedIn: true, onBattery: true);

        Assert.Equal(CheckStatus.Pass, result.Status);
        Assert.Contains("disconnects", result.ResultText);
    }

    // ── Screen ──────────────────────────────────────────────────────────────

    [Fact]
    public void RefreshRate_BelowWhatTheScreenCanDo_Warns()
    {
        var result = DisplayRules.JudgeRefreshRates([new DisplayMode("Screen 1", 60, 144)]);

        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("144", result.ResultText);
    }

    [Theory]
    [InlineData(144, 144)]
    [InlineData(59, 60)]
    public void RefreshRate_AtTheTop_Passes(int current, int highest) =>
        Assert.Equal(CheckStatus.Pass, DisplayRules.JudgeRefreshRates([new DisplayMode("Screen 1", current, highest)]).Status);

    [Fact]
    public void RefreshRate_NoScreensRead_IsNotChecked() =>
        Assert.Equal(CheckStatus.NotChecked, DisplayRules.JudgeRefreshRates([]).Status);

    [Fact]
    public void GraphicsDriver_Old_Warns() =>
        Assert.Equal(CheckStatus.Warn, DisplayRules.JudgeDrivers([new GraphicsDriver("GPU", "1.0", Today.AddYears(-3))], Today).Status);

    [Fact]
    public void GraphicsDriver_BasicAdapter_IsBad() =>
        Assert.Equal(CheckStatus.Bad, DisplayRules.JudgeDrivers([new GraphicsDriver("Microsoft Basic Display Adapter", "10.0", Today)], Today).Status);

    [Fact]
    public void GraphicsDriver_Recent_Passes() =>
        Assert.Equal(CheckStatus.Pass, DisplayRules.JudgeDrivers([new GraphicsDriver("GPU", "1.0", Today.AddMonths(-2))], Today).Status);

    // ── Sleep ───────────────────────────────────────────────────────────────

    private const string Requests = "DISPLAY:\nNone.\n\nSYSTEM:\n[DRIVER] Realtek High Definition Audio (HDAUDIO\\FUNC_01)\nAn audio stream is currently in use.\n\nAWAYMODE:\nNone.\n\nEXECUTION:\n[PROCESS] \\Device\\HarddiskVolume3\\Program Files\\Player\\player.exe\n";

    [Fact]
    public void SleepRequests_AreReadByProgramName()
    {
        var blockers = SleepRules.ParseRequests(Requests);

        Assert.Equal(["Realtek High Definition Audio", "player.exe"], blockers);
        Assert.Equal(CheckStatus.Warn, SleepRules.JudgeRequests(blockers).Status);
    }

    [Fact]
    public void SleepRequests_NoneListed_Passes() =>
        Assert.Equal(CheckStatus.Pass, SleepRules.JudgeRequests(SleepRules.ParseRequests("DISPLAY:\nNone.\n\nSYSTEM:\nNone.\n")).Status);

    [Fact]
    public void WakeDevices_NoneIsNotADevice() =>
        Assert.Empty(SleepRules.ParseWakeDevices("NONE\r\n"));

    [Fact]
    public void WakeDevices_NetworkAdapterWarns()
    {
        var devices = SleepRules.ParseWakeDevices("HID Keyboard Device\r\nIntel(R) Ethernet Controller I225-V\r\n");
        var result = SleepRules.JudgeWakeDevices(devices);

        Assert.Equal(2, devices.Count);
        Assert.Equal(CheckStatus.Warn, result.Status);
        Assert.Contains("Ethernet", result.ResultText);
    }

    [Fact]
    public void Wakes_NoneRecorded_Passes() =>
        Assert.Equal(CheckStatus.Pass, SleepRules.JudgeWakes([]).Status);

    [Fact]
    public void Wakes_NamesTheMostCommonCause()
    {
        var result = SleepRules.JudgeWakes([new WakeEvent(Today, "Timer"), new WakeEvent(Today, "Timer"), new WakeEvent(Today, "Power Button")]);

        Assert.Contains("Timer", result.ResultText);
    }

    // ── Built-in protections ────────────────────────────────────────────────

    [Fact]
    public void Firewall_AllOn_Passes() =>
        Assert.Equal(CheckStatus.Pass, ProtectionRules.JudgeFirewall(profilesOff: [], otherFirewalls: []).Status);

    [Fact]
    public void Firewall_OffWithNothingElse_IsBad() =>
        Assert.Equal(CheckStatus.Bad, ProtectionRules.JudgeFirewall(["Public"], []).Status);

    [Fact]
    public void Firewall_OffButAnotherIsRegistered_Warns() =>
        Assert.Equal(CheckStatus.Warn, ProtectionRules.JudgeFirewall(["Public"], ["Other Firewall"]).Status);

    [Theory]
    [InlineData(false, 5, CheckStatus.Bad)]
    [InlineData(true, 0, CheckStatus.Warn)]
    [InlineData(true, 5, CheckStatus.Pass)]
    public void AdminPrompts_AreJudged(bool enabled, int behaviour, CheckStatus expected) =>
        Assert.Equal(expected, ProtectionRules.JudgeAdminPrompts(enabled, behaviour).Status);

    [Theory]
    [InlineData(false, true, CheckStatus.Pass)]
    [InlineData(true, true, CheckStatus.Warn)]
    [InlineData(true, false, CheckStatus.Bad)]
    public void RemoteDesktop_IsJudged(bool enabled, bool requiresSignInFirst, CheckStatus expected) =>
        Assert.Equal(expected, ProtectionRules.JudgeRemoteDesktop(enabled, requiresSignInFirst).Status);
}
