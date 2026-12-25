using System.Globalization;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using RoninVitals.Models;
using RoninVitals.Services.Admin;

namespace RoninVitals.Services;

/// <summary>
/// Wi-Fi checks. Signal, band, channel and nearby networks come from <c>netsh wlan</c> (no .NET API exposes them) and are
/// read by <see cref="WlanOutput"/>; <see cref="WifiRules"/> judges them. Power saving uses the documented powercfg setting.
/// Checks are read-only; the one fix only changes that power-plan setting and can be undone.
/// </summary>
public static class WifiDiagnosticsService
{
    private const int MediumPowerSavingMode = 2;
    private const string InterfacesCommand = "netsh wlan show interfaces";
    private const string NetworksCommand = "netsh wlan show networks mode=bssid";

    // powercfg ids for "Wireless Adapter Settings" and its "Power Saving Mode" (0 = Maximum Performance ... 3 = Maximum Power Saving).
    private const string WirelessSubgroup = "19cbb8fa-5279-450e-9fac-8a3d5fedd0c1";
    private const string WirelessPowerSetting = "12bbebe6-58d6-4636-95bb-3217ef867c1a";
    private static readonly string[] PowerModeNames = ["Maximum Performance", "Low Power Saving", "Medium Power Saving", "Maximum Power Saving"];

    private static readonly TimeSpan ToolTimeout = TimeSpan.FromSeconds(10);
    private static readonly Regex PluggedInIndexLine = new(@"Current AC Power Setting Index:\s*0x([0-9a-fA-F]+)", RegexOptions.Compiled);
    private static readonly Regex OnBatteryIndexLine = new(@"Current DC Power Setting Index:\s*0x([0-9a-fA-F]+)", RegexOptions.Compiled);

    private sealed record PowerSavingModes(int PluggedIn, int OnBattery);

    /// <summary>The modes in place just before the fix ran, so undo can put them back exactly.</summary>
    private static PowerSavingModes? _modesBeforeFix;

    // ── netsh wlan ──────────────────────────────────────────────────────────────────────────

    private sealed record LinkReading(WlanAccess Access, WifiLink? Link);
    private sealed record ScanReading(WlanAccess Access, IReadOnlyList<NearbyNetwork> Networks);

    private static string RunNetsh(string arguments) => ProcessRunner.Run("netsh", arguments, ToolTimeout).Output;

    private static LinkReading ReadLink()
    {
        var output = RunNetsh("wlan show interfaces");
        var access = WlanOutput.ClassifyAccess(output);
        return new LinkReading(access, access == WlanAccess.Available ? WlanOutput.ParseLink(output) : null);
    }

    private static ScanReading ReadNearbyNetworks()
    {
        var output = RunNetsh("wlan show networks mode=bssid");
        var access = WlanOutput.ClassifyAccess(output);
        return new ScanReading(access, access == WlanAccess.Available ? WlanOutput.ParseNearbyNetworks(output) : []);
    }

    /// <summary>
    /// Reads the Wi-Fi link and hands it to <paramref name="judge"/>. When Windows won't answer, or the PC has no Wi-Fi
    /// adapter, the result says so instead.
    /// </summary>
    private static CheckResult JudgeLink(string whatIsNeeded, string techCommand, Func<WifiLink, CheckResult> judge)
    {
        if (OutputLanguage.NotReadableHere(techCommand) is { } notReadable) return notReadable;

        var reading = ReadLink();
        if (WifiRules.ExplainUnavailable(reading.Access, whatIsNeeded) is { } unavailable)
            return unavailable with { TechCommand = techCommand, TechDetail = $"netsh wlan show interfaces: {reading.Access}" };

        if (reading.Link is null)
            return new CheckResult(CheckStatus.NotChecked, WlanOutput.DescribeUnreadable(CultureInfo.InstalledUICulture.TwoLetterISOLanguageName), techCommand, "netsh listed no Wi-Fi adapter Vitals could read.");

        var result = judge(reading.Link);
        return result with { TechCommand = result.TechCommand ?? techCommand, TechDetail = result.TechDetail ?? DescribeLink(reading.Link) };
    }

    /// <summary>Raw link details for the technician line only (never the friendly text). The network's name is left out: reports get shared.</summary>
    private static string DescribeLink(WifiLink link)
    {
        var details = new List<string> { $"State = {link.State}" };
        if (link.Band is not null) details.Add($"Band = {link.Band}");
        if (link.Channel is { } channel) details.Add($"Channel = {channel}");
        if (link.RadioType is not null) details.Add($"Radio type = {link.RadioType}");
        if (link.SignalPercent is { } signal) details.Add($"Signal = {signal}%");
        if (link.ReceiveMegabits is { } receive) details.Add($"Receive rate = {receive} Mbps");
        if (link.TransmitMegabits is { } transmit) details.Add($"Transmit rate = {transmit} Mbps");
        if (link.Authentication is not null) details.Add($"Authentication = {link.Authentication}");
        if (link.Cipher is not null) details.Add($"Cipher = {link.Cipher}");
        return string.Join(", ", details);
    }

