using RoninVitals.Models;
using RoninVitals.Services;

namespace RoninVitals.Tests;

/// <summary>An in-memory PC for the debloat tests: a small registry and a list of installed apps.</summary>
internal sealed class FakeDebloatMachine : IDebloatMachine
{
    private readonly Dictionary<string, object> _values = new(StringComparer.OrdinalIgnoreCase);

    public int WindowsBuild { get; set; } = 26100;
    public string? OtherSignedInUser { get; set; }
    public List<string> InstalledApps { get; } = [];
    public bool AppListFails { get; set; }
    public bool RemovalFails { get; set; }
    /// <summary>Writing a value with this name is refused, as Windows does for protected settings.</summary>
    public string? ProtectedValueName { get; set; }
    public int WriteCount { get; private set; }

    public void Set(RegistrySetting setting, object value) => _values[Address(setting.Root, setting.KeyPath, setting.ValueName)] = value;

    public object? Get(RegistrySetting setting) => ReadValue(setting.Root, setting.KeyPath, setting.ValueName);

    public object? ReadValue(RegistryRoot root, string keyPath, string valueName) =>
        _values.GetValueOrDefault(Address(root, keyPath, valueName));

    public void WriteValue(RegistryRoot root, string keyPath, string valueName, object value)
    {
        RefuseIfProtected(valueName);
        _values[Address(root, keyPath, valueName)] = value;
        WriteCount++;
    }

    public void DeleteValue(RegistryRoot root, string keyPath, string valueName)
    {
        RefuseIfProtected(valueName);
        _values.Remove(Address(root, keyPath, valueName));
        WriteCount++;
    }

    public IReadOnlyList<string>? GetInstalledAppNames() => AppListFails ? null : InstalledApps.ToList();

    public string? RemoveApps(IReadOnlyList<string> packagePatterns)
    {
        if (RemovalFails) return "Deployment failed.";

        InstalledApps.RemoveAll(name => DebloatService.MatchesAny(name, packagePatterns));
        return null;
    }

    private void RefuseIfProtected(string valueName)
    {
        if (valueName == ProtectedValueName) throw new UnauthorizedAccessException("Access is denied.");
    }

    private static string Address(RegistryRoot root, string keyPath, string valueName) => $"{root}|{keyPath}|{valueName}";
}
