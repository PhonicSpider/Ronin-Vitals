using System.IO;

namespace RoninVitals.Analyzer;

/// <summary>
/// Turns the volume's file-table records into a folder tree. Pure: it reads no disk, so it can be tested with made-up records.
/// Sizes are not in the records, so every node starts at zero until they are filled in and added up.
/// </summary>
internal static class MftTreeBuilder
{
    /// <summary>The tree under <paramref name="scanRoot"/> (a drive root or a folder on <paramref name="volumeRoot"/>).</summary>
    public static DiskNode Build(IReadOnlyDictionary<ulong, MftEntry> entries, string volumeRoot, string scanRoot, CancellationToken cancellationToken = default)
    {
        var paths = ResolvePaths(entries, volumeRoot, cancellationToken);
        return BuildTree(entries, paths, scanRoot, cancellationToken);
    }

    /// <summary>Sets every folder's size to the total of what is inside it. Walks without recursion so a deep tree cannot overflow the stack.</summary>
    public static void AggregateSizes(DiskNode root)
    {
        var parentsFirst = new List<DiskNode>();
        var pending = new Stack<DiskNode>([root]);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            parentsFirst.Add(node);
            foreach (var child in node.Children) pending.Push(child);
        }

        for (var index = parentsFirst.Count - 1; index >= 0; index--)
        {
            var node = parentsFirst[index];
            if (node.IsDirectory) node.SizeBytes = node.Children.Sum(child => child.SizeBytes);
        }
    }

    // Records are keyed by the low 48 bits of the file reference number, which is stable. The top 16 bits are a sequence count.
    private static Dictionary<ulong, string> ResolvePaths(IReadOnlyDictionary<ulong, MftEntry> entries, string volumeRoot, CancellationToken cancellationToken)
    {
        var paths = new Dictionary<ulong, string>(entries.Count);
        foreach (var record in entries.Keys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!paths.ContainsKey(record)) ResolvePath(record, entries, paths, volumeRoot);
        }

        return paths;
    }

    // Walks up the parent links until it reaches a path it already knows, then builds the paths back down.
    private static void ResolvePath(ulong startRecord, IReadOnlyDictionary<ulong, MftEntry> entries, Dictionary<ulong, string> paths, string volumeRoot)
    {
        var chain = new List<MftEntry>();
        var visited = new HashSet<ulong>();
        var current = startRecord;

        while (!paths.ContainsKey(current))
        {
            // A loop in the parent links can't be given a path. Leave it out rather than spin forever.
            if (!visited.Add(current)) return;

            // The volume's root record is not in the list, and points to itself when it is. Both mean "the drive root".
            if (!entries.TryGetValue(current, out var entry) || entry.ParentFrn == current)
            {
                paths[current] = volumeRoot;
                break;
            }

            chain.Add(entry);
            current = entry.ParentFrn;
        }

        var path = paths[current];
        for (var index = chain.Count - 1; index >= 0; index--)
        {
            path = Path.Combine(path, chain[index].Name);
            paths[chain[index].Frn] = path;
        }
    }

    private static DiskNode BuildTree(IReadOnlyDictionary<ulong, MftEntry> entries, Dictionary<ulong, string> paths, string scanRoot, CancellationToken cancellationToken)
    {
        var rootPath = Normalize(scanRoot);
        var scopePrefix = rootPath.TrimEnd('\\') + '\\';
        bool InScope(string path) => path.Equals(rootPath, StringComparison.OrdinalIgnoreCase) || path.StartsWith(scopePrefix, StringComparison.OrdinalIgnoreCase);

        var nodes = new Dictionary<ulong, DiskNode>(entries.Count / 4);
        foreach (var (record, entry) in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!paths.TryGetValue(record, out var rawPath)) continue;

            var path = Normalize(rawPath);
            if (InScope(path)) nodes[record] = NewNode(entry, path);
        }

        AddMissingParents(entries, paths, nodes, InScope);

        foreach (var (record, entry) in entries)
        {
            if (entry.ParentFrn == record) continue;
            if (!nodes.TryGetValue(record, out var child) || !nodes.TryGetValue(entry.ParentFrn, out var parent)) continue;

            child.Parent = parent;
            parent.Children.Add(child);
        }

        // A folder the file table has no record of (a link, a mount point) must fail, not read as an empty folder.
        return nodes.Values.FirstOrDefault(node => node.FullPath.Equals(rootPath, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"The file table has no folder at {rootPath}.");
    }

    private static DiskNode NewNode(MftEntry entry, string path) => new()
    {
        Name = entry.Name,
        FullPath = path,
        IsDirectory = entry.IsDirectory,
        IsLink = entry.IsDirectory && (entry.Attributes & FileAttributes.ReparsePoint) != 0,
        Attributes = entry.Attributes,
    };

    // Some folders are never listed: the drive root itself, and system folders such as $Extend. Several records can lead to the
    // same path (the root is record 5, and $Extend also hangs off it), so one node is made per path, not per record.
    private static void AddMissingParents(IReadOnlyDictionary<ulong, MftEntry> entries, Dictionary<ulong, string> paths, Dictionary<ulong, DiskNode> nodes, Func<string, bool> inScope)
    {
        var nodeByPath = new Dictionary<string, DiskNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var (record, entry) in entries)
        {
            if (!nodes.ContainsKey(record)) continue;

            var parentRecord = entry.ParentFrn;
            if (parentRecord == record || nodes.ContainsKey(parentRecord)) continue;
            if (!paths.TryGetValue(parentRecord, out var rawParentPath)) continue;

            var parentPath = Normalize(rawParentPath);
            if (!inScope(parentPath)) continue;

            if (!nodeByPath.TryGetValue(parentPath, out var parentNode))
            {
                parentNode = new DiskNode { Name = NameOf(parentPath), FullPath = parentPath, IsDirectory = true };
                nodeByPath[parentPath] = parentNode;
            }

            nodes[parentRecord] = parentNode;
        }
    }

    // Drops a trailing backslash but keeps the one on a drive root, so "C:\" stays "C:\".
    private static string Normalize(string path)
    {
        var trimmed = path.TrimEnd('\\');
        return trimmed.Length == 2 && trimmed[1] == ':' ? trimmed + '\\' : trimmed;
    }

    private static string NameOf(string path) => Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } name ? name : path;
}