    private static bool IsOnCable() => ActiveAdapter.Find() is { NetworkInterfaceType: not NetworkInterfaceType.Wireless80211 };

    internal static CheckResult SoftenOnCable(CheckResult result) => WifiRules.SoftenOnCable(result, result.Status == CheckStatus.Warn && IsOnCable());

    /// <summary>For checks that only make sense on Wi-Fi: a result explaining why, when the active connection is wired.</summary>
    private static CheckResult? ExplainWhenNotOnWifi(string subject)
    {
        var adapter = ActiveAdapter.Find();
        if (adapter is null || adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) return null;

        var connectionType = adapter.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? "Ethernet" : "a wired connection";
        return new CheckResult(CheckStatus.Pass, $"You're connected over {connectionType}, not Wi-Fi - {subject} doesn't apply here.",
            "Get-NetAdapter | Where-Object Status -eq Up", $"{adapter.Name}: {adapter.NetworkInterfaceType}");
    }

    // ── Signal, speed and security ──────────────────────────────────────────────────────────

    public static CheckResult CheckSignalStrength() =>
        SoftenOnCable(JudgeLink("signal strength", InterfacesCommand, WifiRules.JudgeSignal));

    /// <summary>Signal strength for cards that are not about Wi-Fi: says "doesn't apply" on a wired connection instead of warning about Wi-Fi.</summary>
    public static CheckResult CheckSignalStrengthIfActive() =>
        ExplainWhenNotOnWifi("signal strength") ?? CheckSignalStrength();

    /// <summary>The band, standard and speed of the link. The scan is optional: without it the check still judges speed and standard.</summary>
    public static CheckResult CheckLinkQuality() =>
        JudgeLink("the band and speed", $"{InterfacesCommand}; {NetworksCommand}", link =>
        {
            var nearby = link.IsConnected ? ReadNearbyNetworks().Networks : [];
            return WifiRules.JudgeLinkQuality(link, nearby) with { Tables = WifiRules.BuildLinkTables(link) };
        });

    /// <summary>The band and speed for cards that are not about Wi-Fi: says "doesn't apply" on a wired connection.</summary>
    public static CheckResult CheckLinkQualityIfActive() =>
        ExplainWhenNotOnWifi("the Wi-Fi band and speed check") ?? CheckLinkQuality();

    public static CheckResult CheckSecurity() =>
        JudgeLink("how the network is secured", InterfacesCommand, WifiRules.JudgeSecurity);

    /// <summary>Whether the Wi-Fi switch or Airplane mode has the radio off, and whether the PC is online another way.</summary>
    public static CheckResult CheckWifiRadio() =>
        JudgeLink("the Wi-Fi switch", InterfacesCommand, link =>
        {
            var active = ActiveAdapter.Find();
            var hasOtherConnection = active is not null && active.NetworkInterfaceType != NetworkInterfaceType.Wireless80211;
            return WifiRules.JudgeRadio(link, hasOtherConnection);
        });

    // ── Interference ────────────────────────────────────────────────────────────────────────

    /// <summary>Channel interference for cards that are not about Wi-Fi: says "doesn't apply" on a wired connection.</summary>
    public static CheckResult CheckNetworkCongestion() =>
        ExplainWhenNotOnWifi("channel congestion") ?? CheckChannelInterference();

    /// <summary>
    /// Counts nearby networks sharing or overlapping this Wi-Fi channel. Not gated on the active adapter: a PC on Ethernet can
    /// still have a Wi-Fi problem. When Windows hides the scan, the result says why instead of passing.
    /// </summary>
    public static CheckResult CheckChannelInterference() =>
        SoftenOnCable(JudgeLink("which channel you're on", $"{InterfacesCommand}; {NetworksCommand}", link =>
        {
            if (!link.IsConnected) return WifiRules.JudgeInterference(link, []);

            var scan = ReadNearbyNetworks();
            if (WifiRules.ExplainUnavailable(scan.Access, "the nearby Wi-Fi networks") is { } unavailable)
                return unavailable with { TechDetail = $"netsh wlan show networks mode=bssid: {scan.Access}. {DescribeLink(link)}" };

            return WifiRules.JudgeInterference(link, scan.Networks) with
            {
                TechDetail = $"{DescribeLink(link)}. Access points seen: {scan.Networks.Count}.",
                Tables = WifiRules.BuildChannelTables(link, scan.Networks),
            };
        }));

