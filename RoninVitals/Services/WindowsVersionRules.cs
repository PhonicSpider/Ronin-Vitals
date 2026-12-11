using System.Globalization;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>A Windows version Microsoft has released, with the dates it stops getting security updates. Dates are to the month.</summary>
public sealed record WindowsRelease(int Build, string Name, DateTime HomeAndProEnds, DateTime BusinessAndEducationEnds);

/// <summary>The Windows version and edition this PC runs.</summary>
public sealed record WindowsVersion(int Build, string DisplayVersion, string EditionId, int PatchLevel);

/// <summary>
/// Judges whether the Windows version on this PC still gets security updates. A version that has reached its end date stops getting them,
/// however many updates Windows Update says are waiting. Pure, so it can be tested with sample versions and dates.
/// </summary>
public static class WindowsVersionRules
{
    public const int WarnDaysBeforeEnd = 120;
    private const int FirstWindows11Build = 22000;

    /// <summary>Releases Vitals knows the end dates of. A build newer than all of these is a newer Windows than this list.</summary>
    private static readonly WindowsRelease[] Releases =
    [
        new(19045, "Windows 10 22H2", new DateTime(2025, 10, 14), new DateTime(2025, 10, 14)),
        new(22000, "Windows 11 21H2", new DateTime(2023, 10, 10), new DateTime(2024, 10, 8)),
        new(22621, "Windows 11 22H2", new DateTime(2024, 10, 8), new DateTime(2025, 10, 14)),
        new(22631, "Windows 11 23H2", new DateTime(2025, 11, 11), new DateTime(2026, 11, 10)),
        new(26100, "Windows 11 24H2", new DateTime(2026, 10, 13), new DateTime(2027, 10, 12)),
        new(26200, "Windows 11 25H2", new DateTime(2027, 10, 12), new DateTime(2028, 10, 10)),
    ];

    /// <summary>The newest build Vitals has an end date for.</summary>
    public static int NewestKnownBuild => Releases[^1].Build;

    public static WindowsRelease? FindRelease(int build) => Releases.FirstOrDefault(release => release.Build == build);

    /// <summary>Whether the edition is a business or school one, which Microsoft supports for a year longer.</summary>
    public static bool IsBusinessOrEducation(string editionId) =>
        editionId.Contains("Enterprise", StringComparison.OrdinalIgnoreCase) || editionId.Contains("Education", StringComparison.OrdinalIgnoreCase);

    /// <summary>Windows Server and the long-term servicing (LTSC) editions follow their own, longer schedules, which the list above doesn't cover.</summary>
    public static bool FollowsOwnSchedule(string editionId) =>
        editionId.StartsWith("Server", StringComparison.OrdinalIgnoreCase)
        || editionId.EndsWith("EnterpriseS", StringComparison.OrdinalIgnoreCase)
        || editionId.EndsWith("EnterpriseSN", StringComparison.OrdinalIgnoreCase);

    public static DateTime EndDate(WindowsRelease release, string editionId) =>
        IsBusinessOrEducation(editionId) ? release.BusinessAndEducationEnds : release.HomeAndProEnds;

    public static CheckResult Judge(WindowsVersion version, DateTime today)
    {
        if (FollowsOwnSchedule(version.EditionId))
            return new CheckResult(CheckStatus.Pass, $"This is a server or long-term servicing edition of Windows ({version.EditionId}). It follows its own support schedule, which is longer than the regular one, so Vitals shows no end date. Microsoft's lifecycle page has the date for yours.");

        var release = FindRelease(version.Build);
        if (release is null)
            return JudgeUnlistedBuild(version);

        var end = EndDate(release, version.EditionId);
        var month = end.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
        var daysLeft = (end - today).TotalDays;

        if (daysLeft < 0)
            return new CheckResult(CheckStatus.Bad, $"{release.Name} stopped getting security updates in {month}. Windows can still start and run, but it no longer gets protection against new threats. Moving to a newer version of Windows is the fix.{ExtendedUpdatesNote(version.Build)}");

        if (daysLeft <= WarnDaysBeforeEnd)
            return new CheckResult(CheckStatus.Warn, $"{release.Name} stops getting security updates in {month}. Moving to a newer version before then keeps this PC protected.");

        return new CheckResult(CheckStatus.Pass, $"{release.Name} gets security updates until {month}.");
    }

    public static string Describe(WindowsVersion version) =>
        $"Build {version.Build}.{version.PatchLevel}, version {Fallback(version.DisplayVersion)}, edition {Fallback(version.EditionId)}.";

    public static IReadOnlyList<ReportTable> BuildTables(WindowsVersion version, DateTime today)
    {
        var ownSchedule = FollowsOwnSchedule(version.EditionId);
        var release = ownSchedule ? null : FindRelease(version.Build);
        var rows = new List<ReportRow>
        {
            new(["Windows version", release?.Name ?? $"Build {version.Build}"]),
            new(["Build", $"{version.Build}.{version.PatchLevel}"]),
            new(["Edition", Fallback(version.EditionId)]),
        };

        if (ownSchedule)
            rows.Add(new ReportRow(["Status", "Follows its own support schedule"]));

        if (release is not null)
        {
            var end = EndDate(release, version.EditionId);
            var daysLeft = (end - today).TotalDays;
            rows.Add(new ReportRow(["Security updates until", end.ToString("MMMM yyyy", CultureInfo.InvariantCulture)],
                daysLeft <= WarnDaysBeforeEnd ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal));
            rows.Add(new ReportRow(["Status", daysLeft < 0 ? "No longer supported" : daysLeft <= WarnDaysBeforeEnd ? "Support ending soon" : "Supported"],
                daysLeft <= WarnDaysBeforeEnd ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal));
        }

        return [new ReportTable("Windows version and support", ["Item", "Value"], rows,
            Note: "End dates come from Microsoft's published support lifecycle and are to the month. Business and school editions are supported for a year longer.")];
    }

    /// <summary>Windows 10 can still get fixes after its end date through Microsoft's paid Extended Security Updates, which this check can't see.</summary>
    private static string ExtendedUpdatesNote(int build) =>
        build < FirstWindows11Build ? " If this PC is enrolled in Microsoft's paid Extended Security Updates, it still gets fixes." : string.Empty;

    /// <summary>A build the list doesn't have is either older than every release listed, which is unsupported, or newer, which Vitals can't date yet.</summary>
    private static CheckResult JudgeUnlistedBuild(WindowsVersion version)
    {
        if (version.Build > NewestKnownBuild)
            return new CheckResult(CheckStatus.Pass, $"This is a newer Windows (build {version.Build}) than Vitals has support dates for, so no end date is shown.");

        return new CheckResult(CheckStatus.Bad, $"This is an older Windows (build {version.Build}) that no longer gets security updates. Moving to a current version of Windows is the fix.");
    }

    private static string Fallback(string value) => string.IsNullOrWhiteSpace(value) ? "unknown" : value;
}
