using RoninVitals.Models;

namespace RoninVitals.Services;

// HighestHertz is the fastest rate offered at the resolution in use now.
public sealed record DisplayMode(string Screen, int CurrentHertz, int HighestHertz);

public sealed record GraphicsDriver(string Name, string Version, DateTime? Date);

public static class DisplayRules
{
    private const int NoticeableHertzGap = 10;
    private const int OldDriverYears = 2;
    private const string BasicAdapter = "Basic Display Adapter";

    public static CheckResult JudgeRefreshRates(IReadOnlyList<DisplayMode> screens)
    {
        if (screens.Count == 0)
            return new CheckResult(CheckStatus.NotChecked, "Windows didn't list any screen settings to check.");

        var slowed = screens.Where(screen => screen.HighestHertz - screen.CurrentHertz >= NoticeableHertzGap).ToList();
        if (slowed.Count > 0)
            return new CheckResult(CheckStatus.Warn,
                $"{string.Join(", ", slowed.Select(screen => $"{screen.Screen} is running at {screen.CurrentHertz} Hz but can do {screen.HighestHertz} Hz"))}. Change it in Settings, System, Display, Advanced display.");

        return new CheckResult(CheckStatus.Pass, $"{CheckText.Plural(screens.Count, "Your screen is", "Your screens are")} running at the highest refresh rate offered ({string.Join(", ", screens.Select(screen => $"{screen.CurrentHertz} Hz"))}).");
    }

    public static CheckResult JudgeDrivers(IReadOnlyList<GraphicsDriver> drivers, DateTime today)
    {
        if (drivers.Count == 0)
            return new CheckResult(CheckStatus.NotChecked, "Windows didn't list a graphics card to check.");

        if (drivers.Any(driver => driver.Name.Contains(BasicAdapter, StringComparison.OrdinalIgnoreCase)))
            return new CheckResult(CheckStatus.Bad, "Windows is using its basic display driver, so the graphics card has no proper driver. Install one from the card or PC maker.");

        var old = drivers.FirstOrDefault(driver => driver.Date is { } date && date < today.AddYears(-OldDriverYears));
        if (old is not null)
            return new CheckResult(CheckStatus.Warn, $"The driver for {old.Name} is from {old.Date:MMMM yyyy}. A newer one from the card or PC maker may fix screen and game problems.");

        return drivers.All(driver => driver.Date is null)
            ? new CheckResult(CheckStatus.NotChecked, "Windows doesn't say how old the graphics driver is.")
            : new CheckResult(CheckStatus.Pass, "The graphics driver is reasonably current.");
    }

    public static IReadOnlyList<ReportTable> BuildDriverTables(IReadOnlyList<GraphicsDriver> drivers) => drivers.Count == 0 ? [] :
    [
        new ReportTable("Graphics drivers", ["Graphics card", "Version", "Date"],
            drivers.Select(driver => new ReportRow([driver.Name, driver.Version, driver.Date?.ToString("yyyy-MM-dd") ?? "Not reported"])).ToList()),
    ];
}
