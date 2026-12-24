namespace RoninVitals.Analyzer;

/// <summary>What a scan could not see, or counted in a way a person should know about.</summary>
/// <param name="UnreadableFolders">Folders Windows would not let the scan read, so what is in them is missing or has no size.</param>
/// <param name="Links">Junctions and symbolic links, which are listed but not followed.</param>
/// <param name="OnlineOnlyFiles">Files kept in the cloud. Only the space they take here is counted.</param>
/// <param name="OnlineOnlyBytes">The full size of those files together.</param>
public sealed record ScanCoverage(
    IReadOnlyList<DiskNode> UnreadableFolders, IReadOnlyList<DiskNode> Links, int OnlineOnlyFiles, long OnlineOnlyBytes)
{
    public bool IsComplete => UnreadableFolders.Count == 0;

    public static ScanCoverage Of(DiskNode root, CancellationToken cancellationToken = default)
    {
        var unreadable = new List<DiskNode>();
        var links = new List<DiskNode>();
        var onlineFiles = 0;
        long onlineBytes = 0;

        var pending = new Stack<DiskNode>([root]);
        var seen = 0;
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (++seen % 4096 == 0) cancellationToken.ThrowIfCancellationRequested();

            if (node.WasUnreadable) unreadable.Add(node);
            if (node.IsLink) links.Add(node);
            if (!node.IsDirectory && DuplicateFinder.IsCloudPlaceholder(node.Attributes))
            {
                onlineFiles++;
                onlineBytes += node.LengthBytes;
            }

            foreach (var child in node.Children) pending.Push(child);
        }

        return new ScanCoverage(ByPath(unreadable), ByPath(links), onlineFiles, onlineBytes);
    }

    private static List<DiskNode> ByPath(List<DiskNode> nodes) => nodes.OrderBy(node => node.FullPath, StringComparer.OrdinalIgnoreCase).ToList();
}
