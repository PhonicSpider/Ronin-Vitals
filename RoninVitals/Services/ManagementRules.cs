using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// Whether a company or school manages this PC, and how: a Windows domain, a join to a work or school's cloud directory (Microsoft Entra),
/// or a device-management enrolment. Work accounts that are only signed in (registered) don't manage the PC, but are worth showing.
/// </summary>
public sealed record ManagementState(bool DomainJoined, string? DomainName, bool CloudDirectoryJoined, bool DeviceManagementEnrolled, int RegisteredWorkAccounts = 0);

/// <summary>
/// Judges whether this PC is managed by an organisation. A managed PC takes settings, updates and apps from its administrators, which is
/// the usual reason a setting won't change. On a home PC it is a leftover worth removing. Pure, so it can be tested with sample states.
/// </summary>
public static class ManagementRules
{
    /// <summary>Windows lists three built-in enrolments on every PC. They are not a management server.</summary>
    private static readonly string[] BuiltInEnrolmentProviders = ["Deploy Authority", "Cloud Authority", "Local Authority"];

    /// <summary>Whether an enrolment provider name is a real management server rather than one of Windows' own entries.</summary>
    public static bool IsRealEnrolmentProvider(string? providerId) =>
        !string.IsNullOrWhiteSpace(providerId) && !BuiltInEnrolmentProviders.Contains(providerId, StringComparer.OrdinalIgnoreCase);

    public static bool IsManaged(ManagementState state) => state.DomainJoined || state.CloudDirectoryJoined || state.DeviceManagementEnrolled;

    public static CheckResult Judge(ManagementState state)
    {
        if (!IsManaged(state))
            return new CheckResult(CheckStatus.Pass, $"No company or school manages this PC, so its settings and updates are yours to control.{DescribeRegisteredAccounts(state.RegisteredWorkAccounts)}");

        var ways = DescribeWays(state);
        return new CheckResult(CheckStatus.Warn,
            $"This PC is managed by a company or school ({ways}). Its administrators can lock settings, hold back updates and install apps. " +
            "If you don't expect that, remove the work or school account in Settings > Accounts > Access work or school.");
    }

    public static string Describe(ManagementState state) =>
        $"Domain joined: {state.DomainJoined}{(string.IsNullOrWhiteSpace(state.DomainName) ? string.Empty : $" ({state.DomainName})")}. Joined to a cloud directory: {state.CloudDirectoryJoined}. Device management enrolment: {state.DeviceManagementEnrolled}. Work or school accounts signed in: {state.RegisteredWorkAccounts}.";

    public static IReadOnlyList<ReportTable> BuildTables(ManagementState state)
    {
        var rows = new List<ReportRow>
        {
            new(["Joined to a Windows domain", state.DomainJoined ? $"Yes{(string.IsNullOrWhiteSpace(state.DomainName) ? string.Empty : $" ({state.DomainName})")}" : "No"],
                state.DomainJoined ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal),
            new(["Joined to a work or school's cloud directory", state.CloudDirectoryJoined ? "Yes" : "No"], state.CloudDirectoryJoined ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal),
            new(["Enrolled in device management", state.DeviceManagementEnrolled ? "Yes" : "No"], state.DeviceManagementEnrolled ? ReportRowEmphasis.Notable : ReportRowEmphasis.Normal),
            new(["Work or school accounts signed in (don't manage the PC)", state.RegisteredWorkAccounts.ToString()], ReportRowEmphasis.Muted),
        };
        return [new ReportTable("Who manages this PC", ["Way of being managed", "This PC"], rows,
            Note: "The first three rows are ways an organisation can set rules on this PC: normal for a work PC, worth removing from a home one. A signed-in work or school account on its own doesn't give anyone control.")];
    }

    private static string DescribeRegisteredAccounts(int count) => count switch
    {
        0 => string.Empty,
        1 => " One work or school account is signed in here, but on its own that doesn't give anyone control. Remove it in Settings > Accounts > Access work or school if you no longer use it.",
        _ => $" {count} work or school accounts are signed in here, but on their own they don't give anyone control. Remove any you no longer use in Settings > Accounts > Access work or school.",
    };

    private static string DescribeWays(ManagementState state)
    {
        var ways = new List<string>();
        if (state.DomainJoined) ways.Add(string.IsNullOrWhiteSpace(state.DomainName) ? "joined to a domain" : $"joined to the {state.DomainName} domain");
        if (state.CloudDirectoryJoined) ways.Add("joined to a work or school's cloud directory");
        if (state.DeviceManagementEnrolled) ways.Add("enrolled in device management");
        return string.Join(", ", ways);
    }
}
