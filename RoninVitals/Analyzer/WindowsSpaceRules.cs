using System.IO;

namespace RoninVitals.Analyzer;

/// <summary>A place where Windows keeps a lot of space, with what it is and what to do about it. The path is relative to the drive root; a * stands for any folder.</summary>
public sealed record WindowsSpaceLocation(string Id, string Title, string RelativePath, string Explanation, string Advice)
{
    /// <summary>True when the scan can't see this space, so its size has to be asked of Windows instead.</summary>
    public bool IsMeasuredByWindows { get; init; }
}

/// <summary>What a scan found for one location: the matching files or folders, or none when the scan does not cover it.</summary>
public sealed record WindowsSpaceFinding(WindowsSpaceLocation Location, IReadOnlyList<DiskNode> Nodes)
{
    /// <summary>The size Windows reported, for a place the scan can't read. Null when the scan's own nodes are the answer.</summary>
    public long? MeasuredBytes { get; init; }

    public bool WasFound => Nodes.Count > 0 || MeasuredBytes is not null;
    public long SizeBytes => MeasuredBytes ?? Nodes.Sum(node => node.SizeBytes);
}

/// <summary>Looks up the usual space hogs inside a finished scan. Read-only: it only reads sizes the scan already has.</summary>
public static class WindowsSpaceRules
{
    public const string RestorePointsId = "restore-points";

    private const string Wildcard = "*";

    public static IReadOnlyList<WindowsSpaceLocation> Locations { get; } =
    [
        new("hibernation", "Hibernation file", "hiberfil.sys",
            "Windows saves what is in memory here so the PC can hibernate and start up fast.",
            "To get the space back, turn hibernation off with powercfg /hibernate off. That also turns off fast startup."),
        new("page-file", "Page file", "pagefile.sys",
            "Windows uses this as extra memory when the real memory fills up.",
            "Leave it alone. A page file that is too small can make programs crash. Its size is set in System, Advanced, Performance settings."),
        new("swap-file", "Swap file", "swapfile.sys",
            "Used by apps from the Microsoft Store.",
            "Small and managed by Windows. Leave it alone."),
        new("previous-windows", "Previous Windows installation", "Windows.old",
            "Kept after an upgrade so you can go back to the old version.",
            "Windows removes it by itself after about ten days. Disk Cleanup can remove it sooner, but going back is not possible after that."),
        new("component-store", "Windows component store (WinSxS)", @"Windows\WinSxS",
            "Holds the parts Windows updates and repairs are built from. It looks bigger than it is, because many of its files are shared with Windows itself.",
            "Never delete files from it by hand. DISM /Online /Cleanup-Image /StartComponentCleanup shrinks it safely."),
        new("update-download-cache", "Windows Update downloads", @"Windows\SoftwareDistribution\Download",
            "Update files Windows has downloaded.",
            "Safe to clear once updates are installed. Windows downloads again what it needs."),
        new("windows-temp", "Windows temp files", @"Windows\Temp",
            "Scratch files left behind by installers and services.",
            "Mostly safe to clear when nothing is installing."),
        new("user-temp", "Temp files of every user", @"Users\*\AppData\Local\Temp",
            "Scratch files left behind by programs.",
            "Mostly safe to clear with programs closed. Windows skips files that are in use."),
        new("crash-dumps", "Small crash dumps", @"Windows\Minidump",
            "Records written when Windows crashes.",
            "Only useful for working out why a crash happened. Safe to remove afterwards."),
        new("full-crash-dump", "Full crash dump", @"Windows\MEMORY.DMP",
            "A copy of memory written when Windows crashes.",
            "Only useful for working out why a crash happened. Safe to remove afterwards."),
        new("error-reports", "Windows error reports", @"ProgramData\Microsoft\Windows\WER",
            "Reports queued for Microsoft after a program or Windows fails.",
            "Safe to remove."),
        new("recycle-bin", "Recycle Bin", "$Recycle.Bin",
            "Files that were deleted but not yet emptied.",
            "Emptying the Recycle Bin gives this space back for good, so look through it first."),
        new("installer-cache", "Installer cache", @"Windows\Installer",
            "Files Windows needs to repair or remove programs.",
            "Do not delete. Programs can fail to repair or uninstall without it."),
        new(RestorePointsId, "Restore points", "System Volume Information",
            "Copies Windows keeps so it can put system files back, and earlier versions of files. Windows does not let the scan read them, so this size is what Windows itself reports.",
            "Don't delete these by hand. To shrink them, open System Protection, pick the drive, then Configure, and lower the maximum usage.")
        { IsMeasuredByWindows = true },
        new("upgrade-files", "Windows upgrade files", "$WINDOWS.~BT",
            "Files left from downloading or installing a new version of Windows.",
            "Leave them while an upgrade is waiting. Afterwards, Disk Cleanup (Clean up system files) removes them."),
        new("upgrade-media", "Windows installation media files", "$Windows.~WS",
            "Files the Media Creation Tool or an upgrade downloaded.",
            "Disk Cleanup (Clean up system files) removes them once no upgrade is running."),
        new("search-index", "Windows search index", @"ProgramData\Microsoft\Search\Data\Applications\Windows",
            "The databases that make searching files and mail fast.",
            "Don't delete by hand. If it has grown very large, rebuild it from Indexing Options, Advanced."),
        new("delivery-optimization", "Delivery Optimization cache", @"Windows\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache",
            "Update and Store downloads kept to share with other PCs.",
            "Clear it from Disk Cleanup (Delivery Optimization Files). Windows also trims it by itself."),
        new("driver-store", "Driver store", @"Windows\System32\DriverStore\FileRepository",
            "Every driver package Windows has installed, including old versions.",
            "Don't delete files from it by hand: devices can stop working. pnputil /delete-driver removes one old package safely, for someone who knows which."),
        new("package-cache", "Program installer packages", @"ProgramData\Package Cache",
            "Setup files that Visual Studio, Visual C++ and other installers keep for repair and uninstall.",
            "Don't delete by hand. Programs can fail to update, repair or uninstall without them."),
        new("servicing-logs", "Windows servicing logs", @"Windows\Logs\CBS",
            "Records of updates and repairs. They can grow large when something keeps failing.",
            "Old logs can be removed. A very large one can mean an update is failing, so look into that first."),
    ];

