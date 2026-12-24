using System.IO;
using System.Security.Principal;
using Microsoft.Win32;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// The folders and registry settings of the person signed in to the desktop. Usually that is the account Vitals runs as. When a
/// technician approves the administrator prompt with their own login, Windows runs Vitals as that administrator, so this points at
/// the signed-in person's profile and registry hive instead, and checks report on their PC rather than the technician's account.
/// </summary>
internal sealed class UserLocations : IDisposable
{
    private const string UserShellFoldersKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
    private const string ProfileListKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";

    private readonly bool _ownsHive;

    private UserLocations(string userName, bool isRunningAccount, RegistryKey hive, bool ownsHive, string profileFolder,
        string downloads, string desktop, string documents, string temp, string startupFolder)
    {
        UserName = userName;
        IsRunningAccount = isRunningAccount;
        Hive = hive;
        _ownsHive = ownsHive;
        ProfileFolder = profileFolder;
        Downloads = downloads;
        Desktop = desktop;
        Documents = documents;
        Temp = temp;
        StartupFolder = startupFolder;
    }

    public string UserName { get; }
    public bool IsRunningAccount { get; }

    /// <summary>The account's SID when it is not the running account; null otherwise (nothing needs pointing elsewhere).</summary>
    public string? Sid { get; private init; }

    /// <summary>That person's HKEY_CURRENT_USER. Shared when it is the running account's own, so only read from it.</summary>
    public RegistryKey Hive { get; }

    public string ProfileFolder { get; }
    public string Downloads { get; }
    public string Desktop { get; }
    public string Documents { get; }
    public string Temp { get; }
    public string StartupFolder { get; }
    public string LocalAppData => IsRunningAccount ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) : UserLocationRules.LocalAppData(ProfileFolder);

    /// <summary>The signed-in person's locations, or null when Windows won't say who they are or their profile isn't loaded.</summary>
    public static UserLocations? Resolve()
    {
        var session = SignedInUser.QuerySession();
        return SignedInUser.DifferentAccount(session.Name, session.Domain, Environment.UserName, Environment.UserDomainName) switch
        {
            null => ForRunningAccount(),
            SignedInUser.UnknownUser => null,
            var otherName => ForOtherAccount(otherName, session.Domain),
        };
    }

    /// <summary>
    /// Where to save the person's own files: their Documents folder. The running account's is used only when Windows won't say
    /// who is signed in, and the screen shows the full path either way.
    /// </summary>
    public static string SaveDocumentsFolder()
    {
        using var user = Resolve();
        return user?.Documents ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    /// <summary>The result for a check that reads one person's files or settings when that person's profile couldn't be found.</summary>
    public static CheckResult Unavailable(string techCommand) => new(
        CheckStatus.NotChecked,
        "Vitals couldn't find the signed-in person's profile, so this check of their files and settings wasn't run.",
        techCommand,
        "Run Vitals from the signed-in person's own administrator account.");

    private static UserLocations ForRunningAccount() => new(
        Environment.UserName, isRunningAccount: true, NativeRegistry.CurrentUser, ownsHive: false,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        Path.GetTempPath().TrimEnd('\\'),
        Environment.GetFolderPath(Environment.SpecialFolder.Startup));

    internal static UserLocations? ForOtherAccount(string name, string domain)
    {
        try
        {
            var sid = new NTAccount(domain, name).Translate(typeof(SecurityIdentifier)).Value;
            using var profileEntry = NativeRegistry.LocalMachine.OpenSubKey($@"{ProfileListKey}\{sid}");
            if (profileEntry?.GetValue("ProfileImagePath", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string storedProfile) return null;

            var profileFolder = Environment.ExpandEnvironmentVariables(storedProfile);
            var hive = NativeRegistry.Users.OpenSubKey(sid);
            if (hive is null) return null; // their settings aren't loaded, so they aren't really signed in

            using var shellFolders = hive.OpenSubKey(UserShellFoldersKey);
            string Stored(string valueName) => shellFolders?.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? string.Empty;

            using var environment = hive.OpenSubKey("Environment");
            var temp = UserLocationRules.Expand(environment?.GetValue("TEMP", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string,
                profileFolder, UserLocationRules.DefaultTemp(profileFolder));

            return new UserLocations(name, isRunningAccount: false, hive, ownsHive: true, profileFolder,
                downloads: UserLocationRules.Expand(Stored(UserLocationRules.DownloadsShellFolderName), profileFolder, Path.Combine(profileFolder, "Downloads")),
                desktop: UserLocationRules.Expand(Stored("Desktop"), profileFolder, Path.Combine(profileFolder, "Desktop")),
                documents: UserLocationRules.Expand(Stored("Personal"), profileFolder, Path.Combine(profileFolder, "Documents")),
                temp: temp,
                startupFolder: UserLocationRules.Expand(Stored("Startup"), profileFolder, UserLocationRules.DefaultStartup(profileFolder)))
            {
                Sid = sid,
            };
        }
        catch (Exception exception) when (exception is IdentityNotMappedException or System.Security.SecurityException or UnauthorizedAccessException or IOException or ArgumentException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_ownsHive) Hive.Dispose();
    }
}
