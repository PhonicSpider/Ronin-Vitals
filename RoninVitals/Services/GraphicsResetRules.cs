using System.Globalization;
using RoninVitals.Models;
using static RoninVitals.Services.CheckText;

namespace RoninVitals.Services;

/// <summary>One time Windows had to restart the graphics driver because it stopped responding. <see cref="Driver"/> is the driver's file name, such as nvlddmkm.</summary>
public sealed record GraphicsReset(DateTime Time, string Driver);

/// <summary>
/// Judges how often the graphics driver stopped responding and was restarted by Windows (Display event 4101), with no machine
/// access so it can be tested with sample data. The screen freezes or flickers for a moment each time, and games often close.
/// </summary>
public static class GraphicsResetRules
{
    public const int LookbackDays = 30;

    /// <summary>One or two resets can be a bad game or driver update; this many in the window is a pattern.</summary>
    public const int RepeatedResets = 3;

    private const string UnknownDriver = "the graphics driver";

    public static string BuildQuery()
    {
        const long millisecondsPerDay = 86_400_000;
        return $"*[System[Provider[@Name='Display'] and EventID=4101 and TimeCreated[timediff(@SystemTime) <= {LookbackDays * millisecondsPerDay}]]]";
    }

    /// <summary>The first value of the entry is the driver's name; anything else means the entry doesn't say.</summary>
    public static GraphicsReset ToReset(DateTime time, IReadOnlyList<string> eventFields) =>
        new(time, eventFields.Count > 0 && !string.IsNullOrWhiteSpace(eventFields[0]) ? eventFields[0].Trim() : UnknownDriver);

    /// <summary>The make behind a driver's file name, because "nvlddmkm" means nothing to most people.</summary>
    public static string DescribeDriver(string driver)
    {
        if (driver.Contains("nvlddmkm", StringComparison.OrdinalIgnoreCase)) return "NVIDIA graphics driver";
        if (driver.Contains("amdkmdag", StringComparison.OrdinalIgnoreCase) || driver.Contains("amdwddmg", StringComparison.OrdinalIgnoreCase)) return "AMD graphics driver";
        if (driver.Contains("igfx", StringComparison.OrdinalIgnoreCase) || driver.Contains("igdkmd", StringComparison.OrdinalIgnoreCase)) return "Intel graphics driver";
        return driver == UnknownDriver ? "Graphics driver" : $"Graphics driver ({driver})";
    }

    public static CheckResult Judge(IReadOnlyList<GraphicsReset> resets)
    {
        if (resets.Count == 0)
            return new CheckResult(CheckStatus.Pass, $"Windows hasn't had to restart the graphics driver in the last {LookbackDays} days.");

        var latest = resets.Max(reset => reset.Time).ToString("d MMM", CultureInfo.InvariantCulture);
        var status = resets.Count >= RepeatedResets ? CheckStatus.Bad : CheckStatus.Warn;
        return new CheckResult(status,
            $"The graphics driver stopped responding and Windows had to restart it {resets.Count} {Plural(resets.Count, "time", "times")} in the last {LookbackDays} days (latest: {latest}). " +
            "The screen freezes or flickers each time, and a game may close.");
    }

    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<GraphicsReset> resets)
    {
        if (resets.Count == 0) return [];

        var rows = resets
            .GroupBy(reset => reset.Driver)
            .OrderByDescending(group => group.Count())
            .Select(group => new ReportRow(
                [
                    DescribeDriver(group.Key),
                    group.Count().ToString(CultureInfo.InvariantCulture),
                    group.Max(reset => reset.Time).ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture),
                ],
                ReportRowEmphasis.Notable))
            .ToList();

        return [new ReportTable($"Graphics driver restarts in the last {LookbackDays} days", ["Driver", "Times", "Latest"], rows,
            Note: "Windows restarts a graphics driver that stops answering. Heat, an overclock, a faulty driver or a failing card can each cause it.")];
    }

    public static string DescribeResets(IReadOnlyList<GraphicsReset> resets) =>
        resets.Count == 0
            ? "No Display event 4101 entries."
            : string.Join("; ", resets.OrderByDescending(reset => reset.Time).Select(reset => $"{reset.Time:yyyy-MM-dd HH:mm} {reset.Driver}"));
}
