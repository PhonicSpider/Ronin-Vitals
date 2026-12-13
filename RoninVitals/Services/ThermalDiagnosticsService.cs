using System.Diagnostics.Eventing.Reader;
using System.Management;
using System.Text.RegularExpressions;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>Read-only heat and power checks. Windows only exposes motherboard thermal zones, never the CPU core temperature (that needs a kernel driver).</summary>
public static partial class ThermalDiagnosticsService
{
    private const string ThermalZoneQuery = "SELECT Name, HighPrecisionTemperature, PercentPassiveLimit, ThrottleReasons FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation";
    private const long MillisecondsPerDay = 86_400_000;

    private static List<ThermalSensorReading> ReadThermalZones()
    {
        using var searcher = new ManagementObjectSearcher(ThermalZoneQuery);
        var zones = new List<ThermalSensorReading>();
        foreach (ManagementBaseObject zone in searcher.Get())
        {
            using (zone)
            {
                zones.Add(new ThermalSensorReading(
                    Name: zone["Name"]?.ToString() ?? "thermal zone",
                    Celsius: ThermalRules.TenthsOfKelvinToCelsius(Convert.ToDouble(zone["HighPrecisionTemperature"] ?? 0)),
                    PassiveLimitPercent: Convert.ToUInt32(zone["PercentPassiveLimit"] ?? 100u),
                    ThrottleReasons: Convert.ToUInt32(zone["ThrottleReasons"] ?? 0u)));
            }
        }
        return zones;
    }

