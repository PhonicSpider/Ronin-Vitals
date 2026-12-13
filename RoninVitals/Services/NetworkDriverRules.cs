using System.Globalization;
using RoninVitals.Models;
using static RoninVitals.Services.CheckText;

namespace RoninVitals.Services;

/// <summary>A network adapter's driver. <see cref="ProblemCode"/> is Device Manager's own code, 0 when the adapter works.</summary>
public sealed record NetworkAdapterDriver(string AdapterName, string Maker, string Version, DateTime? Date, int ProblemCode);

/// <summary>Whether Windows lets an adapter be switched off to save power (the checkbox in the adapter's Power Management tab).</summary>
public sealed record AdapterPowerSetting(string AdapterName, bool AllowsPowerOff);

/// <summary>
/// Judges the drivers behind the PC's network adapters and their own power-saving setting, with no machine access so it can
/// be tested with sample data. An old or broken driver is behind a lot of dropped connections and slow links.
/// </summary>
public static class NetworkDriverRules
{
    /// <summary>A driver this old may be missing stability fixes.</summary>
    public const int StaleDriverDays = 730;

    /// <summary>Real network hardware, as opposed to the virtual adapters Windows adds for Wi-Fi Direct and Bluetooth sharing.</summary>
    public static bool IsPhysicalHardware(string adapterName, string pnpDeviceId) =>
        pnpDeviceId.Length > 0
        && !pnpDeviceId.StartsWith("BTH", StringComparison.OrdinalIgnoreCase)
        && !pnpDeviceId.StartsWith('{')
        && !adapterName.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
        && !adapterName.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase);

    public static CheckResult Judge(IReadOnlyList<NetworkAdapterDriver> drivers, DateTime now)
    {
        if (drivers.Count == 0)
            return new CheckResult(CheckStatus.Warn, "Windows didn't list any network adapter hardware, so there are no drivers to check.");

        var faults = drivers.Where(driver => DeviceProblemRules.IsFault(driver.ProblemCode)).ToList();
        if (faults.Count > 0)
        {
            var first = faults[0];
            var more = faults.Count > 1 ? $" ({faults.Count - 1} more {Plural(faults.Count - 1, "adapter has", "adapters have")} a problem too)" : string.Empty;
            return new CheckResult(CheckStatus.Bad, $"{first.AdapterName} {DeviceProblemRules.DescribeCode(first.ProblemCode)}, so it can't connect properly{more}.");
        }

        var dated = drivers.Where(driver => driver.Date is not null).ToList();
        if (dated.Count == 0)
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the date of the network driver.");

        var stale = dated.Where(driver => (now - driver.Date!.Value).TotalDays >= StaleDriverDays).OrderBy(driver => driver.Date).ToList();
        if (stale.Count > 0)
            return new CheckResult(CheckStatus.Warn,
                $"The driver for {stale[0].AdapterName} hasn't been updated since {FormatMonth(stale[0].Date!.Value)} - a newer one may fix stability issues.");

        if (dated.Count == 1)
            return new CheckResult(CheckStatus.Pass, $"Driver is from {FormatMonth(dated[0].Date!.Value)} - reasonably current.");

        var oldest = dated.Min(driver => driver.Date!.Value);
        return new CheckResult(CheckStatus.Pass, $"All {dated.Count} network adapter drivers are reasonably current (the oldest is from {FormatMonth(oldest)}).");
    }

    private static string FormatMonth(DateTime date) => date.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<NetworkAdapterDriver> drivers, DateTime now)
    {
        if (drivers.Count == 0) return [];

        var rows = drivers.Select(driver =>
        {
            var isFault = DeviceProblemRules.IsFault(driver.ProblemCode);
            var isStale = driver.Date is { } date && (now - date).TotalDays >= StaleDriverDays;
            return new ReportRow(
                [
                    driver.AdapterName,
                    driver.Maker.Length > 0 ? driver.Maker : "Not reported",
                    driver.Version.Length > 0 ? driver.Version : "Not reported",
                    driver.Date is { } driverDate ? driverDate.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : "Not reported",
                    isFault ? "Has a problem" : isStale ? "Old" : "OK",
                ],
                isFault || isStale ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal);
        }).ToList();

        return [new ReportTable("Network adapter drivers", ["Adapter", "Maker", "Version", "Date", "Status"], rows,
            Note: "Download a newer driver from your PC or motherboard maker's support page, or from Intel, Realtek or MediaTek for the adapter itself.")];
    }

    public static string DescribeDrivers(IReadOnlyList<NetworkAdapterDriver> drivers) =>
        drivers.Count == 0
            ? "No physical network adapters returned."
            : string.Join(" | ", drivers.Select(driver =>
                $"{driver.AdapterName}: provider {driver.Maker}, version {driver.Version}, date {(driver.Date is { } date ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "unknown")}, problem code {driver.ProblemCode}"));

    // ── The adapter's own power setting ──────────────────────────────────────────────────────

    public static CheckResult JudgePower(IReadOnlyList<AdapterPowerSetting> settings)
    {
        if (settings.Count == 0)
            return new CheckResult(CheckStatus.Pass, "This Wi-Fi adapter has no power-saving switch Windows can read, so there is nothing to change here.");

        var allowed = settings.Where(setting => setting.AllowsPowerOff).ToList();
        return allowed.Count == 0
            ? new CheckResult(CheckStatus.Pass, "Windows isn't allowed to switch your Wi-Fi adapter off to save power.")
            : new CheckResult(CheckStatus.Warn,
                $"Windows is allowed to switch {allowed[0].AdapterName} off to save power. That is the default, but it can make Wi-Fi drop or stall, especially after the PC has been idle.");
    }
}
