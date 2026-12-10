namespace RoninVitals.Models;

public enum DriveMediaType
{
    Unspecified,
    Hdd,
    Ssd
}

/// <summary>One physical disk found by EnvironmentInfoService, with the drive letters/partitions it hosts and the number Windows gives it (the "Disk 2" in Disk Management).</summary>
public sealed record DriveInventoryEntry(string FriendlyName, DriveMediaType MediaType, IReadOnlyList<string> DriveLetters, int? DiskNumber = null);
