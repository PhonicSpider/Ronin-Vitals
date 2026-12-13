using System.Globalization;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// What the battery reports about itself, in milliwatt-hours, added up across batteries. A figure the battery doesn't report is null.
/// </summary>
public sealed record BatteryReading(long? DesignCapacityMilliwattHours, long? FullChargeCapacityMilliwattHours, int? ChargeCycles, int? ChargePercent);

/// <summary>
/// Judges how much of its original capacity a battery still holds, with no machine access so it can be tested with sample data.
/// A battery loses capacity with every charge, so an old one lasts far less than a new one however well the PC is set up.
/// </summary>
public static class BatteryRules
{
    /// <summary>Below this share of its original capacity the battery noticeably runs out sooner.</summary>
    public const int WarnBelowPercent = 70;

    /// <summary>Below this the battery holds under half of what it did new, and a replacement is the real fix.</summary>
    public const int BadBelowPercent = 50;

    /// <summary>
    /// The share of its original capacity the battery still holds, or null when the battery doesn't report both figures. Some firmware
    /// reports a full charge of 0 (not a real reading) or a little over the design figure (a calibration quirk), so zero counts as
    /// "not reported" and the share never goes above 100.
    /// </summary>
    public static double? HealthPercent(BatteryReading reading) =>
        reading is { DesignCapacityMilliwattHours: > 0, FullChargeCapacityMilliwattHours: > 0 and var full }
            ? Math.Min(100.0, full * 100.0 / reading.DesignCapacityMilliwattHours.Value)
            : null;

    public static CheckResult Judge(BatteryReading reading)
    {
        if (HealthPercent(reading) is not { } health)
            return new CheckResult(CheckStatus.NotChecked, "This PC has a battery, but Windows doesn't say how much it can hold, so its wear can't be checked.");

        var held = $"{health:0}% of the charge it held when new ({DescribeWattHours(reading.FullChargeCapacityMilliwattHours)} of {DescribeWattHours(reading.DesignCapacityMilliwattHours)})";
        if (health < BadBelowPercent)
            return new CheckResult(CheckStatus.Bad, $"The battery now holds only {held}, so it runs out far sooner than it used to. Replacing it is the real fix.");
        if (health < WarnBelowPercent)
            return new CheckResult(CheckStatus.Warn, $"The battery now holds {held}, so it runs out noticeably sooner than it used to.");
        return new CheckResult(CheckStatus.Pass, $"The battery still holds {held}.");
    }

    public static IReadOnlyList<ReportTable> BuildTables(BatteryReading reading)
    {
        var health = HealthPercent(reading);
        var rows = new List<ReportRow>
        {
            new(["Held when new", DescribeWattHours(reading.DesignCapacityMilliwattHours)]),
            new(["Holds now (fully charged)", DescribeWattHours(reading.FullChargeCapacityMilliwattHours)]),
            new(["Health", health is { } percent ? $"{percent:0}%" : "Not reported"],
                health < WarnBelowPercent ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal),
            new(["Charge cycles", reading.ChargeCycles is > 0 ? reading.ChargeCycles.Value.ToString(CultureInfo.InvariantCulture) : "Not reported"]),
            new(["Charge right now", reading.ChargePercent is { } charge ? $"{charge}%" : "Not reported"]),
        };

        return [new ReportTable("Battery", ["", "Reading"], rows,
            Note: "A battery wears a little with every full charge. Health is how much it holds now compared with when it was new.")];
    }

    public static string DescribeWattHours(long? milliwattHours) =>
        milliwattHours is > 0 ? $"{milliwattHours.Value / 1000.0:0.#} Wh" : "Not reported";
}
