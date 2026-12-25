using System.IO;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security;
using Microsoft.Win32;
using RoninVitals.Models;
using static RoninVitals.Services.CheckText;

namespace RoninVitals.Services;

/// <summary>
/// Read-only checks of how this PC is connected: the adapters, how the address was set up, packet errors, VPNs, IPv6, what
/// Windows says about the connection, and the network drivers. How the readings are judged lives in <see cref="AdapterRules"/>,
/// <see cref="AddressRules"/>, <see cref="NetworkDriverRules"/> and <see cref="ConnectionStateRules"/>.
/// </summary>
public static class ConnectionDiagnosticsService
{
    private const string TcpipInterfacesKey = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";

    // Cloudflare's public resolver answers on its IPv6 address directly, so this tests IPv6 without needing DNS.
    private static readonly IPAddress Ipv6TestAddress = IPAddress.Parse("2606:4700:4700::1111");
    private const int Ipv6TestPort = 443;
    private static readonly TimeSpan Ipv6ConnectTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan ProfileQueryTimeout = TimeSpan.FromSeconds(20);

    private sealed record PhysicalAdapter(string ConnectionName, string PnpDeviceId, NetworkAdapterDriver Driver);

    // ── The adapters ─────────────────────────────────────────────────────────────────────────

    private static List<AdapterInfo> ReadAdapters()
    {
        var activeId = ActiveAdapter.Find()?.Id;
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(adapter => adapter.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(adapter => ToInfo(adapter, adapter.Id == activeId))
            .ToList();
    }

    private static AdapterInfo ToInfo(NetworkInterface adapter, bool isActive)
    {
        var isUp = adapter.OperationalStatus == OperationalStatus.Up;
        var properties = adapter.GetIPProperties();
        var dnsServers = properties.DnsAddresses
            .Where(address => address.AddressFamily == AddressFamily.InterNetwork && !address.Equals(IPAddress.Any))
            .Select(address => address.ToString())
            .ToList();

        return new AdapterInfo(
            Name: adapter.Name,
            Description: adapter.Description,
            Kind: AdapterRules.ClassifyKind(adapter.NetworkInterfaceType, adapter.Description),
            IsUp: isUp,
            SpeedBitsPerSecond: isUp ? adapter.Speed : 0,
            IsActive: isActive,
            Address: isUp ? ActiveAdapter.FindIPv4Address(adapter)?.ToString() : null,
            Gateway: isUp ? ActiveAdapter.FindIPv4Gateway(adapter)?.ToString() : null,
            DnsServers: isUp ? dnsServers : []);
    }

    public static CheckResult CheckConnectionSummary()
    {
        const string techCommand = "Get-NetAdapter; Get-NetIPConfiguration";
        try
        {
            var adapters = ReadAdapters();
            return AdapterRules.JudgeSummary(adapters) with
            {
                TechCommand = techCommand,
                TechDetail = AdapterRules.DescribeAdapters(adapters),
                Tables = AdapterRules.BuildSummaryTables(adapters),
            };
        }
        catch (NetworkInformationException exception)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't list this PC's network adapters.", techCommand, DescribeException(exception));
        }
    }

