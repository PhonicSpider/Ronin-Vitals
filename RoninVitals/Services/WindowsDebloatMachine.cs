using System.Text.RegularExpressions;
using Microsoft.Win32;
using RoninVitals.Models;
using RoninVitals.Services.Admin;

namespace RoninVitals.Services;

/// <summary>
/// The real PC behind <see cref="IDebloatMachine"/>: the 64-bit registry and the Store apps of the person signed in. When Vitals
/// runs as a different administrator, their settings and apps are changed (through their registry hive and Windows' -User option),
/// not the administrator's.
/// </summary>
internal sealed partial class WindowsDebloatMachine : IDebloatMachine
{
    private static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RemoveTimeout = TimeSpan.FromSeconds(120);
    private const string HideProgress = "$ProgressPreference='SilentlyContinue'; ";

    public int WindowsBuild => Environment.OSVersion.Version.Build;

    /// <summary>The signed-in person's SID, or null when it is the running account. Looked up once.</summary>
    private readonly Lazy<SignedInTarget> _target = new(ResolveTarget);

    private sealed record SignedInTarget(bool Found, string? Sid);

    private static SignedInTarget ResolveTarget()
    {
        using var user = UserLocations.Resolve();
        return user is null ? new SignedInTarget(Found: false, Sid: null) : new SignedInTarget(Found: true, user.Sid);
    }

    /// <summary>Set only when the signed-in person's profile can't be found, which locks the per-user items so nothing lands on the wrong account.</summary>
    public string? OtherSignedInUser => _target.Value.Found ? null : SignedInUser.OtherThanThisAccount() ?? SignedInUser.UnknownUser;

    public object? ReadValue(RegistryRoot root, string keyPath, string valueName)
    {
        using var hive = OpenHive(root);
        using var key = hive.OpenSubKey(keyPath);
        return key?.GetValue(valueName);
    }

    public void WriteValue(RegistryRoot root, string keyPath, string valueName, object value)
    {
        if (ChangedByHelper(root, keyPath, valueName, value)) return;

        using var hive = OpenHive(root);
        using var key = hive.CreateSubKey(keyPath);
        key.SetValue(valueName, value);
    }

    public void DeleteValue(RegistryRoot root, string keyPath, string valueName)
    {
        if (ChangedByHelper(root, keyPath, valueName, value: null)) return;

        using var hive = OpenHive(root);
        using var key = hive.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    /// <summary>True when the helper made the change. A refusal is thrown the way Windows' own refusal would be, so callers roll back.</summary>
    private static bool ChangedByHelper(RegistryRoot root, string keyPath, string valueName, object? value)
    {
        if (ElevationService.IsElevated || !DebloatAdminRules.NeedsAdmin(root, keyPath)) return false;

        var argument = DebloatAdminRules.Encode(root, keyPath, valueName, value)
            ?? throw new UnauthorizedAccessException("This change isn't on the list the administrator helper accepts.");
        var reply = AdminAccess.Session.Run(AdminJobs.MachineSetting, argument);
        if (reply.ExitCode == 0) return true;

        throw new UnauthorizedAccessException(reply.Error == AdminReply.Declined ? AdminAccess.DeclinedChange : reply.Error);
    }

    public IReadOnlyList<string>? GetInstalledAppNames()
    {
        var result = PowerShellRunner.Run(HideProgress + $"Get-AppxPackage{UserOption()} | ForEach-Object {{ $_.Name }}", ListTimeout, ScriptNeeds.WindowsPowerShellOnly);
        var names = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // Every Windows PC has Store apps, so an empty list means the question failed.
        return result.Succeeded && names.Length > 0 ? names : null;
    }

    public string? RemoveApps(IReadOnlyList<string> packagePatterns)
    {
        // The names go into a command line, so anything but a plain package name is refused.
        var unsafeName = packagePatterns.FirstOrDefault(pattern => !PackagePattern().IsMatch(pattern));
        if (unsafeName is not null) throw new ArgumentException($"Not a package name: {unsafeName}", nameof(packagePatterns));

        var commands = packagePatterns.Select(pattern => $"Get-AppxPackage{UserOption()} -Name '{pattern}' | Remove-AppxPackage{UserOption()}");
        var result = PowerShellRunner.Run(HideProgress + string.Join("; ", commands), RemoveTimeout, ScriptNeeds.WindowsPowerShellOnly);

        if (result.TimedOut) return "Windows took too long to answer.";
        return result.Succeeded ? null : result.Error.Split('\n')[0].Trim();
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*\*?$")]
    private static partial Regex PackagePattern();

    /// <summary>Points the Store app commands at the signed-in person when that is not the running account. The SID comes from Windows, not from input.</summary>
    private string UserOption() => _target.Value.Sid is { } sid ? $" -User '{sid}'" : string.Empty;

    private RegistryKey OpenHive(RegistryRoot root)
    {
        var sid = _target.Value.Sid;
        if (root == RegistryRoot.CurrentUser && sid is not null)
            return NativeRegistry.Users.OpenSubKey(sid, writable: true) ?? throw new InvalidOperationException("The signed-in person's settings are not loaded.");

        return RegistryKey.OpenBaseKey(root == RegistryRoot.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64);
    }
}
