using System.IO;
using System.Management;
using System.Runtime.InteropServices;

namespace RoninVitals.Analyzer;

/// <summary>Asks Windows how much space restore points and file versions take on a drive. Read-only.</summary>
internal static class ShadowStorage
{
    /// <summary>The bytes used on the drive, such as "C:\", or null when Windows won't say or no space is set aside there.</summary>
    public static long? UsedBytes(string driveRoot)
    {
        try
        {
            var volumes = VolumeIdsOfDrive(driveRoot);
            if (volumes.Count == 0) return null;

            using var storage = new ManagementObjectSearcher(@"root\cimv2", "SELECT DiffVolume, UsedSpace FROM Win32_ShadowStorage");
            long total = 0;
            var found = false;
            foreach (var entry in storage.Get())
            {
                using (entry)
                {
                    // DiffVolume is a reference such as Win32_Volume.DeviceID="\\\\?\\Volume{...}\\", with the backslashes doubled.
                    var reference = (entry["DiffVolume"] as string ?? string.Empty).Replace(@"\\", @"\");
                    if (!volumes.Any(volume => reference.Contains(volume, StringComparison.OrdinalIgnoreCase))) continue;

                    total += Convert.ToInt64(entry["UsedSpace"]);
                    found = true;
                }
            }

            return found ? total : null;
        }
        catch (Exception exception) when (exception is ManagementException or COMException or UnauthorizedAccessException or InvalidCastException or OverflowException)
        {
            return null;
        }
    }

    private static List<string> VolumeIdsOfDrive(string driveRoot)
    {
        var letter = driveRoot.TrimEnd('\\');
        if (letter.Length != 2 || !char.IsAsciiLetter(letter[0]) || letter[1] != ':') return [];

        using var volumes = new ManagementObjectSearcher(@"root\cimv2", $"SELECT DeviceID FROM Win32_Volume WHERE DriveLetter = '{letter}'");
        var ids = new List<string>();
        foreach (var volume in volumes.Get())
        {
            using (volume)
            {
                // Only the {guid} part is compared, so the way the reference escapes the path does not matter.
                var id = volume["DeviceID"] as string ?? string.Empty;
                var start = id.IndexOf('{');
                var end = id.IndexOf('}');
                if (start >= 0 && end > start) ids.Add(id[start..(end + 1)]);
            }
        }

        return ids;
    }
}