    /// <summary>One finding per location, in the order of <see cref="Locations"/>. A location the scan does not cover has no nodes.</summary>
    /// <param name="restorePointBytes">
    /// Asks Windows how much the restore points on a drive take, or null when it won't say. Only asked for a whole drive.
    /// </param>
    public static List<WindowsSpaceFinding> Find(DiskNode scanRoot, Func<string, long?>? restorePointBytes = null)
    {
        var driveRoot = Path.GetPathRoot(scanRoot.FullPath) ?? string.Empty;
        var scanSegments = Segments(scanRoot.FullPath[driveRoot.Length..]);
        return Locations.Select(location => location.IsMeasuredByWindows
            ? new WindowsSpaceFinding(location, []) { MeasuredBytes = scanSegments.Length == 0 && driveRoot.Length > 0 ? restorePointBytes?.Invoke(driveRoot) : null }
            : new WindowsSpaceFinding(location, Resolve(scanRoot, scanSegments, Segments(location.RelativePath)))).ToList();
    }

    private static string[] Segments(string path) => path.Split('\\', StringSplitOptions.RemoveEmptyEntries);

    private static List<DiskNode> Resolve(DiskNode scanRoot, string[] scanSegments, string[] locationSegments)
    {
        // The scan must contain the location, so the location has to sit at or below the folder that was scanned.
        if (locationSegments.Length < scanSegments.Length) return [];
        for (var index = 0; index < scanSegments.Length; index++)
        {
            // A wildcard in the location matches whatever folder the scan sits in at that depth, such as one user's folder.
            if (locationSegments[index] != Wildcard && !string.Equals(locationSegments[index], scanSegments[index], StringComparison.OrdinalIgnoreCase)) return [];
        }

        var matches = new List<DiskNode> { scanRoot };
        foreach (var segment in locationSegments.Skip(scanSegments.Length))
        {
            matches = matches
                .SelectMany(node => node.Children)
                .Where(child => segment == Wildcard ? child.IsDirectory : string.Equals(child.Name, segment, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (matches.Count == 0) return [];
        }

        return matches;
    }
}