    public static CheckResult CheckVpn()
    {
        const string techCommand = "Get-NetAdapter | Where-Object { $_.Status -eq 'Up' -and $_.InterfaceDescription -match 'VPN|WireGuard|TAP|Wintun|AnyConnect' }";
        try
        {
            var adapters = ReadAdapters();
            return AdapterRules.JudgeVpn(adapters) with { TechCommand = techCommand, TechDetail = AdapterRules.DescribeAdapters(adapters.Where(adapter => adapter.IsUp).ToList()) };
        }
        catch (NetworkInformationException exception)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't check for a VPN.", techCommand, DescribeException(exception));
        }
    }

    // ── Packet errors ────────────────────────────────────────────────────────────────────────

    public static CheckResult CheckAdapterErrors()
    {
        const string techCommand = "Get-NetAdapterStatistics | Select-Object Name, ReceivedPacketErrors, OutboundPacketErrors, ReceivedDiscardedPackets, OutboundDiscardedPackets";
        try
        {
            var traffic = ReadTraffic(ActiveAdapter.Find());
            return AdapterRules.JudgeTraffic(traffic) with
            {
                TechCommand = techCommand,
                TechDetail = AdapterRules.DescribeTraffic(traffic),
                Tables = AdapterRules.BuildTrafficTables(traffic),
            };
        }
        catch (Exception exception) when (exception is NetworkInformationException or PlatformNotSupportedException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the adapter's packet counters.", techCommand, DescribeException(exception));
        }
    }

    private static AdapterTraffic? ReadTraffic(NetworkInterface? adapter)
    {
        if (adapter is null) return null;

        var statistics = adapter.GetIPStatistics();
        return new AdapterTraffic(
            adapter.Name,
            PacketsReceived: statistics.UnicastPacketsReceived + statistics.NonUnicastPacketsReceived,
            PacketsSent: statistics.UnicastPacketsSent + statistics.NonUnicastPacketsSent,
            ReceiveErrors: statistics.IncomingPacketsWithErrors,
            SendErrors: statistics.OutgoingPacketsWithErrors,
            ReceiveDiscards: statistics.IncomingPacketsDiscarded,
            SendDiscards: statistics.OutgoingPacketsDiscarded);
    }

    // ── Address settings ─────────────────────────────────────────────────────────────────────

    public static CheckResult CheckAddressSettings()
    {
        const string techCommand = "Get-NetIPConfiguration; Get-NetIPInterface -AddressFamily IPv4 | Select-Object InterfaceAlias, Dhcp; Get-DnsClientServerAddress -AddressFamily IPv4";
        try
        {
            var settings = ReadAddressSettings(ActiveAdapter.Find());
            return AddressRules.JudgeSettings(settings) with
            {
                TechCommand = techCommand,
                TechDetail = AddressRules.DescribeSettings(settings),
                Tables = AddressRules.BuildSettingsTables(settings),
            };
        }
        catch (Exception exception) when (exception is NetworkInformationException or SecurityException or UnauthorizedAccessException or IOException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read how this PC's address is set up.", techCommand, DescribeException(exception));
        }
    }

    private static AddressSettings? ReadAddressSettings(NetworkInterface? adapter)
    {
        if (adapter is null) return null;

        var ipv4 = adapter.GetIPProperties().UnicastAddresses.FirstOrDefault(unicast => unicast.Address.AddressFamily == AddressFamily.InterNetwork);
        return new AddressSettings(
            AdapterName: adapter.Name,
            Address: ipv4?.Address.ToString(),
            SubnetMask: ipv4?.IPv4Mask?.ToString(),
            Gateway: ActiveAdapter.FindIPv4Gateway(adapter)?.ToString(),
            UsesDhcp: adapter.GetIPProperties().GetIPv4Properties().IsDhcpEnabled,
            ManualDnsServers: ReadManualDnsServers(adapter.Id));
    }

    /// <summary>The DNS servers typed in for an adapter. Windows leaves the value empty when they come from the router.</summary>
    private static IReadOnlyList<string> ReadManualDnsServers(string adapterId)
    {
        using var key = NativeRegistry.LocalMachine.OpenSubKey($@"{TcpipInterfacesKey}\{adapterId}");
        return AddressRules.ParseNameServers(key?.GetValue("NameServer") as string);
    }

    // ── IPv6 ─────────────────────────────────────────────────────────────────────────────────

    public static CheckResult CheckIpv6()
    {
        const string techCommand = "Get-NetIPAddress -AddressFamily IPv6; Test-NetConnection 2606:4700:4700::1111 -Port 443";
        try
        {
            var hasGlobalAddress = ActiveAdapter.Find()?.GetIPProperties().UnicastAddresses.Any(unicast => AddressRules.IsGlobalIPv6(unicast.Address)) == true;
            var reachability = hasGlobalAddress ? TestIpv6Connection() : Ipv6Reachability.NotTested;
            var facts = new Ipv6Facts(hasGlobalAddress, reachability);
            var techDetail = hasGlobalAddress ? $"Global IPv6 address present. Connect to {Ipv6TestAddress} port {Ipv6TestPort}: {reachability}." : "No global IPv6 address on the active adapter.";
            return AddressRules.JudgeIpv6(facts) with { TechCommand = techCommand, TechDetail = techDetail };
        }
        catch (NetworkInformationException exception)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't check IPv6.", techCommand, DescribeException(exception));
        }
    }

    private static Ipv6Reachability TestIpv6Connection()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp);
            using var timeout = new CancellationTokenSource(Ipv6ConnectTimeout);
            socket.ConnectAsync(new IPEndPoint(Ipv6TestAddress, Ipv6TestPort), timeout.Token).AsTask().GetAwaiter().GetResult();
            return Ipv6Reachability.Connected;
        }
        catch (Exception exception) when (exception is SocketException or OperationCanceledException)
        {
            return Ipv6Reachability.Failed;
        }
    }

    // ── What Windows says ────────────────────────────────────────────────────────────────────

    public static CheckResult CheckConnectionProfile()
    {
        const string techCommand = "Get-NetConnectionProfile | Select-Object InterfaceAlias, NetworkCategory, IPv4Connectivity, IPv6Connectivity";
        const string script =
            "$profiles=@(Get-NetConnectionProfile | ForEach-Object { [pscustomobject]@{ Adapter=[string]$_.InterfaceAlias; Category=[string]$_.NetworkCategory; IPv4=[string]$_.IPv4Connectivity; IPv6=[string]$_.IPv6Connectivity } }); " +
            "ConvertTo-Json -InputObject $profiles -Compress";

        var query = PowerShellRunner.Run(script, ProfileQueryTimeout);
        if (!query.Succeeded || query.Output.Length == 0)
            return new CheckResult(CheckStatus.NotChecked, "Couldn't ask Windows what it thinks of this connection.", techCommand,
                query.TimedOut ? "Timed out reading the connection profile." : $"Get-NetConnectionProfile failed: {query.Error.Split('\n', 2)[0].Trim()}");

        try
        {
            var profiles = ConnectionStateRules.ParseProfiles(query.Output);
            return ConnectionStateRules.JudgeProfiles(profiles) with
            {
                TechCommand = techCommand,
                TechDetail = ConnectionStateRules.DescribeProfiles(profiles),
                Tables = ConnectionStateRules.BuildProfileTables(profiles),
            };
        }
        catch (System.Text.Json.JsonException exception)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read what Windows says about this connection.", techCommand, DescribeException(exception));
        }
    }

    // ── Drivers ──────────────────────────────────────────────────────────────────────────────

    /// <summary>Every network adapter that is real hardware, with its driver. Virtual adapters Windows adds are left out.</summary>
    private static List<PhysicalAdapter> ReadPhysicalAdapters()
    {
        var adapters = new List<PhysicalAdapter>();
        using var adapterSearcher = new ManagementObjectSearcher(
            "SELECT NetConnectionID, Name, PNPDeviceID, ConfigManagerErrorCode FROM Win32_NetworkAdapter WHERE PhysicalAdapter = TRUE");

        foreach (ManagementObject adapter in adapterSearcher.Get())
        {
            using (adapter)
            {
                var name = adapter["Name"] as string ?? "Network adapter";
                var pnpDeviceId = adapter["PNPDeviceID"] as string ?? string.Empty;
                if (!NetworkDriverRules.IsPhysicalHardware(name, pnpDeviceId)) continue;

                var problemCode = adapter["ConfigManagerErrorCode"] is uint code ? (int)code : 0;
                var driver = ReadDriver(name, pnpDeviceId, problemCode);
                adapters.Add(new PhysicalAdapter(adapter["NetConnectionID"] as string ?? string.Empty, pnpDeviceId, driver));
            }
        }
        return adapters;
    }

    private static NetworkAdapterDriver ReadDriver(string name, string pnpDeviceId, int problemCode)
    {
        using var driverSearcher = new ManagementObjectSearcher(
            $"SELECT DriverDate, DriverVersion, DriverProviderName FROM Win32_PnPSignedDriver WHERE DeviceID = '{EscapeWql(pnpDeviceId)}'");
        using var driver = driverSearcher.Get().Cast<ManagementObject>().FirstOrDefault();

        DateTime? date = driver?["DriverDate"] is string dateText ? ManagementDateTimeConverter.ToDateTime(dateText) : null;
        return new NetworkAdapterDriver(name, driver?["DriverProviderName"] as string ?? string.Empty, driver?["DriverVersion"] as string ?? string.Empty, date, problemCode);
    }

    /// <summary>WQL treats backslash and quote as escapes; PNP device ids contain backslashes (PCI\VEN_...).</summary>
    private static string EscapeWql(string value) => value.Replace("\\", "\\\\").Replace("'", "\\'");

    /// <summary>The drivers of all the PC's real network adapters. Used where the question is "is any adapter broken or out of date?".</summary>
    public static CheckResult CheckNetworkDrivers()
    {
        const string techCommand = "Get-CimInstance Win32_NetworkAdapter -Filter 'PhysicalAdapter=TRUE'; Get-CimInstance Win32_PnPSignedDriver | Where-Object DeviceID -eq <adapter PNPDeviceID>";
        try
        {
            var drivers = ReadPhysicalAdapters().Select(adapter => adapter.Driver).ToList();
            return DescribeDriverResult(drivers, techCommand);
        }
        catch (ManagementException exception)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the network drivers on this system.", techCommand, DescribeException(exception));
        }
    }

    /// <summary>The Wi-Fi adapter's driver. Says so when the PC has no Wi-Fi adapter.</summary>
    public static CheckResult CheckWifiDriver()
    {
        const string techCommand = "Get-CimInstance Win32_PnPSignedDriver | Where-Object DeviceID -eq <Wi-Fi adapter PNPDeviceID>";
        try
        {
            var wifiNames = ReadAdapters().Where(adapter => adapter.Kind == AdapterKind.WiFi).Select(adapter => adapter.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (wifiNames.Count == 0)
                return new CheckResult(CheckStatus.Pass, "No Wi-Fi adapter found on this system - nothing to check here.", techCommand, "No Wi-Fi interface present.");

            var drivers = ReadPhysicalAdapters().Where(adapter => wifiNames.Contains(adapter.ConnectionName)).Select(adapter => adapter.Driver).ToList();
            return DescribeDriverResult(drivers, techCommand);
        }
        catch (Exception exception) when (exception is ManagementException or NetworkInformationException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the Wi-Fi driver's date on this system.", techCommand, DescribeException(exception));
        }
    }

    private static CheckResult DescribeDriverResult(IReadOnlyList<NetworkAdapterDriver> drivers, string techCommand) =>
        NetworkDriverRules.Judge(drivers, DateTime.Now) with
        {
            TechCommand = techCommand,
            TechDetail = NetworkDriverRules.DescribeDrivers(drivers),
            Tables = NetworkDriverRules.BuildTables(drivers, DateTime.Now),
        };

    /// <summary>Whether Windows may switch the Wi-Fi adapter off to save power (the adapter's own setting, not the power plan's).</summary>
    public static CheckResult CheckWifiAdapterPower() => WifiDiagnosticsService.SoftenOnCable(JudgeWifiAdapterPower());

    private static CheckResult JudgeWifiAdapterPower()
    {
        const string techCommand = "Get-NetAdapterPowerManagement | Select-Object Name, AllowComputerToTurnOffDevice";
        try
        {
            var wifiNames = ReadAdapters().Where(adapter => adapter.Kind == AdapterKind.WiFi).Select(adapter => adapter.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (wifiNames.Count == 0)
                return new CheckResult(CheckStatus.Pass, "No Wi-Fi adapter found on this system - nothing to check here.", techCommand, "No Wi-Fi interface present.");

            var settings = ReadPowerSettings(ReadPhysicalAdapters().Where(adapter => wifiNames.Contains(adapter.ConnectionName)).ToList());
            var techDetail = settings.Count == 0 ? "No MSPower_DeviceEnable entry for the Wi-Fi adapter." : string.Join("; ", settings.Select(setting => $"{setting.AdapterName}: AllowComputerToTurnOffDevice = {setting.AllowsPowerOff}"));
            return NetworkDriverRules.JudgePower(settings) with { TechCommand = techCommand, TechDetail = techDetail };
        }
        catch (Exception exception) when (exception is ManagementException or NetworkInformationException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the Wi-Fi adapter's power setting.", techCommand, DescribeException(exception));
        }
    }

    private static List<AdapterPowerSetting> ReadPowerSettings(IReadOnlyList<PhysicalAdapter> adapters)
    {
        var settings = new List<AdapterPowerSetting>();
        using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, Enable FROM MSPower_DeviceEnable");
        foreach (ManagementObject entry in searcher.Get())
        {
            using (entry)
            {
                if (entry["InstanceName"] is not string instance || entry["Enable"] is not bool enabled) continue;

                var match = adapters.FirstOrDefault(adapter => instance.StartsWith(adapter.PnpDeviceId, StringComparison.OrdinalIgnoreCase));
                if (match is not null) settings.Add(new AdapterPowerSetting(match.Driver.AdapterName, enabled));
            }
        }
        return settings;
    }
}
