using System.IO;

namespace RoninVitals.Analyzer;

/// <summary>A place where Windows keeps a lot of space, with what it is and what to do about it. The path is relative to the drive root; a * stands for any folder.</summary>
public sealed record WindowsSpaceLocation(string Id, string Title, string RelativePath, string Explanation, string Advice);

/// <summary>What a scan found for one location: the matching files or folders, or none when the scan does not cover it.</summary>
public sealed record WindowsSpaceFinding(WindowsSpaceLocation Location, IReadOnlyList<DiskNode> Nodes)
{
    public bool WasFound => Nodes.Count > 0;
    public long SizeBytes => Nodes.Sum(node => node.SizeBytes);
}

/// <summary>Looks up the usual space hogs inside a finished scan. Read-only: it only reads sizes the scan already has.</summary>
public static class WindowsSpaceRules
{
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
    ];

    /// <summary>One finding per location, in the order of <see cref="Locations"/>. A location the scan does not cover has no nodes.</summary>
    public static List<WindowsSpaceFinding> Find(DiskNode scanRoot)
    {
        var driveRoot = Path.GetPathRoot(scanRoot.FullPath) ?? string.Empty;
        var scanSegments = Segments(scanRoot.FullPath[driveRoot.Length..]);
        return Locations.Select(location => new WindowsSpaceFinding(location, Resolve(scanRoot, scanSegments, Segments(location.RelativePath)))).ToList();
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
