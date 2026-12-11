using System.Globalization;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>When Windows last looked for updates and when it last installed one. Null means Windows has no record of it.</summary>
public sealed record UpdateRecency(DateTime? LastCheck, DateTime? LastInstall);

/// <summary>
/// Judges how recently this PC checked for and installed updates. Windows ships security fixes monthly, so a long gap since the
/// last install means fixes are being missed even if nothing looks wrong. Pure, so it can be tested with sample dates.
/// </summary>
public static class UpdateRecencyRules
{
    public const int WarnDaysSinceCheck = 14;
    public const int WarnDaysSinceInstall = 60;
    public const int BadDaysSinceInstall = 120;

    /// <summary>The Windows Update COM object returns a date in 1899 for something that never happened.</summary>
    private const int EarliestRealYear = 2000;

    /// <summary>
    /// Reads the "yyyy-MM-ddTHH:mm:ss" text the check script prints, or null for a blank or never-happened date. Windows Update records
    /// these in UTC, so the date comes back marked as UTC; convert it with ToLocalTime before comparing it with the local clock.
    /// </summary>
    public static DateTime? ParseUtcDate(string text) =>
        DateTime.TryParseExact(text.Trim(), "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && date.Year >= EarliestRealYear
            ? DateTime.SpecifyKind(date, DateTimeKind.Utc)
            : null;

    public static CheckResult Judge(UpdateRecency recency, DateTime now)
    {
        if (recency.LastInstall is null)
            return new CheckResult(CheckStatus.Warn, "Windows has no record of ever installing an update on this PC. Check for updates in Settings.");

        var installAge = (now - recency.LastInstall.Value).TotalDays;
        var installText = $"The last update installed {DescribeAge(installAge)} ago";

        if (installAge >= BadDaysSinceInstall)
            return new CheckResult(CheckStatus.Bad, $"{installText}. Windows ships security fixes monthly, so this PC is missing several. Check for updates in Settings.");

        if (installAge >= WarnDaysSinceInstall)
            return new CheckResult(CheckStatus.Warn, $"{installText}. Windows ships security fixes monthly, so one or two may be missing. Check for updates in Settings.");

        if (recency.LastCheck is { } lastCheck && (now - lastCheck).TotalDays >= WarnDaysSinceCheck)
            return new CheckResult(CheckStatus.Warn, $"{installText}, but Windows hasn't checked for new ones for {DescribeAge((now - lastCheck).TotalDays)}. Check for updates in Settings.");

        return new CheckResult(CheckStatus.Pass, $"{installText}, and Windows checked for new ones {(recency.LastCheck is null ? "recently" : $"{DescribeAge((now - recency.LastCheck.Value).TotalDays)} ago")}.");
    }

    public static string Describe(UpdateRecency recency) =>
        $"Last successful check: {Format(recency.LastCheck)}. Last successful install: {Format(recency.LastInstall)}.";

    public static IReadOnlyList<ReportTable> BuildTables(UpdateRecency recency, DateTime now)
    {
        var rows = new List<ReportRow>
        {
            BuildRow("Windows last checked for updates", recency.LastCheck, now, WarnDaysSinceCheck),
            BuildRow("Windows last installed an update", recency.LastInstall, now, WarnDaysSinceInstall),
        };
        return [new ReportTable("Update history", ["Event", "When", "How long ago"], rows,
            Note: "Both come from Windows Update's own record of its last successful check and install.")];
    }

    private static ReportRow BuildRow(string label, DateTime? when, DateTime now, int warnDays)
    {
        if (when is null) return new ReportRow([label, "No record", "-"], ReportRowEmphasis.Notable);

        var age = (now - when.Value).TotalDays;
        return new ReportRow([label, Format(when), DescribeAge(age)], age >= warnDays ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal);
    }

    private static string Format(DateTime? when) =>
        when?.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture) ?? "never";

    private static string DescribeAge(double days) => days switch
    {
        < 1 => "less than a day",
        < 2 => "1 day",
        < 60 => $"{days:0} days",
        _ => $"{days / 30.4:0} months",
    };
}
