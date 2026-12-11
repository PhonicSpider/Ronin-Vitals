using System.Globalization;
using System.Text.RegularExpressions;

namespace RoninVitals.Services;

/// <summary>Whether Windows let <c>netsh wlan</c> answer, and if it didn't, what the person can do about it.</summary>
public enum WlanAccess
{
    Available,
    NoWirelessAdapter,

    /// <summary>Windows 11 hides nearby Wi-Fi from programs until Location is switched on.</summary>
    NeedsLocation,
    NeedsAdministrator,
}

/// <summary>The Wi-Fi adapter's current link, as <c>netsh wlan show interfaces</c> lists it. Anything Windows doesn't report is null.</summary>
public sealed record WifiLink(
    string AdapterName,
    string State,
    string? Ssid,
    string? Band,
    int? Channel,
    string? RadioType,
    string? Authentication,
    string? Cipher,
    int? ReceiveMegabits,
    int? TransmitMegabits,
    int? SignalPercent,
    bool? RadioHardwareOn,
    bool? RadioSoftwareOn)
{
    public bool IsConnected => State.Equals("connected", StringComparison.OrdinalIgnoreCase);

    /// <summary>The slower of the two directions, which is the one that limits a connection.</summary>
    public int? SlowestRateMegabits =>
        ReceiveMegabits is { } receive && TransmitMegabits is { } transmit ? Math.Min(receive, transmit) : ReceiveMegabits ?? TransmitMegabits;
}

/// <summary>One access point seen in a scan. Only the name of the network is kept (to tell your own router's bands apart), never the access point's hardware address.</summary>
public sealed record NearbyNetwork(string Ssid, int SignalPercent, string Band, int Channel, string RadioType);

/// <summary>Reads the text <c>netsh wlan</c> prints. No .NET API exposes Wi-Fi band, channel or neighbours, so this is the source. It expects English output.</summary>
public static class WlanOutput
{
    public const string Band24 = "2.4 GHz";
    public const string Band5 = "5 GHz";
    public const string Band6 = "6 GHz";

    private static readonly Regex NetworkHeading = new(@"^SSID\s+\d+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex AccessPointHeading = new(@"^BSSID\s+\d+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>What to tell the person when no adapter could be read. On a PC set to another language the likely cause is the English-only parser.</summary>
    public static string DescribeUnreadable(string displayLanguageCode) =>
        displayLanguageCode.Equals("en", StringComparison.OrdinalIgnoreCase)
            ? "Couldn't read the Wi-Fi details Windows reports."
            : "Couldn't read the Wi-Fi details. Vitals reads Windows' Wi-Fi report in English only, and this PC's display language is something else.";

    public static WlanAccess ClassifyAccess(string output)
    {
        if (output.Contains("no wireless interface", StringComparison.OrdinalIgnoreCase)) return WlanAccess.NoWirelessAdapter;
        if (output.Contains("location permission", StringComparison.OrdinalIgnoreCase)) return WlanAccess.NeedsLocation;
        if (output.Contains("requires elevation", StringComparison.OrdinalIgnoreCase)) return WlanAccess.NeedsAdministrator;
        return WlanAccess.Available;
    }

    /// <summary>The connected adapter's link, or the first adapter listed when none is connected. Null when the output lists no adapter.</summary>
    public static WifiLink? ParseLink(string output)
    {
        var blocks = SplitIntoAdapterBlocks(output);
        var chosen = blocks.FirstOrDefault(block => IsConnected(block.Values)) ?? blocks.FirstOrDefault();
        return chosen is null ? null : ToLink(chosen);
    }

    private sealed record AdapterBlock(Dictionary<string, string> Values, bool? RadioHardwareOn, bool? RadioSoftwareOn);

    private static bool IsConnected(Dictionary<string, string> values) =>
        values.GetValueOrDefault("State")?.Equals("connected", StringComparison.OrdinalIgnoreCase) == true;

    private static List<AdapterBlock> SplitIntoAdapterBlocks(string output)
    {
        var blocks = new List<AdapterBlock>();
        Dictionary<string, string>? values = null;
        bool? hardwareOn = null, softwareOn = null;
        var lastKey = string.Empty;

        void Finish()
        {
            if (values is not null) blocks.Add(new AdapterBlock(values, hardwareOn, softwareOn));
        }

        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            var separator = line.IndexOf(':');

            if (separator < 1)
            {
                // The radio status runs over two lines: "Hardware On" after the colon, "Software On" on the next line.
                if (lastKey == "Radio status") ReadRadioState(line.Trim(), ref hardwareOn, ref softwareOn);
                continue;
            }

            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (key == "Name")
            {
                Finish();
                values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                hardwareOn = softwareOn = null;
            }
            if (values is null) continue;

            lastKey = key;
            values.TryAdd(key, value);
            if (key == "Radio status") ReadRadioState(value, ref hardwareOn, ref softwareOn);
        }
        Finish();
        return blocks;
    }

