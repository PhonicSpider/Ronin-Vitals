using RoninVitals.Models;

namespace RoninVitals.Services;

public enum PowerPlan { PowerSaver, Balanced, HighPerformance, Ultimate, Other }

/// <summary>One thermal zone Windows reports (usually on the motherboard), with any speed limit it is applying to the CPU.</summary>
public sealed record ThermalSensorReading(string Name, double Celsius, uint PassiveLimitPercent, uint ThrottleReasons);

/// <summary>The parts of this PC that make heat, for the report's description of what is being cooled.</summary>
public sealed record PcHardware(string Processor, int PhysicalCores, int LogicalProcessors, IReadOnlyList<string> GraphicsCards, string Chassis);

/// <summary>Heat, throttling and power-plan judgments, kept apart from the code that reads the sensors.</summary>
public static class ThermalRules
{
    public const double WarmCelsius = 70;
    public const double HotCelsius = 85;
    public const int RecentThrottleDays = 7;

    private static readonly Dictionary<string, PowerPlan> KnownPlans = new(StringComparer.OrdinalIgnoreCase)
    {
        ["a1841308-3541-4fab-bc81-f71556f20b4a"] = PowerPlan.PowerSaver,
        ["381b4222-f694-41f0-9685-ff5bb260df2e"] = PowerPlan.Balanced,
        ["8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"] = PowerPlan.HighPerformance,
        ["e9a42b02-d5df-448d-aa00-03f14749eb61"] = PowerPlan.Ultimate,
    };

    public static PowerPlan IdentifyPowerPlan(string planGuid) =>
        KnownPlans.GetValueOrDefault(planGuid.Trim(), PowerPlan.Other);

    /// <summary>Kelvin to Celsius. Windows reports thermal zones in tenths of a kelvin.</summary>
    public static double TenthsOfKelvinToCelsius(double tenthsOfKelvin) => tenthsOfKelvin / 10.0 - 273.15;

    public static CheckResult JudgeTemperature(double hottestCelsius)
    {
        const string caveat = " This is the hottest sensor Windows can see (usually on the motherboard), not the CPU core itself.";
        var reading = $"{hottestCelsius:0} °C";
        if (hottestCelsius >= HotCelsius) return new CheckResult(CheckStatus.Bad, $"Running very hot: {reading}.{caveat}");
        if (hottestCelsius >= WarmCelsius) return new CheckResult(CheckStatus.Warn, $"Running warm: {reading}.{caveat}");
        return new CheckResult(CheckStatus.Pass, $"Temperature looks fine: {reading}.{caveat}");
    }

    /// <summary>Every sensor Windows shares, hottest first, and any speed limit it is applying.</summary>
    public static IReadOnlyList<ReportTable> BuildSensorTables(IReadOnlyList<ThermalSensorReading> sensors)
    {
        if (sensors.Count == 0) return [];

        var rows = sensors
            .OrderByDescending(sensor => sensor.Celsius)
            .Select(sensor => new ReportRow(
                [sensor.Name, $"{sensor.Celsius:0} °C", sensor.PassiveLimitPercent < 100 ? $"CPU held to {sensor.PassiveLimitPercent}% of full speed" : "No limit"],
                sensor.Celsius >= WarmCelsius || sensor.PassiveLimitPercent < 100 ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal))
            .ToList();

        return [new ReportTable("Temperature sensors Windows can see", ["Sensor", "Temperature", "Speed limit"], rows,
            Note: "These are motherboard sensors. The CPU's own core temperature isn't shared with Windows; a tool such as HWiNFO reads it directly.")];
    }

    /// <summary>When the firmware slowed the CPU, newest first.</summary>
    public static IReadOnlyList<ReportTable> BuildSlowdownTables(IReadOnlyList<DateTime> times) =>
        times.Count == 0
            ? []
            : [new ReportTable($"Times the CPU was slowed in the last {RecentThrottleDays} days", ["When"],
                times.OrderByDescending(time => time).Select(time => new ReportRow([time.ToString("d MMM yyyy, HH:mm", System.Globalization.CultureInfo.InvariantCulture)])).ToList())];

