using System.IO;

namespace RoninVitals.Analyzer;

/// <summary>Questions to ask of a finished scan. Each walks the tree without recursion, so a very deep tree cannot overflow the stack.</summary>
public static class DiskAnalysis
{
    private const string NoExtensionLabel = "(no extension)";

    /// <summary>How many files have one extension, and the space they take together.</summary>
    public sealed record ExtensionStat(string Extension, int FileCount, long TotalBytes)
    {
        public string SizeDisplay => SizeText.Describe(TotalBytes);
    }

    /// <summary>Groups every file by extension (lower case) and returns the groups with the largest total first.</summary>
    public static List<ExtensionStat> ExtensionBreakdown(DiskNode root)
    {
        var tallies = new Dictionary<string, ExtensionTally>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in EnumerateFiles(root))
        {
            var extension = Path.GetExtension(file.Name);
            var key = string.IsNullOrEmpty(extension) ? NoExtensionLabel : extension.ToLowerInvariant();
            if (!tallies.TryGetValue(key, out var tally)) tallies[key] = tally = new ExtensionTally();

            tally.FileCount++;
            tally.TotalBytes += file.SizeBytes;
        }

        return tallies
            .Select(pair => new ExtensionStat(pair.Key, pair.Value.FileCount, pair.Value.TotalBytes))
            .OrderByDescending(stat => stat.TotalBytes)
            .ToList();
    }

    /// <summary>
    /// Folders with nothing in them at all, sorted by path. A folder that holds only empty folders is not counted, and neither is a link,
    /// a folder that could not be read or one whose contents are not listed, because those only look empty.
    /// </summary>
    public static List<DiskNode> FindEmptyFolders(DiskNode root)
    {
        var emptyFolders = new List<DiskNode>();
        var pending = new Stack<DiskNode>([root]);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (!node.IsDirectory) continue;

            if (node.Children.Count == 0)
            {
                if (!node.IsLink && !node.WasUnreadable && !node.HasUnlistedContents) emptyFolders.Add(node);
            }
            else foreach (var child in node.Children) pending.Push(child);
        }

        return emptyFolders.OrderBy(folder => folder.FullPath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Every file in the tree, not the folders.</summary>
    public static IEnumerable<DiskNode> EnumerateFiles(DiskNode root)
    {
        var pending = new Stack<DiskNode>([root]);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (!node.IsDirectory) yield return node;
            else foreach (var child in node.Children) pending.Push(child);
        }
    }

    private sealed class ExtensionTally
    {
        public int FileCount;
        public long TotalBytes;
    }
}
