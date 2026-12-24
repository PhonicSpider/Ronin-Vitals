using System.ComponentModel;
using System.ServiceProcess;
using RoninVitals.Models;

namespace RoninVitals.Services;

public static class ServiceHealthService
{
    private sealed record RequiredService(string Name, string FriendlyName, bool MustBeRunning);

    public static CheckResult CheckSoundServices() => Check("sound",
        new("Audiosrv", "Windows Audio", true),
        new("AudioEndpointBuilder", "Windows Audio Endpoint Builder", true));

    public static CheckResult CheckPrintService() => Check("printing",
        new RequiredService("Spooler", "Print Spooler", true));

    // Bluetooth starts on demand, so only "switched off" is a fault.
    public static CheckResult CheckBluetoothService() => Check("Bluetooth",
        new RequiredService("bthserv", "Bluetooth Support Service", false));

    public static CheckResult CheckNetworkServices() => Check("networking",
        new("Dhcp", "DHCP Client", true),
        new("Dnscache", "DNS Client", true),
        new("nsi", "Network Store Interface", true),
        new("NlaSvc", "Network Location Awareness", false));

    public static CheckResult CheckWifiServices() => Check("Wi-Fi",
        new("WlanSvc", "WLAN AutoConfig", true),
        new("Dhcp", "DHCP Client", true));

    private static CheckResult Check(string area, params RequiredService[] required)
    {
        var techCommand = $"Get-Service {string.Join(",", required.Select(service => service.Name))} | Select Name,Status,StartType";
        try
        {
            var readings = required.Select(Read).ToList();
            var detail = string.Join("; ", readings.Select(reading => $"{reading.Name}: {reading.Status?.ToString() ?? "not installed"} ({reading.StartMode})"));
            return ServiceHealthRules.Judge(area, readings) with { TechCommand = techCommand, TechDetail = detail, Tables = ServiceHealthRules.BuildTables(readings) };
        }
        catch (Win32Exception exception)
        {
            return new CheckResult(CheckStatus.NotChecked, $"Couldn't read the Windows services {area} relies on.", techCommand, CheckText.DescribeException(exception));
        }
    }

    private static ServiceReading Read(RequiredService required)
    {
        try
        {
            using var service = new ServiceController(required.Name);
            return new ServiceReading(required.Name, required.FriendlyName, service.Status, service.StartType, required.MustBeRunning);
        }
        catch (InvalidOperationException)
        {
            return new ServiceReading(required.Name, required.FriendlyName, null, ServiceStartMode.Manual, required.MustBeRunning);
        }
    }
}
