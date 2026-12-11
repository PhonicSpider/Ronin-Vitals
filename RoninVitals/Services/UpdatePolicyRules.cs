using System.Globalization;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>How much a setting changes what Windows Update does.</summary>
public enum UpdateSettingImpact
{
    /// <summary>Updates can't install while this is set.</summary>
    Blocks,

    /// <summary>Updates still install, but later or only when the person says so.</summary>
    Delays,

    /// <summary>Updates come from somewhere other than Microsoft, or only one version is allowed.</summary>
    Redirects,
}

/// <summary>One setting found that changes Windows Update, with the value and what it means in plain words.</summary>
public sealed record UpdateSetting(string Name, string Value, string Meaning, UpdateSettingImpact Impact);

/// <summary>
/// Judges the policies and pauses that change how Windows Update behaves. Updates that never arrive are often held back by one of these,
/// set by a tweak tool, a past "pause updates" click or a company policy. Pure, so it can be tested with sample settings.
/// </summary>
public static class UpdatePolicyRules
{
    /// <summary>Turns a Group Policy or pause registry value into a setting, or null when the value is not one that changes updates.</summary>
    public static UpdateSetting? ToPolicySetting(string valueName, object? value) => valueName switch
    {
        "DisableWindowsUpdateAccess" when IsOn(value) =>
            new UpdateSetting("Windows Update access", "Switched off", "Updates are turned off for this PC.", UpdateSettingImpact.Blocks),
        "NoAutoUpdate" when IsOn(value) =>
            new UpdateSetting("Automatic updates", "Switched off", "Windows won't check for or install updates by itself.", UpdateSettingImpact.Blocks),
        "DoNotConnectToWindowsUpdateInternetLocations" when IsOn(value) =>
            new UpdateSetting("Microsoft's update servers", "Blocked", "Windows is told not to reach Microsoft's update servers.", UpdateSettingImpact.Blocks),
        "SetDisableUXWUAccess" when IsOn(value) =>
            new UpdateSetting("Update settings page", "Locked", "The Check for updates button in Settings is disabled.", UpdateSettingImpact.Delays),
        "WUServer" when value is string { Length: > 0 } server =>
            new UpdateSetting("Update server", "Set by policy", $"Updates come from {server} instead of Microsoft.", UpdateSettingImpact.Redirects),
        "TargetReleaseVersionInfo" when value is string { Length: > 0 } target =>
            new UpdateSetting("Version locked to", target, $"Windows is held on version {target} and won't move to a newer one.", UpdateSettingImpact.Redirects),
        "DeferFeatureUpdatesPeriodInDays" when value is int days and > 0 =>
            new UpdateSetting("Feature updates delayed", $"{days} days", $"Big Windows updates are held back for {days} days.", UpdateSettingImpact.Delays),
        "DeferQualityUpdatesPeriodInDays" when value is int days and > 0 =>
            new UpdateSetting("Monthly updates delayed", $"{days} days", $"Monthly security updates are held back for {days} days.", UpdateSettingImpact.Delays),
        "AUOptions" when value is int option && option == 1 =>
            new UpdateSetting("Automatic updates", "Never check", "Windows is told never to check for updates.", UpdateSettingImpact.Blocks),
        _ => null,
    };

    /// <summary>A pause is in force while its end time is still ahead. The registry stores it as a date and time in text.</summary>
    public static UpdateSetting? ToPauseSetting(string valueName, object? value, DateTime now)
    {
        if (value is not string text || !DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var endsUtc))
            return null;

        var ends = endsUtc.ToLocalTime();
        if (ends <= now) return null;

        var kind = valueName switch
        {
            "PauseFeatureUpdatesEndTime" => "Feature updates paused",
            "PauseQualityUpdatesEndTime" => "Monthly updates paused",
            _ => "Updates paused",
        };
        return new UpdateSetting(kind, $"Until {ends.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}", $"Updates are paused until {ends.ToString("d MMM yyyy", CultureInfo.InvariantCulture)} and won't install before then.", UpdateSettingImpact.Delays);
    }

    public static CheckResult Judge(IReadOnlyList<UpdateSetting> settings)
    {
        if (settings.Count == 0)
            return new CheckResult(CheckStatus.Pass, "Nothing is pausing, blocking or redirecting Windows Update.");

        var blocking = settings.Where(setting => setting.Impact == UpdateSettingImpact.Blocks).ToList();
        if (blocking.Count > 0)
            return new CheckResult(CheckStatus.Bad, $"{blocking[0].Meaning} {SetBy(blocking[0])}");

        var delaying = settings.Where(setting => setting.Impact == UpdateSettingImpact.Delays).ToList();
        if (delaying.Count > 0)
            return new CheckResult(CheckStatus.Warn, $"{delaying[0].Meaning} {SetBy(delaying[0])}");

        return new CheckResult(CheckStatus.Pass, $"{settings[0].Meaning} That is normal on a work or school PC and fine if you set it up on purpose.");
    }

    public static string Describe(IReadOnlyList<UpdateSetting> settings) =>
        settings.Count == 0 ? "No update policies or pauses are set." : string.Join("; ", settings.Select(setting => $"{setting.Name}: {setting.Value}"));

    public static IReadOnlyList<ReportTable> BuildTables(IReadOnlyList<UpdateSetting> settings)
    {
        if (settings.Count == 0) return [];

        var rows = settings
            .OrderBy(setting => setting.Impact)
            .Select(setting => new ReportRow([setting.Name, setting.Value, setting.Meaning], setting.Impact == UpdateSettingImpact.Redirects ? ReportRowEmphasis.Normal : ReportRowEmphasis.Notable))
            .ToList();
        return [new ReportTable("Settings that change Windows Update", ["Setting", "Value", "What it does"], rows,
            Note: "These come from Group Policy, a tweak or privacy tool, a company, or a Pause updates click in Settings.")];
    }

    private static string SetBy(UpdateSetting setting) =>
        setting.Name.Contains("paused", StringComparison.OrdinalIgnoreCase)
            ? "Choose Resume updates in Settings to lift it."
            : "If this PC isn't managed by a company or school, a tweak tool or an old policy probably set it.";

    private static bool IsOn(object? value) => value is int number && number != 0;
}
