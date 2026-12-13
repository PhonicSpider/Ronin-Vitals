using Microsoft.Win32;

namespace RoninVitals.Services;

/// <summary>
/// The registry as the 64-bit system sees it. A 32-bit process on 64-bit Windows is redirected to a separate 32-bit copy of parts of
/// the registry (Windows version, startup entries, installed programs), which would give wrong answers. On 32-bit Windows there is only
/// one view and Windows ignores the request, so this is safe everywhere. Shared like <see cref="Registry"/>: don't dispose these.
/// </summary>
internal static class NativeRegistry
{
    public static RegistryKey LocalMachine { get; } = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

    /// <summary>Every signed-in user's settings, each under their account's SID. Used to read the signed-in person's settings when the app runs as a different administrator.</summary>
    public static RegistryKey Users { get; } = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64);

    public static RegistryKey CurrentUser { get; } = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
}
