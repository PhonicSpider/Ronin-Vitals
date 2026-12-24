using System.Globalization;
using System.Management;
using System.Text.RegularExpressions;
using RoninVitals.Models;

namespace RoninVitals.Services;

public static class ConnectedDeviceDiagnosticsService
{
    private const string UsbSettings = "2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226";
    private static readonly TimeSpan ToolTimeout = TimeSpan.FromSeconds(10);
    private static readonly Regex PluggedInLine = new(@"Current AC Power Setting Index:\s*0x([0-9a-fA-F]+)", RegexOptions.Compiled);
    private static readonly Regex OnBatteryLine = new(@"Current DC Power Setting Index:\s*0x([0-9a-fA-F]+)", RegexOptions.Compiled);

    public static CheckResult CheckBluetoothAdapter()
    {
        const string techCommand = "Get-CimInstance Win32_PnPEntity -Filter \"PNPClass='Bluetooth'\" | Where-Object DeviceID -notlike 'BTH*'";
        try
        {
            var radios = new List<BluetoothDevice>();
            using var searcher = new ManagementObjectSearcher("SELECT Name, DeviceID, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE PNPClass = 'Bluetooth'");
            foreach (ManagementObject device in searcher.Get())
            {
                // IDs starting with BTH are paired gadgets and Windows' own helpers, not the adapter.
                if (device["DeviceID"] is not string id || id.StartsWith("BTH", StringComparison.OrdinalIgnoreCase)) continue;
                radios.Add(new BluetoothDevice(device["Name"] as string ?? "Bluetooth adapter",
                    device["ConfigManagerErrorCode"] is uint code ? (int)code : 0));
            }

            var detail = radios.Count == 0 ? "No Bluetooth adapter listed." : string.Join("; ", radios.Select(radio => $"{radio.Name}: code {radio.ProblemCode}"));
            return ConnectedDeviceRules.JudgeBluetooth(radios) with { TechCommand = techCommand, TechDetail = detail };
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the list of Bluetooth devices.", techCommand, CheckText.DescribeException(exception));
        }
    }

    public static CheckResult CheckUsbPowerSaving()
    {
        const string techCommand = $"powercfg /query SCHEME_CURRENT {UsbSettings}";
        if (OutputLanguage.NotReadableHere(techCommand) is { } notReadable) return notReadable;

        var output = ProcessRunner.Run("powercfg", $"/query SCHEME_CURRENT {UsbSettings}", ToolTimeout).Output;
        var pluggedIn = PluggedInLine.Match(output);
        var onBattery = OnBatteryLine.Match(output);
        if (!pluggedIn.Success || !onBattery.Success)
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the USB power-saving setting from your power plan.", techCommand, output);

        var pluggedInOn = IsOn(pluggedIn);
        var onBatteryOn = IsOn(onBattery);
        return ConnectedDeviceRules.JudgeUsbSleep(pluggedInOn, onBatteryOn) with
        {
            TechCommand = techCommand,
            TechDetail = $"USB selective suspend: plugged in = {(pluggedInOn ? "on" : "off")}, on battery = {(onBatteryOn ? "on" : "off")}.",
        };
    }

    private static bool IsOn(Match match) => int.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) != 0;
}
