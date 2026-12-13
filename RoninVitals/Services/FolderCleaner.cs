using System.IO;

namespace RoninVitals.Services;

/// <summary>
/// Empties a folder without following links out of it. A shortcut-style folder (junction) or link inside the folder is left alone,
/// never opened, so a planted link can't make an administrator delete files somewhere else. Locked and protected items are skipped.
/// </summary>
internal static class FolderCleaner
{
    /// <summary>
    /// Deletes what is inside <paramref name="folder"/> and keeps the folder. With <paramref name="minimumAge"/>, anything changed more
    /// recently than that is left alone, which protects the files of an installer that is still running. Returns how many files were deleted.
    /// </summary>
    public static int ClearContents(string folder, TimeSpan? minimumAge = null, DateTime? nowUtc = null)
    {
        var root = new DirectoryInfo(folder);
        if (!root.Exists || IsLink(root)) return 0;

        var newestAllowed = minimumAge is null ? DateTime.MaxValue : (nowUtc ?? DateTime.UtcNow) - minimumAge.Value;
        return ClearInside(root, newestAllowed);
    }

    private static int ClearInside(DirectoryInfo folder, DateTime newestAllowedUtc)
    {
        var deleted = 0;
        try
        {
            foreach (var file in folder.EnumerateFiles())
            {
                if (IsLink(file) || file.LastWriteTimeUtc > newestAllowedUtc) continue;
                if (TryDelete(file.Delete)) deleted++;
            }

            foreach (var subfolder in folder.EnumerateDirectories())
            {
                if (IsLink(subfolder)) continue;

                var lastChanged = subfolder.LastWriteTimeUtc; // read first: emptying it changes this
                deleted += ClearInside(subfolder, newestAllowedUtc);
                if (lastChanged <= newestAllowedUtc) TryDelete(subfolder.Delete); // only succeeds when nothing was left inside
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // the folder changed or is protected: what was cleared stays cleared
        }
        return deleted;
    }

    private static bool IsLink(FileSystemInfo item) => item.Attributes.HasFlag(FileAttributes.ReparsePoint);

    private static bool TryDelete(Action delete)
    {
        try
        {
            delete();
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false; // in use or protected
        }
    }
}
