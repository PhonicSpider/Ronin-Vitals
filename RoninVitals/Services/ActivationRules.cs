using System.Globalization;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>What Windows' licensing says about this PC. <paramref name="GraceMinutes"/> is the time left before it stops working normally.</summary>
public sealed record ActivationState(int LicenseStatus, string ProductName, string KeyChannel, long GraceMinutes);

/// <summary>
/// Judges whether Windows is activated. An unactivated Windows locks personalisation, shows a watermark and eventually nags or limits
/// features, which can read as "settings won't change". Pure, so it can be tested with sample licensing data.
/// </summary>
public static class ActivationRules
{
    private const int Unlicensed = 0;
    private const int Licensed = 1;
    private const int OutOfBoxGrace = 2;
    private const int OutOfToleranceGrace = 3;
    private const int NonGenuineGrace = 4;
    private const int Notification = 5;
    private const int ExtendedGrace = 6;
    private const int MinutesPerDay = 1440;

    public static CheckResult Judge(ActivationState? state)
    {
        if (state is null)
            return new CheckResult(CheckStatus.NotChecked, "Couldn't find Windows' licence information, so activation couldn't be checked.");

        return state.LicenseStatus switch
        {
            Licensed => new CheckResult(CheckStatus.Pass, $"Windows is activated ({DescribeChannel(state.KeyChannel)})."),
            OutOfBoxGrace or OutOfToleranceGrace or ExtendedGrace => new CheckResult(CheckStatus.Warn,
                $"Windows isn't activated yet, and has {DescribeGrace(state.GraceMinutes)} left before it starts limiting what you can do. Activate it in Settings > System > Activation."),
            NonGenuineGrace => new CheckResult(CheckStatus.Bad, "Windows reports this copy isn't genuine. Personalisation and some updates can be locked until it's activated with a valid licence."),
            Unlicensed or Notification => new CheckResult(CheckStatus.Bad, "Windows isn't activated. Personalisation settings are locked and a watermark appears until it is. Activate it in Settings > System > Activation."),
            _ => new CheckResult(CheckStatus.Warn, "Windows gave an activation answer Vitals doesn't recognise."),
        };
    }

    public static string Describe(ActivationState? state) =>
        state is null
            ? "No Windows licence record was returned."
            : $"{state.ProductName}; status {state.LicenseStatus} ({DescribeStatus(state.LicenseStatus)}); key channel {Fallback(state.KeyChannel)}; grace {state.GraceMinutes} minutes.";

    public static IReadOnlyList<ReportTable> BuildTables(ActivationState? state)
    {
        if (state is null) return [];

        var activated = state.LicenseStatus == Licensed;
        var rows = new List<ReportRow>
        {
            new(["Edition", Fallback(state.ProductName)]),
            new(["Activation", DescribeStatus(state.LicenseStatus)], activated ? ReportRowEmphasis.Normal : ReportRowEmphasis.Notable),
            new(["Licence type", DescribeChannel(state.KeyChannel)]),
        };
        if (!activated && state.GraceMinutes > 0)
            rows.Add(new ReportRow(["Time left before limits", DescribeGrace(state.GraceMinutes)], ReportRowEmphasis.Notable));

        return [new ReportTable("Windows activation", ["Item", "Value"], rows)];
    }

    /// <summary>Plain words for how the licence was supplied: with the PC, by an organisation, or bought separately.</summary>
    public static string DescribeChannel(string keyChannel)
    {
        if (string.IsNullOrWhiteSpace(keyChannel)) return "licence type not reported";
        if (keyChannel.StartsWith("OEM", StringComparison.OrdinalIgnoreCase)) return "licence supplied with the PC";
        if (keyChannel.StartsWith("Retail", StringComparison.OrdinalIgnoreCase)) return "bought separately";
        if (keyChannel.StartsWith("Volume", StringComparison.OrdinalIgnoreCase)) return "company or school licence";
        return keyChannel;
    }

    private static string DescribeStatus(int status) => status switch
    {
        Licensed => "Activated",
        Unlicensed => "Not activated",
        OutOfBoxGrace => "Not activated yet (grace period)",
        OutOfToleranceGrace => "Not activated (grace period)",
        NonGenuineGrace => "Not genuine",
        Notification => "Not activated (reminders on)",
        ExtendedGrace => "Not activated (extended grace period)",
        _ => $"Unknown ({status.ToString(CultureInfo.InvariantCulture)})",
    };

    private static string DescribeGrace(long minutes)
    {
        var days = minutes / MinutesPerDay;
        return days >= 1 ? $"{days} {CheckText.Plural((int)days, "day", "days")}" : "less than a day";
    }

    private static string Fallback(string value) => string.IsNullOrWhiteSpace(value) ? "not reported" : value;
}
