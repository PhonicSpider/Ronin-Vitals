using System.Security;
using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>A change ready to run. Undo is null when the app can't reverse it itself (removing an app).</summary>
public sealed record DebloatChange(Func<Task<bool>> Apply, Func<Task<bool>>? Undo);

/// <summary>Decides where each debloat item stands and builds the change that deals with it.</summary>
public sealed class DebloatService(IDebloatMachine machine)
{
    /// <summary>A value to put in the registry; null removes it.</summary>
    private sealed record ValueWrite(RegistrySetting Setting, object? Value);

    public string? OtherSignedInUser => machine.OtherSignedInUser;

    public IReadOnlyList<string>? GetInstalledApps() => machine.GetInstalledAppNames();

    public DebloatState ReadState(DebloatItem item, IReadOnlyList<string>? installedApps)
    {
        if (machine.WindowsBuild < item.MinimumBuild) return DebloatState.NotOnThisPc;

        if (item.IsApp)
        {
            if (installedApps is null) return DebloatState.Unknown;
            return IsInstalled(item, installedApps) ? DebloatState.Present : DebloatState.Done;
        }

        try
        {
            return item.Settings.All(IsOff) ? DebloatState.Done : DebloatState.Present;
        }
        catch (Exception exception) when (IsRegistryRefusal(exception))
        {
            return DebloatState.Unknown;
        }
    }

    /// <summary>True when a switch-off value is actually set, so there is something for us to put back.</summary>
    public bool CanTurnBackOn(DebloatItem item)
    {
        try
        {
            return item.Settings.Any(HoldsOffValue);
        }
        catch (Exception exception) when (IsRegistryRefusal(exception))
        {
            return false;
        }
    }

    public DebloatChange CreateChange(DebloatItem item) => item.IsApp
        ? new DebloatChange(() => Task.Run(() => Remove(item)), Undo: null)
        : CreateWrite(item, () => item.Settings.Where(setting => !IsOff(setting)).Select(setting => new ValueWrite(setting, setting.OffValue)));

    /// <summary>Puts the Windows defaults back for a switched-off setting.</summary>
    public DebloatChange CreateRestore(DebloatItem item) =>
        CreateWrite(item, () => item.Settings.Where(HoldsOffValue).Select(setting => new ValueWrite(setting, setting.WindowsDefault)));

    /// <summary>Package names match exactly, or by their start when the pattern ends in *.</summary>
    public static bool MatchesAny(string packageName, IReadOnlyList<string> patterns) =>
        patterns.Any(pattern => pattern.EndsWith('*')
            ? packageName.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase)
            : packageName.Equals(pattern, StringComparison.OrdinalIgnoreCase));

    private static bool IsInstalled(DebloatItem item, IReadOnlyList<string> installedApps) =>
        installedApps.Any(name => MatchesAny(name, item.PackageNames));

    private bool Remove(DebloatItem item)
    {
        var error = machine.RemoveApps(item.PackageNames);
        var installedApps = machine.GetInstalledAppNames();

        // What Windows lists afterwards matters more than the removal's own report.
        var isStillInstalled = installedApps is null ? error is not null : IsInstalled(item, installedApps);
        if (isStillInstalled)
            throw new FixDeclinedException($"Couldn't remove {item.Name}. {error ?? "Windows still lists it."}");

        return true;
    }

    private DebloatChange CreateWrite(DebloatItem item, Func<IEnumerable<ValueWrite>> plan)
    {
        List<ValueWrite> previous = [];

        bool Apply()
        {
            try
            {
                var writes = plan().ToList();
                previous = writes.Select(write => write with { Value = Read(write.Setting) }).ToList();
                writes.ForEach(Write);
                return true;
            }
            catch (Exception exception) when (IsRegistryRefusal(exception))
            {
                RollBack(previous);
                throw new FixDeclinedException($"Windows wouldn't let {item.Name} be changed. {exception.Message}");
            }
        }

        bool Undo()
        {
            previous.ForEach(Write);
            return true;
        }

        return new DebloatChange(() => Task.Run(Apply), () => Task.Run(Undo));
    }

    /// <summary>Best effort after a failure: a value that refuses to change was never changed.</summary>
    private void RollBack(List<ValueWrite> previous)
    {
        foreach (var write in previous)
        {
            try { Write(write); }
            catch (Exception exception) when (IsRegistryRefusal(exception)) { }
        }
    }

    private object? Read(RegistrySetting setting) => machine.ReadValue(setting.Root, setting.KeyPath, setting.ValueName);

    private void Write(ValueWrite write)
    {
        var setting = write.Setting;
        if (write.Value is null) machine.DeleteValue(setting.Root, setting.KeyPath, setting.ValueName);
        else machine.WriteValue(setting.Root, setting.KeyPath, setting.ValueName, write.Value);
    }

    private bool IsOff(RegistrySetting setting)
    {
        var value = Read(setting);
        if (value is null && setting.UserChoiceKeyPath is not null)
            value = machine.ReadValue(setting.Root, setting.UserChoiceKeyPath, setting.ValueName);

        return value is null ? setting.MissingMeansOff : IsOffValue(setting, value);
    }

    private bool HoldsOffValue(RegistrySetting setting) => Read(setting) is { } value && IsOffValue(setting, value);

    private static bool IsOffValue(RegistrySetting setting, object value) =>
        value.Equals(setting.OffValue) || setting.AlsoOffValues.Contains(value);

    private static bool IsRegistryRefusal(Exception exception) =>
        exception is UnauthorizedAccessException or SecurityException or System.IO.IOException;
}
