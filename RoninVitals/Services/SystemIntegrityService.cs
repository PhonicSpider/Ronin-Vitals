using System.Diagnostics.Eventing.Reader;
using System.Text;
using Microsoft.Win32;
using RoninVitals.Models;
using RoninVitals.Services.Admin;

namespace RoninVitals.Services;

/// <summary>Read-only checks that Windows' own files and the signed-in user's profile are healthy.</summary>
public static class SystemIntegrityService
{
    private static readonly TimeSpan SystemFileScanTimeout = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan ComponentStoreTimeout = TimeSpan.FromMinutes(3);
    private const long ThirtyDaysInMilliseconds = 30L * 86_400_000;

    /// <summary>Runs System File Checker in verify-only mode. Takes several minutes and needs administrator rights; call from a background thread.</summary>
    public static CheckResult CheckSystemFiles()
    {
        const string techCommand = "sfc /verifyonly";
        if (OutputLanguage.NotReadableHere(techCommand) is { } notReadable) return notReadable;

        if (!ElevationService.IsElevated)
            return AdminAccess.Check(AdminJobs.SystemFiles, new CheckResult(CheckStatus.NotChecked, "Verifying system files needs administrator rights.", techCommand));

        // sfc writes UTF-16 text, unlike most tools.
        var run = ProcessRunner.Run("sfc.exe", "/verifyonly", SystemFileScanTimeout, Encoding.Unicode);
        if (run.TimedOut)
            return new CheckResult(CheckStatus.NotChecked, "The system file scan took longer than 20 minutes and was stopped.", techCommand, "Timed out.");

        return IntegrityRules.InterpretSfcOutput(run.Output) with { TechCommand = techCommand, TechDetail = LastLines(run.Output, 3) };
    }

    /// <summary>The quick DISM check of Windows' repair store. Seconds, not minutes, so it suits the broader health cards.</summary>
    public static CheckResult CheckComponentStore()
    {
        const string techCommand = "DISM /Online /Cleanup-Image /CheckHealth";
        if (OutputLanguage.NotReadableHere(techCommand) is { } notReadable) return notReadable;

        if (!ElevationService.IsElevated)
            return AdminAccess.Check(AdminJobs.ComponentStore, new CheckResult(CheckStatus.NotChecked, "Checking Windows' component store needs administrator rights.", techCommand));

        var run = ProcessRunner.Run("dism.exe", "/Online /Cleanup-Image /CheckHealth", ComponentStoreTimeout);
        if (run.TimedOut)
            return new CheckResult(CheckStatus.NotChecked, "Checking Windows' component store took too long and was stopped.", techCommand, "Timed out.");

        return IntegrityRules.InterpretDismCheckHealth(run.Output, run.ExitCode) with { TechCommand = techCommand, TechDetail = LastLines(run.Output, 3) };
    }

    public static CheckResult CheckUserProfile()
    {
        const string techCommand = "Get-ChildItem 'HKLM:\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\ProfileList' | Where-Object PSChildName -like '*.bak'";
        using var user = UserLocations.Resolve();
        if (user is null) return UserLocations.Unavailable(techCommand);

        try
        {
            var profilePath = user.ProfileFolder;
            var temporary = IntegrityRules.IsTemporaryProfileFolder(profilePath);
            var brokenKeys = CountBrokenProfileKeys();
            var eventIds = string.Join(" or ", IntegrityRules.ProfileErrorEventIds.Select(eventId => $"EventID={eventId}"));
            var profileEvents = EventLogDiagnosticsService.ReadEvents("Application",
                    $"*[System[Provider[@Name='Microsoft-Windows-User Profiles Service'] and ({eventIds}) and TimeCreated[timediff(@SystemTime) <= {ThirtyDaysInMilliseconds}]]]")
                .Select(logged => new ProfileEvent(logged.Id, logged.Time))
                .ToList();

            var detail = $"Profile folder: {profilePath}. Damaged profile records (.bak): {brokenKeys}. Profile errors ({string.Join("/", IntegrityRules.ProfileErrorEventIds)}) in 30 days: {profileEvents.Count}.";
            return IntegrityRules.JudgeProfile(temporary, brokenKeys, profileEvents.Count) with { TechCommand = techCommand, TechDetail = detail, Tables = IntegrityRules.BuildProfileTables(profileEvents) };
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't check your user profile.", techCommand, CheckText.DescribeException(exception));
        }
    }