    /// <summary>Windows' chassis codes (SMBIOS), grouped into the kinds of PC that matter for cooling.</summary>
    public static string DescribeChassis(IReadOnlyList<int> chassisTypes)
    {
        if (chassisTypes.Count == 0) return "Not reported";
        return chassisTypes[0] switch
        {
            3 or 4 or 5 or 6 or 7 or 15 or 16 => "Desktop or tower",
            8 or 9 or 10 or 14 or 30 or 31 or 32 => "Laptop, notebook or tablet",
            13 => "All-in-one",
            34 or 35 or 36 => "Mini PC",
            _ => "Other",
        };
    }

    public static IReadOnlyList<ReportTable> BuildHardwareTables(PcHardware hardware) =>
    [
        new ReportTable("What this PC has to keep cool", ["Part", "Details"],
        [
            new ReportRow(["Type of PC", hardware.Chassis]),
            new ReportRow(["Processor", $"{hardware.Processor} ({hardware.PhysicalCores} cores, {hardware.LogicalProcessors} threads)"]),
            new ReportRow(["Graphics", hardware.GraphicsCards.Count == 0 ? "Not reported" : string.Join("; ", hardware.GraphicsCards)]),
        ]),
    ];

    public static CheckResult JudgeThrottling(bool throttlingNow, int firmwareLimitEvents)
    {
        if (throttlingNow)
            return new CheckResult(CheckStatus.Bad, "The CPU is being slowed down right now to keep it cool or within its power limit.");

        if (firmwareLimitEvents > 0)
            return new CheckResult(CheckStatus.Warn,
                $"Windows logged {firmwareLimitEvents} {CheckText.Plural(firmwareLimitEvents, "time", "times")} in the last {RecentThrottleDays} days that the PC's firmware slowed the CPU down (usually heat or a power limit).");

        return new CheckResult(CheckStatus.Pass, $"The CPU isn't being slowed down, and Windows hasn't logged any slowdowns in the last {RecentThrottleDays} days.");
    }

    public static CheckResult JudgeFans(int coolingDevices, int devicesReportingProblems)
    {
        const string limits = " Windows can't read fan speed or tell whether a fan is clogged with dust, so listen for loud or grinding fans.";
        if (devicesReportingProblems > 0)
            return new CheckResult(CheckStatus.Warn, $"{devicesReportingProblems} of {coolingDevices} cooling {CheckText.Plural(coolingDevices, "device reports", "devices report")} a problem.");

        return coolingDevices == 0
            ? new CheckResult(CheckStatus.Pass, "Windows doesn't list any fans on this PC (the motherboard usually controls them directly)." + limits)
            : new CheckResult(CheckStatus.Pass, $"Windows lists {coolingDevices} cooling {CheckText.Plural(coolingDevices, "device", "devices")} and none report a problem." + limits);
    }

    /// <summary>For "feels slow": Power saver holds the CPU back on purpose.</summary>
    public static CheckResult JudgePlanForSpeed(PowerPlan plan) => plan switch
    {
        PowerPlan.PowerSaver => new CheckResult(CheckStatus.Warn, "Your power plan is Power saver, which deliberately slows the PC down to save energy."),
        PowerPlan.Other => new CheckResult(CheckStatus.NotChecked, "You're using a custom power plan; Vitals can't tell how it treats performance."),
        _ => new CheckResult(CheckStatus.Pass, $"Your power plan ({DescribePlan(plan)}) doesn't hold back performance."),
    };

    /// <summary>For "hot or loud": the high-performance plans keep the CPU fast and warm even when idle.</summary>
    public static CheckResult JudgePlanForHeat(PowerPlan plan) => plan switch
    {
        PowerPlan.HighPerformance or PowerPlan.Ultimate => new CheckResult(CheckStatus.Warn, $"Your power plan is {DescribePlan(plan)}, which keeps the CPU running fast and warm even when you're not busy."),
        PowerPlan.Other => new CheckResult(CheckStatus.NotChecked, "You're using a custom power plan; Vitals can't tell how it treats heat."),
        _ => new CheckResult(CheckStatus.Pass, $"Your power plan ({DescribePlan(plan)}) lets the CPU cool down when it's idle."),
    };

    public static string DescribePlan(PowerPlan plan) => plan switch
    {
        PowerPlan.PowerSaver => "Power saver",
        PowerPlan.Balanced => "Balanced",
        PowerPlan.HighPerformance => "High performance",
        PowerPlan.Ultimate => "Ultimate performance",
        _ => "custom",
    };
}