    private static void ReadRadioState(string text, ref bool? hardwareOn, ref bool? softwareOn)
    {
        if (text.StartsWith("Hardware", StringComparison.OrdinalIgnoreCase)) hardwareOn = text.EndsWith("On", StringComparison.OrdinalIgnoreCase);
        else if (text.StartsWith("Software", StringComparison.OrdinalIgnoreCase)) softwareOn = text.EndsWith("On", StringComparison.OrdinalIgnoreCase);
    }

    private static WifiLink ToLink(AdapterBlock block)
    {
        string? Text(string key) => block.Values.TryGetValue(key, out var value) && value.Length > 0 ? value : null;
        var channel = ReadNumber(Text("Channel"));
        return new WifiLink(
            AdapterName: Text("Description") ?? Text("Name") ?? "Wi-Fi adapter",
            State: Text("State") ?? "(not reported)",
            Ssid: Text("SSID"),
            Band: channel is { } channelNumber ? BandOf(Text("Band"), channelNumber) : Text("Band"),
            Channel: channel,
            RadioType: Text("Radio type"),
            Authentication: Text("Authentication"),
            Cipher: Text("Cipher"),
            ReceiveMegabits: ReadNumber(Text("Receive rate (Mbps)")),
            TransmitMegabits: ReadNumber(Text("Transmit rate (Mbps)")),
            SignalPercent: ReadNumber(Text("Signal")?.TrimEnd('%')),
            RadioHardwareOn: block.RadioHardwareOn,
            RadioSoftwareOn: block.RadioSoftwareOn);
    }

    /// <summary>A whole number from text such as "1201", "866.7" or "99". Anything else is null.</summary>
    private static int? ReadNumber(string? text)
    {
        if (text is null) return null;
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? (int)Math.Round(number) : null;
    }

    /// <summary>The band Windows names, or one worked out from the channel number when an older Windows leaves it out.</summary>
    public static string BandOf(string? bandText, int channel)
    {
        if (bandText is not null)
        {
            if (bandText.Contains("2.4", StringComparison.Ordinal)) return Band24;
            if (bandText.Contains('6')) return Band6;
            if (bandText.Contains('5')) return Band5;
        }
        return channel <= 14 ? Band24 : Band5;
    }

    /// <summary>Every access point in a <c>show networks mode=bssid</c> scan that reports a signal and a channel.</summary>
    public static List<NearbyNetwork> ParseNearbyNetworks(string output)
    {
        var networks = new List<NearbyNetwork>();
        var ssid = string.Empty;
        var inAccessPoint = false;
        int? signal = null, channel = null;
        string? bandText = null, radioType = null;

        void FinishAccessPoint()
        {
            if (inAccessPoint && signal is { } signalPercent && channel is { } channelNumber)
                networks.Add(new NearbyNetwork(ssid, signalPercent, BandOf(bandText, channelNumber), channelNumber, radioType ?? string.Empty));
            inAccessPoint = false;
            signal = channel = null;
            bandText = radioType = null;
        }

        foreach (var rawLine in output.Split('\n'))
        {
            var separator = rawLine.IndexOf(':');
            if (separator < 1) continue;
            var key = rawLine[..separator].Trim();
            var value = rawLine[(separator + 1)..].Trim();

            if (NetworkHeading.IsMatch(key))
            {
                FinishAccessPoint();
                ssid = value;
            }
            else if (AccessPointHeading.IsMatch(key))
            {
                FinishAccessPoint();
                inAccessPoint = true;
            }
            else if (inAccessPoint)
            {
                switch (key)
                {
                    case "Signal": signal = ReadNumber(value.TrimEnd('%')); break;
                    case "Channel": channel = ReadNumber(value); break;
                    case "Band": bandText = value; break;
                    case "Radio type": radioType = value; break;
                }
            }
        }
        FinishAccessPoint();
        return networks;
    }
}
