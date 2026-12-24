using System.Globalization;
using RoninVitals.Models;

namespace RoninVitals.Services.Admin;

/// <summary>One debloat value to write; a null <see cref="Value"/> removes it.</summary>
internal sealed record DebloatWrite(RegistrySetting Setting, object? Value);

/// <summary>
/// Names a debloat change by the catalog item and the setting's place in it, never by a registry path, so the helper can only
/// write what the built-in list could.
/// </summary>
internal static class DebloatAdminRules
{
    private const string Absent = "absent";

    /// <summary>Machine-wide values, and policy values even in the person's own settings, which Windows only lets an administrator write.</summary>
    public static bool NeedsAdmin(RegistryRoot root, string keyPath) =>
        root == RegistryRoot.LocalMachine || keyPath.Contains(@"\Policies\", StringComparison.OrdinalIgnoreCase);

    public static string? Encode(RegistryRoot root, string keyPath, string valueName, object? value)
    {
        var encoded = value switch { null => Absent, int number => "i:" + number.ToString(CultureInfo.InvariantCulture), string text => "s:" + text, _ => null };
        if (encoded is null) return null;

        foreach (var item in DebloatCatalog.Items)
            for (var index = 0; index < item.Settings.Count; index++)
            {
                var setting = item.Settings[index];
                if (setting.Root == root && setting.KeyPath == keyPath && setting.ValueName == valueName)
                    return $"{item.Id}|{index}|{encoded}";
            }

        return null;
    }

    public static DebloatWrite? Decode(string argument)
    {
        if (argument.Split('|') is not [var id, var indexText, var encoded]) return null;
        if (DebloatCatalog.Items.FirstOrDefault(item => item.Id == id) is not { } item) return null;
        if (!int.TryParse(indexText, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index >= item.Settings.Count) return null;

        var setting = item.Settings[index];
        if (encoded == Absent) return new DebloatWrite(setting, null);

        // A number may be whatever was there before, so Undo works. Text must be one the list itself uses.
        if (encoded.StartsWith("i:", StringComparison.Ordinal))
            return setting.OffValue is int && int.TryParse(encoded[2..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                ? new DebloatWrite(setting, number) : null;

        if (!encoded.StartsWith("s:", StringComparison.Ordinal)) return null;
        var text = encoded[2..];
        return text.Equals(setting.OffValue) || text.Equals(setting.WindowsDefault) || setting.AlsoOffValues.Contains(text)
            ? new DebloatWrite(setting, text) : null;
    }
}
