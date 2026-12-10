using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>The real PC behind <see cref="IDebloatMachine"/>: the 64-bit registry and this account's Store apps.</summary>
internal sealed partial class WindowsDebloatMachine : IDebloatMachine
{
    private static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RemoveTimeout = TimeSpan.FromSeconds(120);
    private const string HideProgress = "$ProgressPreference='SilentlyContinue'; ";

    public int WindowsBuild => Environment.OSVersion.Version.Build;

    public string? OtherSignedInUser
    {
        get
        {
            var userName = QuerySession(SessionUserName);
            if (string.IsNullOrEmpty(userName)) return null;

            var isSameAccount = userName.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase)
                && QuerySession(SessionDomainName).Equals(Environment.UserDomainName, StringComparison.OrdinalIgnoreCase);
            return isSameAccount ? null : userName;
        }
    }

    public object? ReadValue(RegistryRoot root, string keyPath, string valueName)
    {
        using var hive = OpenHive(root);
        using var key = hive.OpenSubKey(keyPath);
        return key?.GetValue(valueName);
    }

    public void WriteValue(RegistryRoot root, string keyPath, string valueName, object value)
    {
        using var hive = OpenHive(root);
        using var key = hive.CreateSubKey(keyPath);
        key.SetValue(valueName, value);
    }

    public void DeleteValue(RegistryRoot root, string keyPath, string valueName)
    {
        using var hive = OpenHive(root);
        using var key = hive.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public IReadOnlyList<string>? GetInstalledAppNames()
    {
        var result = PowerShellRunner.Run(HideProgress + "Get-AppxPackage | ForEach-Object { $_.Name }", ListTimeout);
        var names = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // Every Windows PC has Store apps, so an empty list means the question failed.
        return result.Succeeded && names.Length > 0 ? names : null;
    }

    public string? RemoveApps(IReadOnlyList<string> packagePatterns)
    {
        // The names go into a command line, so anything but a plain package name is refused.
        var unsafeName = packagePatterns.FirstOrDefault(pattern => !PackagePattern().IsMatch(pattern));
        if (unsafeName is not null) throw new ArgumentException($"Not a package name: {unsafeName}", nameof(packagePatterns));

        var commands = packagePatterns.Select(pattern => $"Get-AppxPackage -Name '{pattern}' | Remove-AppxPackage");
        var result = PowerShellRunner.Run(HideProgress + string.Join("; ", commands), RemoveTimeout);

        if (result.TimedOut) return "Windows took too long to answer.";
        return result.Succeeded ? null : result.Error.Split('\n')[0].Trim();
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*\*?$")]
    private static partial Regex PackagePattern();

    private static RegistryKey OpenHive(RegistryRoot root) => RegistryKey.OpenBaseKey(
        root == RegistryRoot.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine,
        RegistryView.Registry64);

    // WTSQuerySessionInformation: who is signed in to the desktop this app is showing on.
    private const int CurrentSession = -1;
    private const int SessionUserName = 5;
    private const int SessionDomainName = 7;

    private static string QuerySession(int informationClass)
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, CurrentSession, informationClass, out var buffer, out _))
            return string.Empty;

        try { return Marshal.PtrToStringUni(buffer) ?? string.Empty; }
        finally { WTSFreeMemory(buffer); }
    }

    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "WTSQuerySessionInformationW", SetLastError = true)]
    private static extern bool WTSQuerySessionInformation(IntPtr server, int sessionId, int informationClass, out IntPtr buffer, out int bytesReturned);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);
}
