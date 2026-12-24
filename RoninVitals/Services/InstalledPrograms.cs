using Microsoft.Win32;

namespace RoninVitals.Services;

/// <summary>One program listed in Windows' "Installed apps", as its uninstall entry describes it.</summary>
internal sealed record InstalledProgram(string Name, string? Publisher, string? Version)
{
    /// <summary>The size the installer wrote down, which is often missing and only as good as the installer. Null when there is none.</summary>
    public long? EstimatedBytes { get; init; }

    public string? InstallFolder { get; init; }

    /// <summary>A part of something else, which Windows keeps out of its own list.</summary>
    public bool IsSystemComponent { get; init; }
}

/// <summary>Reads the programs Windows lists as installed, from the machine-wide (64- and 32-bit) and per-user uninstall keys. Read-only.</summary>
internal static class InstalledPrograms
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string UninstallKey32Bit = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    public static IReadOnlyList<InstalledProgram> Read()
    {
        var programs = new List<InstalledProgram>();
        AddFrom(NativeRegistry.LocalMachine, UninstallKey, programs);
        AddFrom(NativeRegistry.LocalMachine, UninstallKey32Bit, programs);

        // The signed-in person's own installs. If their profile can't be found they are left out, never swapped for the administrator's.
        using var user = UserLocations.Resolve();
        if (user is not null) AddFrom(user.Hive, UninstallKey, programs);

        return programs
            .GroupBy(program => (program.Name, program.Version))
            .Select(group => group.First())
            .ToList();
    }

    private static void AddFrom(RegistryKey hive, string path, List<InstalledProgram> programs)
    {
        try
        {
            using var uninstall = hive.OpenSubKey(path);
            if (uninstall is null) return;

            foreach (var entryName in uninstall.GetSubKeyNames())
            {
                using var entry = uninstall.OpenSubKey(entryName);
                if (entry?.GetValue("DisplayName") is not string { Length: > 0 } name) continue;
                programs.Add(new InstalledProgram(name.Trim(), entry.GetValue("Publisher") as string, entry.GetValue("DisplayVersion") as string)
                {
                    EstimatedBytes = entry.GetValue("EstimatedSize") is int kilobytes && kilobytes > 0 ? kilobytes * 1024L : null,
                    InstallFolder = entry.GetValue("InstallLocation") is string location && location.Trim().Trim('"') is { Length: > 0 } folder ? folder : null,
                    IsSystemComponent = entry.GetValue("SystemComponent") is int component && component == 1,
                });
            }
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or UnauthorizedAccessException)
        {
            // A key that can't be read adds nothing; the rest of the list is still true.
        }
    }
}
