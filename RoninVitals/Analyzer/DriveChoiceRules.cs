using System.IO;

namespace RoninVitals.Analyzer;

/// <summary>Which drives the drop-down offers.</summary>
public static class DriveChoiceRules
{
    /// <summary>Ready local drives with room on them. Optical drives, network drives and empty card readers are left out.</summary>
    public static bool IsScannable(DriveType type, bool isReady, long totalBytes) =>
        isReady && totalBytes > 0 && type is DriveType.Fixed or DriveType.Removable;

    public static DriveChoice Describe(string root, string label, long totalBytes) => new(root, label, totalBytes);

    /// <summary>
    /// Reads a drive in the order that avoids waking or waiting on it: the type first, and nothing else for a disc drive or a
    /// network drive, which can stall for many seconds. Returns null for a drive that should not be offered.
    /// </summary>
    internal static DriveChoice? ChooseOne(DriveType type, Func<bool> isReady, Func<long> totalBytes, Func<string> root, Func<string> label)
    {
        if (type is not (DriveType.Fixed or DriveType.Removable) || !isReady()) return null;

        var size = totalBytes();
        return IsScannable(type, isReady: true, size) ? Describe(root(), label(), size) : null;
    }

    /// <summary>The scannable drives in letter order. A drive that can't be read is left out, not allowed to break the list.</summary>
    public static IReadOnlyList<DriveChoice> Choose(IEnumerable<DriveInfo> drives)
    {
        var choices = new List<DriveChoice>();
        foreach (var drive in drives)
        {
            try
            {
                var choice = ChooseOne(drive.DriveType, () => drive.IsReady, () => drive.TotalSize, () => drive.RootDirectory.FullName, () => drive.VolumeLabel);
                if (choice is not null) choices.Add(choice);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        return choices.OrderBy(choice => choice.Root, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