    // ── Power saving ────────────────────────────────────────────────────────────────────────

    private static PowerSavingModes? ReadPowerSavingModes(out string rawOutput)
    {
        rawOutput = ProcessRunner.Run("powercfg", $"/query SCHEME_CURRENT {WirelessSubgroup} {WirelessPowerSetting}", ToolTimeout).Output;
        var pluggedIn = PluggedInIndexLine.Match(rawOutput);
        var onBattery = OnBatteryIndexLine.Match(rawOutput);
        if (!pluggedIn.Success || !onBattery.Success) return null;
        return new PowerSavingModes(Convert.ToInt32(pluggedIn.Groups[1].Value, 16), Convert.ToInt32(onBattery.Groups[1].Value, 16));
    }

    private static string DescribePowerMode(int mode) =>
        mode >= 0 && mode < PowerModeNames.Length ? PowerModeNames[mode] : $"mode {mode}";

    private static bool SetPowerSavingModes(PowerSavingModes modes)
    {
        var settingPath = $"SCHEME_CURRENT {WirelessSubgroup} {WirelessPowerSetting}";
        return ProcessRunner.Run("powercfg", $"/setacvalueindex {settingPath} {modes.PluggedIn}", ToolTimeout).Succeeded
            && ProcessRunner.Run("powercfg", $"/setdcvalueindex {settingPath} {modes.OnBattery}", ToolTimeout).Succeeded
            && ProcessRunner.Run("powercfg", "/setactive SCHEME_CURRENT", ToolTimeout).Succeeded;
    }

    public static CheckResult CheckPowerSaving() => SoftenOnCable(JudgePowerSaving());

    private static CheckResult JudgePowerSaving()
    {
        var techCommand = $"powercfg /query SCHEME_CURRENT {WirelessSubgroup} {WirelessPowerSetting}";
        if (OutputLanguage.NotReadableHere(techCommand) is { } notReadable) return notReadable;

        var modes = ReadPowerSavingModes(out var rawOutput);
        if (string.IsNullOrWhiteSpace(rawOutput))
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read your Wi-Fi power-saving setting.", techCommand, "powercfg returned no output.");
        if (modes is null)
            return new CheckResult(CheckStatus.Pass, "Your power plan has no Wi-Fi power-saving setting - nothing to change here.", techCommand, "No AC/DC power setting index in powercfg output.");

        var pluggedIn = DescribePowerMode(modes.PluggedIn);
        var onBattery = DescribePowerMode(modes.OnBattery);
        var techDetail = $"AC index = {modes.PluggedIn} ({pluggedIn}), DC index = {modes.OnBattery} ({onBattery})";
        return Math.Max(modes.PluggedIn, modes.OnBattery) >= MediumPowerSavingMode
            ? new CheckResult(CheckStatus.Warn, $"Windows lets your Wi-Fi adapter power down to save energy (plugged in: {pluggedIn}, on battery: {onBattery}) - that can cause drops.", techCommand, techDetail)
            : new CheckResult(CheckStatus.Pass, "Windows isn't aggressively powering down your Wi-Fi adapter.", techCommand, techDetail);
    }

    /// <summary>SafeAutoFix: sets Wi-Fi power saving to Maximum Performance on the active power plan, remembering the old values for undo.</summary>
    public static Task<bool> DisableWirelessPowerSavingAsync() => Task.Run(() =>
    {
        _modesBeforeFix = ReadPowerSavingModes(out _);
        return ChangePowerSavingAsync(new PowerSavingModes(PluggedIn: 0, OnBattery: 0));
    });

    public static Task<bool> RestoreWirelessPowerSavingAsync() => Task.Run(() =>
        _modesBeforeFix is { } previousModes ? ChangePowerSavingAsync(previousModes) : Task.FromResult(false));

    /// <summary>The person reads their own setting; only writing it may need the helper, which is told just the two numbers.</summary>
    private static Task<bool> ChangePowerSavingAsync(PowerSavingModes modes) => ElevationService.IsElevated
        ? Task.FromResult(SetPowerSavingModes(modes))
        : AdminAccess.FixAsync(AdminJobs.WifiPower, $"{modes.PluggedIn},{modes.OnBattery}");

    /// <summary>The helper's side: "plugged in,on battery", already checked to be two numbers from 0 to 3.</summary>
    internal static Task<bool> SetPowerSavingAsync(string modes) =>
        Task.FromResult(SetPowerSavingModes(new PowerSavingModes(modes[0] - '0', modes[2] - '0')));
}
