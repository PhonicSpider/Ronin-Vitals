namespace RoninVitals.Analyzer;

/// <summary>A folder and how many files it holds.</summary>
public sealed record FolderFileCount(DiskNode Folder, int FileCount);

/// <summary>Picks the folders with the most files out of a finished scan. Read-only.</summary>
public static class FolderRanking
{
    private const int FoldersPerCancellationCheck = 4096;

    /// <summary>
    /// The folders holding the most files, most first. With <paramref name="includeSubfolders"/> a folder's count covers everything
    /// under it, and the scanned folder itself is left out because it would always come first.
    /// </summary>
    public static List<FolderFileCount> MostFiles(DiskNode root, int count, bool includeSubfolders, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (count <= 0) return [];

        // Parents come before their children in this list, so walking it backwards totals every child before its parent.
        var folders = new List<DiskNode>();
        var pending = new Stack<DiskNode>([root]);
        while (pending.Count > 0)
        {
            var folder = pending.Pop();
            folders.Add(folder);
            if (folders.Count % FoldersPerCancellationCheck == 0) cancellationToken.ThrowIfCancellationRequested();
            foreach (var child in folder.Children)
            {
                if (child.IsDirectory) pending.Push(child);
            }
        }

        var totals = new Dictionary<DiskNode, int>(folders.Count);
        for (var index = folders.Count - 1; index >= 0; index--)
        {
            var total = 0;
            foreach (var child in folders[index].Children)
            {
                if (!child.IsDirectory) total++;
                else if (includeSubfolders) total += totals[child];
            }

            totals[folders[index]] = total;
        }

        return folders
            .Where(folder => totals[folder] > 0 && !(includeSubfolders && folder == root))
            .Select(folder => new FolderFileCount(folder, totals[folder]))
            .OrderByDescending(entry => entry.FileCount)
            .ThenBy(entry => entry.Folder.FullPath, StringComparer.OrdinalIgnoreCase)
            .Take(count)
            .ToList();
    }
}
