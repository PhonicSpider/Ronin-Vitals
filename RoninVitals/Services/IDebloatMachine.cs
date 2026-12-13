using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>The few things debloating does to the PC, kept apart from the rules so they can be tested without one.</summary>
public interface IDebloatMachine
{
    int WindowsBuild { get; }

    /// <summary>Set only when the signed-in person's profile can't be found (so their settings and apps can't be changed safely); null otherwise.</summary>
    string? OtherSignedInUser { get; }

    object? ReadValue(RegistryRoot root, string keyPath, string valueName);
    void WriteValue(RegistryRoot root, string keyPath, string valueName, object value);
    void DeleteValue(RegistryRoot root, string keyPath, string valueName);

    /// <summary>Package names installed for this account, or null when Windows wouldn't say.</summary>
    IReadOnlyList<string>? GetInstalledAppNames();

    /// <summary>Removes matching apps for this account. Returns what went wrong, or null.</summary>
    string? RemoveApps(IReadOnlyList<string> packagePatterns);
}