    private static bool IsVirtualMachine()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Manufacturer, Model FROM Win32_ComputerSystem");
            foreach (ManagementBaseObject system in searcher.Get())
            {
                using (system)
                    return VirtualMachineRules.IsVirtualMachine(system["Manufacturer"]?.ToString(), system["Model"]?.ToString());
            }
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException)
        {
            // Not knowing is the same as "physical": the original warning then shows.
        }

        return false;
    }

    public static CheckResult CheckTemperature()
    {
        const string techCommand = "Get-CimInstance Win32_PerfFormattedData_Counters_ThermalZoneInformation | Select Name,HighPrecisionTemperature";
        try
        {
            var zones = ReadThermalZones().Where(zone => zone.Celsius > -50 && zone.Celsius < 150).ToList();
            if (zones.Count == 0 && IsVirtualMachine())
                return new CheckResult(CheckStatus.Pass, "This is a virtual machine, so it has no temperature sensors of its own. Heat is a matter for the physical host it runs on.", techCommand, "No thermal zones returned; the model reports a virtual machine.");

            if (zones.Count == 0)
                return new CheckResult(CheckStatus.Warn, "This PC doesn't share any temperature readings with Windows. A tool such as HWiNFO can read the CPU temperature directly.", techCommand, "No thermal zones returned.");

            var hottest = zones.MaxBy(zone => zone.Celsius)!;
            var detail = string.Join("; ", zones.Select(zone => $"{zone.Name}: {zone.Celsius:0.0} °C"));
            return ThermalRules.JudgeTemperature(hottest.Celsius) with { TechCommand = techCommand, TechDetail = detail, Tables = ThermalRules.BuildSensorTables(zones) };
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read this PC's temperature sensors.", techCommand, CheckText.DescribeException(exception));
        }
    }

    /// <summary>Combines Windows' live throttle flags with its record of the firmware slowing the CPU (Kernel-Processor-Power event 37).</summary>
    public static CheckResult CheckThermalThrottling()
    {
        const string techCommand = "Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-Kernel-Processor-Power';Id=37}";
        var query = $"*[System[Provider[@Name='Microsoft-Windows-Kernel-Processor-Power'] and EventID=37 and TimeCreated[timediff(@SystemTime) <= {ThermalRules.RecentThrottleDays * MillisecondsPerDay}]]]";
        try
        {
            var zones = ReadThermalZones();
            var throttlingNow = zones.Any(zone => zone.PassiveLimitPercent < 100 || zone.ThrottleReasons != 0);
            var limitEvents = EventLogDiagnosticsService.ReadEvents("System", query);

            var zoneDetail = zones.Count == 0
                ? "No thermal zones reported"
                : string.Join(", ", zones.Select(zone => $"{zone.Name} passive limit {zone.PassiveLimitPercent}%, throttle reasons {zone.ThrottleReasons}"));
            var detail = $"{zoneDetail}. Firmware speed-limit events (ID 37) in {ThermalRules.RecentThrottleDays} days: {limitEvents.Count}.";
            return ThermalRules.JudgeThrottling(throttlingNow, limitEvents.Count) with
            {
                TechCommand = techCommand,
                TechDetail = detail,
                Tables = ThermalRules.BuildSlowdownTables(limitEvents.Select(logged => logged.Time).ToList()),
            };
        }
        catch (Exception exception) when (exception is ManagementException or EventLogException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't check whether the CPU is being slowed down.", techCommand, CheckText.DescribeException(exception));
        }
    }

    public static CheckResult CheckFans()
    {
        const string techCommand = "Get-CimInstance Win32_Fan | Select Name,Status,ActiveCooling";
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, Status FROM Win32_Fan");
            var statuses = new List<string>();
            foreach (ManagementBaseObject fan in searcher.Get())
            {
                using (fan) statuses.Add(fan["Status"]?.ToString() ?? "Unknown");
            }

            var problems = statuses.Count(status => !status.Equals("OK", StringComparison.OrdinalIgnoreCase) && !status.Equals("Unknown", StringComparison.OrdinalIgnoreCase));
            var detail = statuses.Count == 0 ? "Win32_Fan returned no devices." : $"Statuses: {string.Join(", ", statuses)}.";
            return ThermalRules.JudgeFans(statuses.Count, problems) with { TechCommand = techCommand, TechDetail = detail, Tables = ReadHardwareTables() };
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the fan list from Windows.", techCommand, CheckText.DescribeException(exception));
        }
    }

    /// <summary>The processor, graphics cards and kind of PC, so the report says what is being cooled. Empty if Windows won't say.</summary>
    private static IReadOnlyList<ReportTable> ReadHardwareTables()
    {
        try
        {
            using var processors = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor");
            using var processor = processors.Get().Cast<ManagementBaseObject>().FirstOrDefault();
            using var cards = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
            var graphics = cards.Get().Cast<ManagementBaseObject>().Select(card => { using (card) return card["Name"]?.ToString(); }).OfType<string>().ToList();
            using var enclosures = new ManagementObjectSearcher("SELECT ChassisTypes FROM Win32_SystemEnclosure");
            using var enclosure = enclosures.Get().Cast<ManagementBaseObject>().FirstOrDefault();
            var chassisTypes = (enclosure?["ChassisTypes"] as ushort[] ?? []).Select(type => (int)type).ToList();

            if (processor is null) return [];
            return ThermalRules.BuildHardwareTables(new PcHardware(
                Processor: processor["Name"]?.ToString()?.Trim() ?? "Unknown processor",
                PhysicalCores: Convert.ToInt32(processor["NumberOfCores"] ?? 0),
                LogicalProcessors: Convert.ToInt32(processor["NumberOfLogicalProcessors"] ?? 0),
                GraphicsCards: graphics,
                Chassis: ThermalRules.DescribeChassis(chassisTypes)));
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public static CheckResult CheckPowerPlanForHeat() => CheckPowerPlan(ThermalRules.JudgePlanForHeat);

    public static CheckResult CheckPowerPlanForSpeed() => CheckPowerPlan(ThermalRules.JudgePlanForSpeed);

    private static CheckResult CheckPowerPlan(Func<PowerPlan, CheckResult> judge)
    {
        const string techCommand = "powercfg /getactivescheme";
        var run = ProcessRunner.Run("powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10));
        var match = PlanGuidPattern().Match(run.Output);
        if (!run.Succeeded || !match.Success)
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read your power plan.", techCommand, string.IsNullOrEmpty(run.Error) ? run.Output : run.Error);

        var plan = ThermalRules.IdentifyPowerPlan(match.Value);
        return judge(plan) with { TechCommand = techCommand, TechDetail = run.Output };
    }

    [GeneratedRegex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex PlanGuidPattern();
}