    private static int CountBrokenProfileKeys()
    {
        using var profileList = NativeRegistry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList");
        return profileList?.GetSubKeyNames().Count(IntegrityRules.IsBrokenProfileKey) ?? 0;
    }

    /// <summary>Counts Microsoft policy values, which lock a setting in the Settings app and so can explain "it won't stay changed".</summary>
    public static CheckResult CheckPolicyControlledSettings()
    {
        const string techCommand = "Get-ChildItem 'HKLM:\\SOFTWARE\\Policies\\Microsoft','HKCU:\\SOFTWARE\\Policies\\Microsoft' -Recurse";
        try
        {
            var valuesByGroup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var values = new List<PolicyValue>();
            CountPolicyValues(NativeRegistry.LocalMachine, valuesByGroup, values);
            using var user = UserLocations.Resolve();
            if (user is null) return UserLocations.Unavailable(techCommand);

            CountPolicyValues(user.Hive, valuesByGroup, values);

            var detail = valuesByGroup.Count == 0
                ? "No values under SOFTWARE\\Policies\\Microsoft."
                : string.Join("; ", valuesByGroup.OrderByDescending(group => group.Value).Select(group => $"{group.Key}: {group.Value}"));
            return IntegrityRules.JudgePolicies(valuesByGroup) with { TechCommand = techCommand, TechDetail = detail, Tables = IntegrityRules.BuildPolicyTables(values) };
        }
        catch (System.Security.SecurityException exception)
        {
            return new CheckResult(CheckStatus.NotChecked, "Couldn't read the policy settings.", techCommand, CheckText.DescribeException(exception));
        }
    }

    private static void CountPolicyValues(RegistryKey hive, Dictionary<string, int> valuesByGroup, List<PolicyValue> values)
    {
        using var policies = TryOpenSubKey(hive, @"SOFTWARE\Policies\Microsoft");
        if (policies is null) return;

        foreach (var groupName in policies.GetSubKeyNames())
        {
            using var group = TryOpenSubKey(policies, groupName);
            if (group is null) continue;

            var countBefore = values.Count;
            CollectNamedValues(group, groupName, string.Empty, values);
            var count = values.Count - countBefore;
            if (count > 0) valuesByGroup[groupName] = valuesByGroup.GetValueOrDefault(groupName) + count;
        }
    }

    /// <summary>Walks a policy key and its sub-keys, recording each named value with the section it sits in.</summary>
    private static void CollectNamedValues(RegistryKey key, string group, string path, List<PolicyValue> values)
    {
        foreach (var name in key.GetValueNames().Where(name => name.Length > 0))
            values.Add(new PolicyValue(group, path, name, FormatPolicyValue(key.GetValue(name))));

        foreach (var childName in key.GetSubKeyNames())
        {
            using var child = TryOpenSubKey(key, childName);
            if (child is not null) CollectNamedValues(child, group, path.Length == 0 ? childName : $"{path}\\{childName}", values);
        }
    }

    private const int PolicyValueTextLimit = 60;

    private static string FormatPolicyValue(object? value)
    {
        var text = value switch
        {
            string[] lines => string.Join(", ", lines),
            byte[] bytes => $"{bytes.Length} bytes",
            null => string.Empty,
            _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
        };
        return text.Length > PolicyValueTextLimit ? text[..(PolicyValueTextLimit - 3)] + "..." : text;
    }

    /// <summary>Some policy keys can't be read without administrator rights; skipping one is better than failing the whole check.</summary>
    private static RegistryKey? TryOpenSubKey(RegistryKey parent, string name)
    {
        try { return parent.OpenSubKey(name); }
        catch (System.Security.SecurityException) { return null; }
    }

    private static string LastLines(string output, int count) =>
        string.Join(" ", output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(count));
}
