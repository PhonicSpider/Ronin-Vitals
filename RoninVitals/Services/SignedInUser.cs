using System.Runtime.InteropServices;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// Who is signed in to the desktop the app is showing on, compared with the account the app is running as. They differ when
/// a technician approves the administrator prompt with their own admin login: Windows then runs the app as that admin, whose
/// profile, registry settings, Downloads and temp folder are not the signed-in person's.
/// </summary>
public static class SignedInUser
{
    /// <summary>The signed-in person's name when it is not the account running the app, otherwise null.</summary>
    internal const string UnknownUser = "Someone else";

    public static string? OtherThanThisAccount()
    {
        var session = QuerySession();
        return DifferentAccount(session.Name, session.Domain, Environment.UserName, Environment.UserDomainName);
    }

    /// <summary>The account signed in to the desktop this app is showing on; empty names when Windows won't say.</summary>
    internal static SessionUser QuerySession() => new(QueryInformation(SessionUserName), QueryInformation(SessionDomainName));

    internal static string? DifferentAccount(string signedInName, string signedInDomain, string runningName, string runningDomain)
    {
        // Windows would not say who is signed in: assume it is someone else, so nothing acts on the wrong profile.
        if (string.IsNullOrEmpty(signedInName)) return UnknownUser;

        // A domain Windows did not report is unknown, not different.
        var sameDomain = signedInDomain.Length == 0 || signedInDomain.Equals(runningDomain, StringComparison.OrdinalIgnoreCase);
        var sameAccount = signedInName.Equals(runningName, StringComparison.OrdinalIgnoreCase) && sameDomain;
        return sameAccount ? null : signedInName;
    }

    // WTSQuerySessionInformation: who is signed in to the desktop this app is showing on.
    private const int CurrentSession = -1;
    private const int SessionUserName = 5;
    private const int SessionDomainName = 7;

    private static string QueryInformation(int informationClass)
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

/// <summary>Who is signed in to the desktop: the account name and its domain (or the PC's name for a local account).</summary>
internal readonly record struct SessionUser(string Name, string Domain);
